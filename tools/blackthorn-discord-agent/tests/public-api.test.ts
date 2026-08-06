import test from "node:test";
import assert from "node:assert/strict";
import { checkPublicHealth, fetchOnlineStats, fetchPendingBugTickets, findSimilarBugTickets, postBugTicket, postInternalBugTicketNote, type Fetcher } from "../lib/public-api.js";

function response(body: unknown, status = 200): Response { return new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } }); }
test("maps the production player-count payload", async () => {
  const fake = (async () => response({ Albion: 10, Midgard: 20, Hibernia: 30, Total: 60, Timestamp: "now", accessState: "online" })) as Fetcher;
  assert.deepEqual(await fetchOnlineStats(fake), { albion: 10, midgard: 20, hibernia: 30, total: 60, timestamp: "now", accessState: "online", source: "https://game-prod.blackthorn-daoc.com/api/stats" });
});
test("ranks possible duplicate bugs without returning their descriptions", async () => {
  const fake = (async () => response({ success: true, bugs: [{ id: 1, title: "NPC BAF does not assist", description: "Backup assist brain fails", status: "Open", priority: 2 }, { id: 2, title: "Launcher issue", description: "Update fails" }] })) as Fetcher;
  const matches = await findSimilarBugTickets("https://game/api", "key", "BAF backup assist fails", fake);
  assert.equal(matches[0].id, 1); assert.equal("description" in matches[0], false);
});
test("marks failed health checks without throwing", async () => {
  const fake = (async () => { throw new Error("offline"); }) as Fetcher;
  const result = await checkPublicHealth([{ name: "game", url: "https://example.test" }], fake);
  assert.equal(result.healthy, false); assert.equal(result.services[0].healthy, false);
});
test("posts the expected bug payload and rejects API failures", async () => {
  let received = "";
  const fake = (async (_url, init) => { received = String(init?.body); return response({ success: true, bug: { id: 7 } }); }) as Fetcher;
  assert.deepEqual(await postBugTicket("https://game/api", "key", { title: "A bug" }, fake), { created: true, bug: { id: 7 } });
  assert.match(received, /A bug/);
  const failed = (async () => response({ success: false }, 500)) as Fetcher;
  await assert.rejects(() => postBugTicket("https://game/api", "key", {}, failed));
});
test("loads only the requested triage queue owner", async () => {
  let receivedUrl = "";
  const fake = (async (url) => { receivedUrl = String(url); return response({ success: true, bugs: [{ id: "BT-1" }] }); }) as Fetcher;
  assert.deepEqual(await fetchPendingBugTickets("https://game/api/", "key", { limit: 3 }, fake), [{ id: "BT-1" }]);
  assert.match(receivedUrl, /limit=3/);
  assert.match(receivedUrl, /ownerId=agent-markjacobs-root-cause/);
});
test("stores root-cause analysis as an internal note with a stable agent identity", async () => {
  let request: { url?: string; owner?: string; body?: string } = {};
  const fake = (async (url, init) => { request = { url: String(url), owner: new Headers(init?.headers).get("OwnerID") ?? "", body: String(init?.body) }; return response({ success: true, stored: true, alreadyExists: false, verified: true }); }) as Fetcher;
  assert.deepEqual(await postInternalBugTicketNote("https://game/api", "key", "BT/7", "Evidence-backed analysis", fake), { stored: true, alreadyExists: false, verified: true, ticketId: "BT/7", ticketUrl: "https://legion.blackthorn-daoc.com/bugs/BT%2F7", visibility: "staff_only" });
  assert.match(request.url ?? "", /BT%2F7\/internal-note$/);
  assert.equal(request.owner, "agent-markjacobs-root-cause");
  assert.match(request.body ?? "", /Evidence-backed analysis/);
});

test("rejects a success response that did not verify persistence", async () => {
  const fake = (async () => response({ success: true, stored: true, alreadyExists: false })) as Fetcher;
  await assert.rejects(
    () => postInternalBugTicketNote("https://game/api", "key", "BT-8", "Evidence-backed analysis", fake),
    /did not verify that the note was persisted/,
  );
});
