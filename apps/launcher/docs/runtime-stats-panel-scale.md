# Runtime resizable Stats panel (client 1.127)

The inventory/Stats panel can be enlarged with a grip in its top-right corner.
It is a launcher runtime patch: `btui_stats_panel.dll` ships in the in-game UI
runtime (`%LOCALAPPDATA%\Blackthorn\btui-cef\<version>`), and the launcher loads
it into the game while the process is still suspended. No client file is
rewritten or added: not `game1127.dll`, not `btui_game_bridge.dll`.

## Launcher control

- Setting: **Gameplay → Inventory window → Resizable inventory window**
  (`uiOptions.statsPanelScaleEnabled`, default on). Applies at the next start.
- `BT_LAUNCHER_DISABLE_STATS_PANEL_SCALE=1` turns it off, for recovery or for
  comparison with the stock client.
- `BTUI_STATS_PANEL_DEV_DLL=<path>` loads a locally built DLL instead of the
  runtime's (kiki sets it to the env's `build-win32` output).
- Windows: `resolveStatsPanelDll` (`node-src/services/stats-panel-scale.ts`)
  picks the DLL and `applyStatsPanelStartupPatch`
  (`node-src/native/stats-panel-patch.ts`) installs it from
  `launchWindowsGameSuspended`.
- Linux: the launcher sets `BT_LAUNCHER_STATS_PANEL=1` and the Wine-side helper
  loads `btui_stats_panel.dll` from its own directory
  (`native/btui-ingame/src/stats_panel_patch_win.h`). Custom launch commands
  bypass the helper and do not get the panel, like the other startup patches.
- Failure is never fatal: an unrecognised client keeps its stock panel.

## The startup patch

The client entry point (the stock CRT entry `push imm8; push imm32`, or the
Blackthorn bridge loader `pushfd; pushad; push imm32`) is checked and its first
seven bytes are moved into a remote stub; `push stub; ret` takes their place.
The stub saves every register and flag, loads `kernel32.dll` through the
client's own `LoadLibraryA` import (both import slots are verified by name
before the loader binds them), resolves `LoadLibraryW` so the runtime path need
not be ANSI, loads the DLL, calls `_BtuiStartStatsPanel@0`, then runs the moved
bytes and continues at entry + 7. The DLL's start export only creates a thread;
the work happens once `d3d9.dll` is loaded.

## What the player gets

- Drag the grip to scale the panel 1×–3× from its top-left corner; it stays on
  screen. Double-click the grip to reset. The scale is saved per Windows user in
  `%LOCALAPPDATA%\Blackthorn\btui-cef-layout\native-stats.scale`.
- Every tab scales: the native inventory page, the XML tab bar and the XML
  pages (attributes, magic, …), with popups opened from the panel (the money
  chooser), the item tooltip and the item held on the cursor.
- Text is drawn again at the panel's resolution rather than enlarged:
  - the inventory page's bitmap-font strings, into a high-resolution copy of the
    window image (`stats_window_text_win.cpp`);
  - the XML pages' Arial and brit9 bitmap fonts, as k× atlases with the same
    layout (`stats_window_fonts_win.cpp`);
  - TrueType fonts (the tooltip's Myriad Pro) from their own font files, as k×
    copies of the game's glyph-cache atlas, rebuilt when the cache changes.

  Decorative fonts (buttons, titles, Barbedor) and all icon and frame art are
  enlarged with point sampling to keep adjacent atlas borders out of the panel.

## How it works (`native/btui-ingame/src/stats_window_scale_win.cpp`)

- The UI manager draws every window, native and XML, from one z-ordered list:
  the call at `0x4cf1d7` is replaced to scope each panel adapter's draw
  (manager `+0x68`, `+0xec`, `+0xf0`, `+0xf4`, `+0x370c8`, `+0x370cc`,
  `+0x370d0`).
- Quads go through `0x576061` (one parentless NiTriShape in pixel space); while
  a panel window draws, its world transform is scaled about the panel origin
  and restored afterwards. `0x517b8a` is taken over so the texture of the batch
  being drawn is known.
- The cursor DAoC reads at `0x427975` (`call [GetCursorPos]`) is mapped back
  into the unscaled panel when the panel is topmost under it, so the game's own
  hit-testing, drag and drop and tooltips keep working. The held item
  (`0x4cf1f2`) and the tooltip (`0x4cf1f7`) are drawn at the panel's scale at
  the real cursor and beside the hovered element.
- The frame is closed and the grip drawn just before the tooltip, when every
  window has been drawn; the grip's input goes through a subclass of the game
  window. The DLL hooks no `EndScene`/`Reset`, which the btui bridge owns, and
  restores every device state it changes instead of using state blocks.

Every hooked site is byte-checked before patching; a mismatch logs
`Stats window scale: unexpected game code; not installed.` to
`btui-stats-panel.log` beside the client and leaves the client stock.
