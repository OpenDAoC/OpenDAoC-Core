import assert from "node:assert/strict";
import test from "node:test";
import { CEF_NATIVE_COMMANDS } from "./cef-native-commands.ts";

test("CEF surfaces can read map geometry through the launcher relay", () => {
  assert.equal(CEF_NATIVE_COMMANDS.has("get_all_zone_bounds"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("get_zone_bounds"), true);
});

test("CEF surfaces can manage active-character panel snapshots", () => {
  assert.equal(CEF_NATIVE_COMMANDS.has("list_panel_snapshots"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("rename_panel_snapshot"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("delete_panel_snapshot"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("snapshot_character_panels"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("copy_ini_settings"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("undo_ini_copy"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("apply_panel_snapshot"), false);
  assert.equal(
    CEF_NATIVE_COMMANDS.has("get_new_character_panel_default_status"),
    true,
  );
  assert.equal(
    CEF_NATIVE_COMMANDS.has("save_new_character_panel_default"),
    true,
  );
  assert.equal(
    CEF_NATIVE_COMMANDS.has("restore_new_character_panel_default"),
    true,
  );
});

test("CEF native command access remains explicitly allowlisted", () => {
  assert.equal(CEF_NATIVE_COMMANDS.has("run_command"), false);
  assert.equal(CEF_NATIVE_COMMANDS.has("get_token"), false);
});
