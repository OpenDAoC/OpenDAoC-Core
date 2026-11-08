# btmod core: patching game1127 from feature DLLs

btmod is the shared core every launcher runtime patch uses to change the DAoC
client (game1127.dll) without editing client files. It follows the shape of
Diablo II modding frameworks such as D2.Detours: a DLL loaded before the game
starts hooks functions at addresses found by reverse engineering, from a
single table of named, typed symbols.

Code: `native/btui-ingame/include/btmod`, `native/btui-ingame/src/btmod`,
CMake target `btmod_core` (static, links MinHook). First user:
`btui_stats_panel` (docs/runtime-stats-panel-scale.md).

## Pieces

| Piece | What it does |
| --- | --- |
| `tools/game1127/symbols.tsv` | Every game address a feature uses: functions, call sites, patched code ranges, globals. One row each, with a note on what it is. |
| `tools/game1127/gen_symbols.py` | Turns the TSV into `include/btmod/game1127_symbols.generated.h`. Copies each symbol's bytes out of a real game1127.dll, decodes call targets, checks `fn` rows against the REA/Ghidra function list, and emits a C++ function type for rows with a signature. |
| `btmod/game.h` | Live addresses (`game::Address(va)`), the client build check, and reads that survive bad pointers (`Read`, `ReadOr`, `Follow`). |
| `btmod/patch.h` | `Patcher`: one per feature. Queue hooks and byte patches, then `Commit()` checks every byte range against the recorded client and applies all of them or none. |
| `btmod/patch_registry.h` | A per-process table of claimed byte ranges in shared memory, so separate DLLs (stats panel, character select, future mods) cannot patch the same instruction. A collision names the owner in `btmod.log`. |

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

## Inventory tools (`btmod/inventory.h`)

A toolbar under the Stats panel's inventory page, plus chat commands that
never reach the server:

- **Search box**: click it and type; matching backpack rows are outlined, the
  rest dimmed, and each bag button shows how many matches it holds. Words can
  be part of a name, a category (`weapon`, `armour`, `jewellery`, `consumable`,
  `shield`, `ranged`, `material`) or a test (`lvl>40`, `q>=99`). Enter reports
  the count in chat; Esc or a click elsewhere leaves the box. While the box has
  focus a low-level keyboard hook keeps the keys from the game; releases always
  pass, and focus ends after 20 s without typing (`btmod/text_input.h`).
- **Sort** (mode chip: type, name, level, quality), **Stack** (merges part
  stacks of the same item), **Tidy** (closes gaps, keeps the order). Sort turns
  into **Stop** while running.
- **Middle-click a backpack row** to lock it: sorting, stacking and tidying
  leave it alone. Locks are kept in `btmod-inventory.txt` next to game1127.dll.
- Commands: `/sort [type|name|level|quality|stop]`, `/stack`, `/tidy`,
  `/find <words>` (alone: clear). Local commands go through `btmod/chat.h`,
  which hooks the client's typed-line function; the wheel's Inventory page
  uses them too.

Every move is the client's own PlayerMoveItem request (`MoveItem`, 0x42aa21:
to, from, count), sent one at a time; the next waits for the server's
InventoryUpdate (or 0.9 s), and the plan is recomputed from what the client
then shows. The planner (`inventory_plan.h`) is portable and unit tested.

RE: items live in a static table, `0xF96FB0 + slot * 0x1D4` (name at +0x4C,
level +0x10, object type +0x20 & 0x3F, quality +0x34, count +0x40, 0 = 1;
empty = name[0] == 0; stack names arrive as "N name"). The inventory page is
the native window at manager+0x104: mode +0x5BCE0 (1 = inventory), bag
+0x529A8 (0-4, 8 slots each), rows at y 278 + 17i, bag buttons x 172-187.

## Quest tracker (`btmod/quest_tracker.h`)

The journal's quests and their objective counts, always on screen at the right
edge (about a third of the way down), in the style of the tracker in other
online RPGs:

- The header reads `Quests (n/25)`. Click it to fold the whole tracker.
- Each quest shows `[level] Name` in gold, then its objectives:
  `- Forest ettin slain: 3/7`. Done objectives turn grey. A quest with
  everything done, or only its "go back to the giver" goal left, shows one
  green line (`Ready to turn in`, or the finish goal's own text).
- When a count moves, that line flashes; a new quest's title flashes too.
- Click a title to fold that quest. Shift+click a title to stop tracking it.
  Drag the header (or any empty part) to move the tracker, and the corner
  triangle (shown on hover) to resize it: sideways sets the width, up and
  down the height cap (an outline shows the cap while dragging).
- The three bars in the header (on hover) open a settings panel beside it:
  text size, width, max height, background opacity, quest levels on/off,
  finished objectives on/off, flash on progress, lock position, and "Show
  all" for untracked quests, plus Reset and Close.
- `/tracker` toggles it; `/tracker show|hide|settings|all|reset|scale <0.6-2>`.
  Everything (position, size, options, folds, untracked names) lives in
  `btmod-quests.txt` next to `game1127.dll`.

Data: no packet hook. The QuestEntry handler (0x41e350) keeps one 16-byte
entry per journal index at 0x161d6d0: +0 name, +4 older quests' step text
(`[Step #n]: ...`), +8 goal block, +0xe level (u16). Index 0 is the personal
task line; 1.73+ servers send quests at 1-25. The goal block (0x41e1c6, 0x1464
bytes) holds the description at +0, the goal count at +0x100 (u8) and goals
from +0x104, 0x1f0 bytes each: +0 text length (u16), +4 text, +0x10 goal type
(u16, `DQRQuestGoal.GoalType`), +0x1a achieved (u8). Reward quests send goal
text as `Goal: Kill 7 forest ettin in Forest Sauvage. 0/7`;
`quest_tracker_model.h` turns that into `Forest ettin slain: 0/7` (kill verbs,
quoted names, a trailing `n/m` or `(n/m)`), and is unit tested
(`btmod_quest_tracker_tests`). The table is read four times a second; layout is
rebuilt only when it changes.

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
