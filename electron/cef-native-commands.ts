const CEF_NATIVE_COMMANDS = new Set([
  "runtime_fs_read_text",
  "runtime_fs_write_text",
  "get_config",
  "set_config",
  "set_icon_version",
  "bt_store_get",
  "bt_store_apply",
  "get_player_position",
  // Opens one fixed launcher window and takes no arguments: the in-game
  // settings window offers the floating UI's position editor.
  "open_floating_ui_position_editor",
  // The position is chosen in game, where the dragged box is a CEF surface.
  "save_floating_ui_position",
  "reset_floating_ui_position",
  "list_panel_snapshots",
  "rename_panel_snapshot",
  "delete_panel_snapshot",
  "snapshot_character_panels",
  "apply_panel_snapshot",
]);

export function isCefNativeCommand(command: unknown): command is string {
  return typeof command === "string" && CEF_NATIVE_COMMANDS.has(command);
}
