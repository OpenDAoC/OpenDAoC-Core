# btmod core: patching game1127 from feature DLLs

btmod is the shared core every launcher runtime patch uses to change the DAoC
client (game1127.dll) without editing client files. It follows the shape of
Diablo II modding frameworks such as D2.Detours: a DLL loaded before the game
starts hooks functions at addresses found by reverse engineering, from a
single table of named, typed symbols.

Code: `native/btui-ingame/include/btmod`, `native/btui-ingame/src/btmod`,
CMake target `btmod_core` (static, links MinHook). First user:
`btui_stats_panel` (docs/runtime-stats-panel-scale.md).

## Server setting

The Blackthorn server property `disable_btmod_runtime_patches` defaults to
`false`. Set it to `true` to skip btmod and optional runtime patches on the
next game launch. Restart the game to discard patches from a previous launch.
The launcher reads this setting from `char-select-mempatches`. This requires
a launcher that supports the setting, including its bundled helper on Wine.

## Pieces

| Piece                           | What it does                                                                                                                                                                                                                                                  |
| ------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `tools/game1127/symbols.tsv`    | Every game address a feature uses: functions, call sites, patched code ranges, globals. One row each, with a note on what it is.                                                                                                                              |
| `tools/game1127/gen_symbols.py` | Turns the TSV into `include/btmod/game1127_symbols.generated.h`. Copies each symbol's bytes out of a real game1127.dll, decodes call targets, checks `fn` rows against the REA/Ghidra function list, and emits a C++ function type for rows with a signature. |
| `btmod/game.h`                  | Live addresses (`game::Address(va)`), the client build check, and reads that survive bad pointers (`Read`, `ReadOr`, `Follow`).                                                                                                                               |
| `btmod/patch.h`                 | `Patcher`: one per feature. Queue hooks and byte patches, then `Commit()` checks every byte range against the recorded client and applies all of them or none.                                                                                                |
| `btmod/patch_registry.h`        | A per-process table of claimed byte ranges in shared memory, so separate DLLs (stats panel, character select, future mods) cannot patch the same instruction. A collision names the owner in `btmod.log`.                                                     |

## Adding a symbol

1. Find the address in `C:\games\btnew\re-game1127` (`scripts/fn.sh <addr>`,
   `export/functions.tsv`, `export/callgraph.tsv`, `export/strings.tsv`).
2. Add a row to `symbols.tsv`:
   - `fn`: a function entry you will hook. `size` = bytes to check (at least
     5, default 8). Give `signature` (`int __thiscall(void* self, int x)`) to
     get a `NameFn` pointer type.
   - `call`: one `call rel32` or `call [abs32]` you will redirect. `target` is
     the callee or pointer slot it must call.
   - `code`: any other range you overwrite (`CallFrom`, `JumpFrom`, `Write`).
   - `data`: globals, singleton slots, vtables. Not checked.
3. Regenerate and commit the header:

   ```
   python tools/game1127/gen_symbols.py --dll "C:\games\btnew\game1127.dll" --functions "C:\games\btnew\re-game1127\export\functions.tsv"
   ```

   `--check` fails if the committed header is out of date.

## Writing a feature

```cpp
#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch.h"

namespace sym = btmod::game1127::sym;

sym::RenderGeometryFn g_render_geometry{};
void __stdcall RenderGeometryHook(void* geometry) { /* ... */ g_render_geometry(geometry); }

bool Install(btmod::LogFunction log)
{
    static btmod::Patcher patcher("my-feature", log);
    patcher.Hook(sym::RenderGeometry, &RenderGeometryHook, &g_render_geometry);
    patcher.RedirectCall(sym::TooltipDrawCall, &TooltipDrawStub);
    return patcher.Commit();  // false: nothing changed, reason in btmod.log
}
```

- `Hook` detours a whole function; every caller goes through it.
- `RedirectCall` / `RedirectIndirectCall` change one caller only. The new
  target must keep the callee's register and stack conventions; use a naked
  assembly stub when the game passes values in registers (see
  `HeldItemDrawStub` in stats_window_scale_win.cpp).
- `CallFrom` / `JumpFrom` overwrite an instruction sequence; the stub must
  redo what it replaced.
- `HookExternal` hooks code outside the game image (D3D9 device methods).

Patchers live for the life of the process (make them `static`). `Revert()`
exists for tests and shutdown only: a game thread may be inside patched code.

## UI windows and controls (`btmod/ui.h`)

```cpp
// The name is a window template name as listed in btmod-ui.txt.
if (btmod::ui::Window window = btmod::ui::FindWindowByName("<template name>"))
{
    window.SetPos(10, 400);
    window.Resize(500, 220);
    if (btmod::ui::Control close = window.FindControl(0x65))  // ButtonClose
        close.SetShown(false);
}
```

- Windows are found by their XML template name (WindowDef `char[32]`).
  Controls have no runtime name: find them by ControlId (`ButtonMove`=100,
  `ButtonClose`=0x65, `TitleText`=0x68, ...) or by the template name or label
  in the window's definition.
- Reads work from any thread. Setters must run on the game thread, inside a
  hook (the Stats panel calls `ServiceDumpRequest` from its end-of-UI-frame
  hook). They call the game's own move, resize and show functions, so the game
  clamps to the screen and lays the controls out again; `Control::SetShown`
  writes the shown byte (+0x48), as the game has no setter.
- To see what exists, create `btmod-ui-dump.request` next to game1127.dll
  while the game runs: `btmod-ui.txt` appears with every XML window, its
  rect, visibility and controls.
- To try changes without writing code, put commands in `btmod-ui.cmd` next
  to game1127.dll, one per line; the game runs them within a second, deletes
  the file and logs each result in `btmod.log`:
  `move|resize <window> a b`, `show|hide <window>`,
  `cmove|cresize <window> <control id> a b`, `cshow|chide <window> <control id>`.
  Checked live 2026-11-04: `move map_window 900 300`, `resize map_window 420 520`,
  `show options_window`, `hide compass`, `cmove stats_index 1000 12 4`.
- **Inspector** (`btmod/inspector.h`): devtools for the interface.
  Ctrl+Shift+F12 toggles it. It outlines the window under the pointer (blue for
  XML windows, purple for native ones) and the control under it (gold), traces
  the window's other controls faintly, and labels them with template name,
  WindowId, ControlId and rects. Ctrl+Shift+F11 copies a snippet that reaches
  the hovered element, e.g. `btmod::ui::FindWindowByName("map_window").FindControl(1006)`.
  `inspect on|off` and `inspect at <x> <y>` in `btmod-ui.cmd` drive it without
  the keyboard. The Stats panel windows are outlined at their unscaled
  position when the panel is scaled.
- Windows made in pregame (character select) are not on the list `XmlWindows`
  walks; that screen still needs its own mapping.
- Layout offsets and their evidence are in `ui.h`; the RE notes behind them
  (z-order list at manager+0x6e8, XML window list at +0x36f6c, WindowDef and
  ControlDef layouts, XML parser `0x4ed565`) are summarised there too.

## Quick-chat wheel (`btmod/quickchat.h`)

Hold the wheel key (default: the key left of 1, on any layout), flick the mouse toward a slot and
let go: the slot's line runs exactly as if typed (`/g Incoming!`, `/wave`,
`/s gg`). Let go in the middle to cancel; scroll the mouse wheel while it is
open to change page.

- Off by default: it only opens when `btmod-quickchat.txt` has `enabled = on`
  (the default key clashed with players' own binds, such as attack mode).
- `btmod-quickchat.txt` next to game1127.dll holds the key and the pages. It
  is written with three default pages (Callouts, Emotes, Banter) on first use
  and reloaded within a second of being saved, so players can edit it while
  playing. Format and key names: `quickchat_config.h` (unit tested).
- Lines go through the client's own typed-line function (`ChatSubmitLine`,
  0x4164b4, the one its UI uses for `/settitle`), so slash commands, emotes
  and plain text all behave as typed, and the server's normal checks apply.
- It only opens in the world, and only while the game window has focus.
- `wheel open <page> <slot>` and `wheel release` in `btmod-ui.cmd` drive it
  without the keyboard (1-based).
- Drawn with `btmod/overlay.h`: premultiplied-alpha triangles and outlined
  GDI text cached as textures, with every device state saved and restored.

## Tree menu (`btmod/tree_menu.h`)

A Blackthorn tree button at the right end of the Stats panel's tab bar that
drops down a menu of Blackthorn windows. Off by default: add `enabled = on` to
`btmod-menu.txt` next to game1127.dll and restart the client. The same file can
list its own `Label = /command` entries. It only appears on a stock-sized
`stats_index` bar (192 wide, tabs 1000-1005); turning it on moves those tabs
closer together to make room.

## Rules

- Never hard-code a game VA in feature code: add it to `symbols.tsv`.
- One client build: `game::IsExpectedBuild()` compares the PE timestamp and
  image size with the generated header, and each symbol's bytes are checked
  again before patching. Patches written into the client file itself
  (`.btui`, `.btrot`) must not overlap btmod symbols, or the byte check fails
  safely and the feature stays off.
- Several features in one DLL share one MinHook instance; separate DLLs each
  have their own, which MinHook tolerates for different targets. The claim
  table stops two DLLs from taking the same target.
- game1127 is an EXE loaded at its preferred base 0x400000, so absolute
  addresses inside recorded bytes (`call [0x79c388]`) match the live image.

## Logs

`btmod.log` next to game1127.dll: one line per refused or applied patch set,
with the owner, symbol, live address and reason.
