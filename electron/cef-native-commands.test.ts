import assert from "node:assert/strict";
import test from "node:test";
import { CEF_NATIVE_COMMANDS } from "./cef-native-commands.ts";

test("CEF surfaces can read map geometry through the launcher relay", () => {
  assert.equal(CEF_NATIVE_COMMANDS.has("get_all_zone_bounds"), true);
  assert.equal(CEF_NATIVE_COMMANDS.has("get_zone_bounds"), true);
});

test("CEF native command access remains explicitly allowlisted", () => {
  assert.equal(CEF_NATIVE_COMMANDS.has("run_command"), false);
  assert.equal(CEF_NATIVE_COMMANDS.has("get_token"), false);
});
