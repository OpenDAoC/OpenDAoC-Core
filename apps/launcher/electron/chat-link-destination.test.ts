import assert from "node:assert/strict";
import test from "node:test";
import { companionChatLinkDestination } from "./chat-link-destination.ts";
const id = "a".repeat(24);
test("chat links open typed Companion destinations and drop unrelated fields", () => {
  assert.deepEqual(
    companionChatLinkDestination({
      id,
      kind: "wiki",
      pageId: "b".repeat(32),
      url: "file:///ignored",
    }),
    {
      dto: { WindowName: "Wiki" },
      extraData: { payload: { wikiPageId: "b".repeat(32) }, forceShow: true },
    },
  );
  assert.deepEqual(
    companionChatLinkDestination({ id, kind: "quest", questId: 12 }).extraData
      .payload,
    { sharedQuestId: 12 },
  );
  const place = {
    zoneId: 15,
    regionId: 163,
    zoneName: "Hadrian's Wall",
    x: 30000,
    y: 18167,
    z: -20,
  };
  assert.deepEqual(
    companionChatLinkDestination({
      id,
      kind: "location",
      location: { ...place, command: "/teleport" },
    }).extraData.payload,
    { sharedLocation: { id, ...place } },
  );
});
test("chat routing cannot open arbitrary windows, URLs or malformed destinations", () => {
  for (const value of [
    null,
    {},
    { id, kind: "url", url: "https://example.com" },
    { id, kind: "wiki", pageId: "../admin" },
    { id, kind: "quest", questId: -1 },
    {
      id,
      kind: "location",
      location: {
        zoneId: 15,
        regionId: 163,
        zoneName: "zone",
        x: NaN,
        y: 0,
        z: 0,
      },
    },
  ])
    assert.throws(() => companionChatLinkDestination(value));
});
