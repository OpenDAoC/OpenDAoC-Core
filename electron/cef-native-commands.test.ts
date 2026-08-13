import assert from "node:assert/strict";
import test from "node:test";

import { isCefNativeCommand } from "./cef-native-commands.ts";

test("CEF allows the confirmation and apply commands used when loading panels", () => {
  assert.equal(isCefNativeCommand("runtime_dialog_ask"), true);
  assert.equal(isCefNativeCommand("apply_panel_snapshot"), true);
});

test("CEF rejects unapproved native commands", () => {
  assert.equal(isCefNativeCommand("runtime_dialog_open"), false);
  assert.equal(isCefNativeCommand(undefined), false);
});
