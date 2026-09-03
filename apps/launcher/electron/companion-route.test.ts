import assert from "node:assert/strict";
import test from "node:test";

import { companionWindowRoute } from "./companion-route.ts";

test("ordinary companion windows do not override their persisted scale", () => {
  assert.equal(
    companionWindowRoute("/btui/map"),
    "/btui/map?btuiHost=companion",
  );
});

test("an explicitly requested scale is passed to the companion window", () => {
  assert.equal(
    companionWindowRoute("/btui/map?mock=1", {
      scale: 1.25,
      clickThrough: true,
    }),
    "/btui/map?mock=1&windowScale=1.25&btuiHost=companion&btuiClickThrough=1",
  );
});
