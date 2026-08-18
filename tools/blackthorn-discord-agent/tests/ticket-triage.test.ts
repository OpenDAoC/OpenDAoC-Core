import test from "node:test";
import assert from "node:assert/strict";
import { extractAgentAnalysis, formatInternalTriageNote, rankRelatedBugTickets } from "../lib/ticket-triage.js";
import { linkBareTicketIds, ticketMarkdownLink, ticketUrl } from "../lib/ticket-links.js";

test("creates exact Blackthorn Legion ticket hyperlinks", () => {
  assert.equal(ticketUrl("BT/7"), "https://legion.blackthorn-daoc.com/bugs/BT%2F7");
  assert.equal(ticketMarkdownLink(" BT-2 "), "[BT-2](https://legion.blackthorn-daoc.com/bugs/BT-2)");
});

test("converts bare triage ticket IDs without damaging existing links", () => {
  const id = "1022ebc403ee483cbbe0b2f4c19f9128";
  const alreadyLinked = `[BT-2](https://legion.blackthorn-daoc.com/bugs/BT-2)`;
  assert.equal(linkBareTicketIds(`- \`${id}\`\n- ${alreadyLinked}`), `- [${id}](https://legion.blackthorn-daoc.com/bugs/${id})\n- ${alreadyLinked}`);
});

test("ranks symptomatically similar tickets and returns only the agent note", () => {
  const tickets = [
    { ID: "BT-1", Title: "Keep lord does not reforge item", Description: "Reforge order remains stuck after completion" },
    { ID: "BT-2", Title: "Keep reforge order stuck", Description: "Item cannot be claimed after completion", DevNotes: "manual note\n\n[agent:agent-markjacobs-root-cause] [date] Shared completion-state bug" },
    { ID: "BT-3", Title: "Launcher login fails", Description: "OAuth callback is rejected" },
  ];
  const ranked = rankRelatedBugTickets(tickets, "BT-1", 5);
  assert.equal(ranked[0].id, "BT-2");
  assert.match(ranked[0].priorAgentAnalysis ?? "", /Shared completion-state bug/);
  assert.equal(extractAgentAnalysis("private manual note"), undefined);
});

test("formats duplicate and shared-root-cause relationships without repeating duplicates", () => {
  const formatted = formatInternalTriageNote(
    "Evidence-backed analysis",
    [{ ticketId: "BT-2", reason: "Same failure and expected fix." }],
    [{ ticketId: "BT-2", reason: "Same mechanism." }, { ticketId: "BT-4", reason: "Distinct symptom from the same state transition." }],
  );
  assert.match(formatted, /Duplicate of.*\[BT-2\]\(https:\/\/legion\.blackthorn-daoc\.com\/bugs\/BT-2\)/);
  assert.match(formatted, /Same root cause as.*\[BT-4\]\(https:\/\/legion\.blackthorn-daoc\.com\/bugs\/BT-4\)/);
  assert.equal((formatted.match(/Duplicate of:/g) ?? []).length, 1);
  assert.doesNotMatch(formatted, /Same root cause as:.*BT-2/);
});

test("finds a distinct symptom through matching prior root-cause analysis", () => {
  const tickets = [
    { ID: "BT-10", Title: "Player cannot claim reward", Description: "Claim button remains disabled" },
    { ID: "BT-11", Title: "Unrelated visible symptom", Description: "Order disappears after zoning", DevNotes: "[agent:agent-markjacobs-root-cause] Stale completion state is retained because the transition guard exits before persistence." },
  ];
  const ranked = rankRelatedBugTickets(tickets, "BT-10", 5, "The transition guard exits before persisting completion state, leaving stale state.");
  assert.equal(ranked[0].id, "BT-11");
  assert.ok(ranked[0].rootCauseSimilarity > ranked[0].symptomSimilarity);
});
