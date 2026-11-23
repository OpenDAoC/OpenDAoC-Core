/**
 * Native commands that an in-game CEF surface may proxy through the launcher.
 *
 * Keep this list limited to commands that are safe for the renderer to call
 * without an Electron window sender. Read-only map geometry belongs here too:
 * BTMap asks for these values while processing live entity updates.
 */
export const CEF_NATIVE_COMMANDS: ReadonlySet<string> = new Set([
  // The native chat tooltip in Companion mode opens only a typed Wiki/Map link.
  "open_companion_chat_link",
  // A Blackthorn keybind (Craft, BTMap) pressed in game while BTUI uses the
  // Companion display. Accepts only those two fixed window keys.
  "toggle_companion_window",
  "runtime_fs_read_text",
  "runtime_fs_write_text",
  "get_config",
  "get_client_map_image",
  "set_config",
  "list_btui_displays",
  "set_icon_version",
  "bt_store_get",
  "bt_store_apply",
  "get_player_position",
  "get_zone_bounds",
  "get_all_zone_bounds",
  // Opens one fixed launcher window and takes no arguments: the in-game
  // settings window offers the floating UI's position editor, which on the
  // desktop is a launcher window.
  "open_floating_ui_position_editor",
  // Two numbers written to one field of config.json. The position is chosen
  // in game, where the box being dragged is a surface, so the saving is asked
  // for from there too.
  "save_floating_ui_position",
  "reset_floating_ui_position",
  // Copy settings: character INIs (validated names, chosen sections only, each
  // target backed up first) and the launcher-owned presets and backups. The
  // game is only ever asked to save or reload the logged-in character.
  "list_panel_snapshots",
  "rename_panel_snapshot",
  "delete_panel_snapshot",
  "snapshot_character_panels",
  "get_ini_copy_state",
  "copy_ini_settings",
  "undo_ini_copy",
  "list_ini_history",
  "create_ini_group",
  "remove_ini_group",
  "remove_ini_group_member",
  "set_ini_group_include_new",
  "export_ini_share_code",
  "preview_ini_share_code",
  "import_ini_share_code",
  "get_new_character_panel_default_status",
  "save_new_character_panel_default",
  "restore_new_character_panel_default",
  // In-game settings can ask the launcher to update the already running
  // client instead of waiting for the next launch.
  "apply_nameplate_distance_patch",
  // Keybindings window: user.dat [keyboard] only (90 validated slots and four
  // flags); the bridge reloads them into the running client.
  "get_game_keyboard",
  "set_game_keyboard",
]);
