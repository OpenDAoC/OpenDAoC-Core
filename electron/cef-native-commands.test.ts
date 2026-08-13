import assert from "node:assert/strict";
import test from "node:test";

import { isCefNativeCommand } from "./cef-native-commands.ts";

test("CEF allows the command used to load panels", () => {
  assert.equal(isCefNativeCommand("apply_panel_snapshot"), true);
  assert.equal(isCefNativeCommand("rename_panel_snapshot"), true);
  assert.equal(isCefNativeCommand("delete_panel_snapshot"), true);
});

test("CEF rejects unapproved native commands", () => {
  assert.equal(isCefNativeCommand("runtime_dialog_ask"), false);
  assert.equal(isCefNativeCommand("runtime_dialog_open"), false);
  assert.equal(isCefNativeCommand(undefined), false);
});
