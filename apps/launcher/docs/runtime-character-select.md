# Runtime character select patch (client 1.127)

The character select screen in the classic (Shrouded Isles) style, with a
rested bar under each character, as one launcher runtime patch in
`btui_stats_panel.dll`, the same DLL and startup patch as the resizable Stats
panel (`docs/runtime-stats-panel-scale.md`). No client file is changed.

- **Classic screen.** The original (2001-2002) character select replaces the
  1.127 screen: a stone wall, pillars and an archway, from the early client's
  `charman/Main.tga` (the surviving discs are localised, so its painted words
  are painted out). Through the archway's opening is the Shrouded Isles night
  (its moonlit standing stones); PLAY, OPTIONS, QUIT and Delete Character are
  the Shrouded Isles words, cut out with alpha, with their highlighted (cursor
  over) and pressed states. `resources/character_select/make_art.py` builds
  it all (`*.tga` beside it, built into the DLL by
  `src/character_select_art.rc`); the arch is upscaled twice (Lanczos and a
  light sharpen). The 3D stone circle is hidden and the character stands on
  the floor before the archway.
- **Fitted to the window, using all of it.** The client lays character select
  out in a 1024 x 768 UI space stretched over the whole window. The art is
  drawn unstretched instead: on a 4:3 window it fills it. On a wider one
  (ultrawide included) it is zoomed in a little (up to 1.12, cropping the
  top, so the floor comes up under the character) and kept against the
  window's right edge, its far pillar ending the picture; the wall's plain
  left strip is laid out again, mirrored, to the window's left edge, darkening
  towards it. The
  list, QUIT and "Choose Realm" move most of the way to the window's left edge
  (`kEdgeReach`); PLAY, OPTIONS and Delete Character stay with the art.
- **Choose Realm.** The classic screen had no way back to realm select; the
  game's Realm control (`+0x184`/`+0x188`, ids `0x44a`/`0x44b`) is placed
  beside QUIT as "Choose Realm", drawn like the painted words:
  `make_art.py` sets it in Uncial Antiqua (`resources/fonts`, OFL, used at
  build time only) in the OPTIONS strip's own metal, outline and halo.
- **Classic list.** Down the left: "Name the Class (level N)" and "in Location"
  for each character in Georgia, in the stone grey of the painted words, red
  for the selected one and gold under the cursor, "Create New Character" for
  an empty slot, drawn sharp at the window's resolution with a drop shadow
  (GDI, `character_select_text_win.cpp`).
  Ten rows (the classic screen had eight), a little closer together. Choosing
  "Create New Character" goes straight to character creation, as it did: when
  the player clicks an empty slot (the button goes up over its row and the
  game has selected it), the list window's command method (vtable `+0x3c`,
  `0x5a5204`) is run with the Play control, which creates for an empty slot.
  A click, not a change of selection, so the same slot works again after
  cancelling out of creation, and the screen moving the selection itself as
  the characters arrive starts nothing.
- **Pages.** Blackthorn has two pages of ten characters per realm (the
  account's `CharacterPage`, also set by `/page` and the launcher). "Page 1
  Page 2" above the list shows the page in red; clicking the other page
  switches to it on the spot. The overview request (`0x4296ff`) writes its
  realm byte with `call 0x42c16c` at `0x429791`; that call is hooked, and on
  a switch the request also carries `0x50` and the page, which the server
  (`CharacterOverviewRequestHandler`, `CharacterPages.Set`) saves before it
  answers. The screen is then closed with result 5 (`+0x1288`), which the
  pregame loop answers by opening it again and requesting the list. The
  overview header's third int, which the client stores at `0xf96760` and
  never reads, carries the page shown: `0x5047` in the high half, the page
  count and the page in the low bytes. A server without it shows no labels.
- Clicks the patch acts on (an empty slot, a page) count only while the game's
  window is in front.
- **Rested moons.** Left of each character's name, the Shrouded Isles moon
  (cut from its background by `make_art.py`, `moon_icons.tga`) shows its rested
  pool as it will be at next login: a dark new moon when there is none yet, a
  half moon while it fills, a full moon with a silver glow when it is full.
  Hovering a character opens a tooltip beside it, a small window in the old
  style: the hall's own wall stone in a bevelled bronze frame with studs at its
  corners, the percentage, a gauge in ten bubbles like DAoC's experience bar, the bonus
  it pays (50%, or 100% with a Recruit a Friend boost), how long until it is
  full while logged out, and any realm standing or Recruit a Friend boost.
  Characters with no rested bonus (Race to 50) get neither, and a server that
  does not send the value leaves the list without them.
- Customize (a character's face, hair and size), which the classic screen
  never had, is a made word under OPTIONS (`customize_word.tga`, drawn like
  "Choose Realm" by `make_art.py`).

## Launcher control

- Always on. `BT_LAUNCHER_DISABLE_CHARACTER_SELECT=1` turns it off, for
  recovery or for comparison with the stock client.
- The entry stub loads the DLL once and calls the start export of each runtime
  patch that is on: `_BtuiStartStatsPanel@0` (the Stats panel setting) and
  `_BtuiStartCharacterSelect@0` (this). `statsPanelStartExports` in
  `node-src/services/stats-panel-scale.ts` picks them; the Wine helper does the
  same from `BT_LAUNCHER_STATS_PANEL` and `BT_LAUNCHER_CHARACTER_SELECT`.

## The rested value (server)

`PacketLib1126.SendCharacterOverview` writes seven bytes into each record's
24-byte appearance block, bytes 13-19, which client 1.127 copies but never
reads (it reads up to byte 12): `0x52`; tenths of a percent (LE16); hours until
full while logged out (LE16, 0 when full); the bonus percent; flags (1 larger
pool from realm standing, 2 faster fill where the character logged out, 4
Recruit a Friend boost).
`RestedExperienceUtil.GetProjectedRested` computes them the way
`ApplyRestedExperience` will at login: the stored buffer plus the offline
stretch since `LastLogoutTime`, with the account's realm standing (larger pool,
Home Turf fill rate where the character logged out) and the Recruit a Friend
refill, capped at the pool size.

## The patch (`native/btui-ingame/src/character_select_win.cpp`)

The character select frame `0x5a419f`: `call 0x65c380` (`0x5a41a5`, thiscall,
one argument) starts the frame, the camera draws the 3D scene, `call 0x575ff7`
(`0x5a41b2`) opens the UI pass, `call [eax + 0x60]; xor ebx, ebx` (`0x5a41bb`)
draws the list window, open dialogs follow, `call 0x5760b3` (`0x5a4253`) closes
the UI pass and `0x65c3b0` ends the frame.

- After the frame starts: the background is drawn, the stone circle is hidden
  (scene `camera + 0x154`, children `+0xb8`, count `+0xbc`; every plain node,
  vtable `0x7b1c18`, gets flag bit 0 at `+0x20`), and the camera's frustum
  (`+0x128`: left, right, top, bottom) is moved and scaled so the character
  lands on the rock. The game's own frustum is kept and the staged one derived
  from it each frame.
- The UI pass is drawn into the fitted 4:3 viewport and the full one is put
  back when it closes. The classic list and words are laid out in that UI
  space but drawn over the whole window, so on a wide window they sit at
  negative x or past 1024. The game takes clicks there too, once the list
  window's width (`+0x2c`, which stops clicks to its right) is widened to
  reach the window's right edge.
- The list window still draws (the game keeps its controls live for the mouse
  only while it does), with colour writes off so none of its art shows; the
  classic list and the lit state of the word under the cursor follow. Its controls are moved under what is drawn (`+4`
  x, y, width, height; the hit box at `+0x18`, top, left, bottom, right from
  the control's corner, is set to the whole rect, since otherwise it stays the
  size of the stock art): each slot's radio
  button and two text lines (`+0xe4`, `+0x10c`, `+0x134`, `+ 4 * slot`) to its
  row; Play `+0x164`/`+0x168`, Options `+0x174`/`+0x178`, Quit
  `+0x17c`/`+0x180` and Delete `+0x16c`/`+0x170` (icon and label, ids
  `0x442`-`0x44d`) to their words; Customize `+0x15c`/`+0x160` under OPTIONS; Realm
  `+0x184`/`+0x188` beside QUIT. Hover is read from the game's UI cursor
  (`0x99dfe8`, `0x99dfec`).
- The game's `GetCursorPos` import (`0x79c388`) is hooked. While character
  select is drawn fitted, the point is moved so that the game's own conversion
  (`UI size * client / client size`, in the mouse handler `0x42795b`) lands on
  the UI pixel under the real cursor. Button state comes from DirectInput and
  is not touched. The Stats panel's cursor hook calls through this import, so
  the two compose.
- `0x4181c1`, the overview handler's only `call 0x417f0f` (record reader:
  record in EAX, packet reader in EBX), is redirected to a stub that runs the
  reader and keeps the rested bytes by character name.
- The screen object is `[0x104c0bc]` while character select is open (0
  otherwise). Its slots start at `+0x34`, `0x1d4` apart (name `+0`, class
  `+0x40`, location `+0xa0`, level `+0x120`); the selected slot is at `+0x1284`
  and the usable slot count at `+0x1294`. Its list window `[+0]` holds each
  slot's radio button, first and second text line at `+0xe4`, `+0x10c` and
  `+0x134` (`+ 4 * slot`; x `+4`, y `+8`, height `+0x10`, shown `+0x48`), in UI pixels (`0x167be74` /
  `0x167be78`, 1024 x 768 at pregame, set by `0x442abd`). The device is the
  renderer's `+0xa8`, reached through the screen's camera (`+0x20`, renderer at
  camera `+0x188`).
- Every call site is byte-checked first; a mismatch logs
  `Character select: unexpected game code; not installed.` to
  `btui-stats-panel.log` beside the client and leaves it stock. Device state is
  saved and restored around the bar draw, as for the Stats panel grip.

## Realm select

Realm select is the classic screen too: the knot shield and "Choose Your
Realm" (`charman/chooserealm.tga`, its note about choosing another server
painted out, upscaled twice), fitted 4:3, its sky's outer strips stretched to a
wide window's edges. Its emblem panels light (gold) under the cursor and press
from `chooserealm_but.tga`; QUIT sits bottom left.

- The realm select frame ends with `call 0x65c3b0` (camera in ECX) at
  `0x5b5afb`; that call is redirected to draw the screen first, over the
  game's own. The screen object is `[0x104c0c0]` while open, its window
  `[+0]`.
- The window's controls (a list at window `+0x40`; node: next `+0`, control
  `+0xc`; id at control `+0x38`) are moved under the art: each realm's emblem
  button (ids `0x3e9`-`0x3eb`: Albion, Midgard, Hibernia) on its panel, its
  name (`0x3f0`-`0x3f2`) on "The Realm of ...", Quit (`0x3ec`/`0x3ef`) on
  QUIT; the realm columns, descriptions and second name lines
  (`0x3f3`-`0x3fe`) off screen. The window is widened (`+0x2c`) as on
  character select, and the cursor hook maps the cursor while either screen
  is open.

## Character creation (`character_creation_win.cpp`)

Character creation is drawn as the classic creation screen (`charman/chargen.tga`'s
layout) in front of the original (2001) creation background: a stone archway
with the character standing in it, from the 2001 client's `chargen.tga` (its
baked-in Korean labels, boxes and +/- painted out by `make_art.py`; outside the
4:3 rectangle the screen is black, as the art's edges are). The layout:
"Enter Name" and Generate at the top; Select Race, Select Class and Select Sex
down the left on SI's button plates, then the face rows; Points Left and the
eight attributes with SI's - and + down the right, the description box under
them; Cancel, Short / Average / Tall and Proceed along the bottom; the
character in the middle. Shared pieces (screen quads, the fitted 4:3 area, the
arch background) are in `character_screen_win.cpp`.

- One page: everything can be changed without pressing Proceed. On its first
  frame the race and class step goes straight on to the face step
  (`0x59c806`, which 1.127 normally runs once the server has passed the name);
  there, clicks on race, class, sex and Generate go through the race and class
  window's own command slot (`0x5a0689`; the customize window's Race/Class and
  Realm buttons sit under them as stand-ins) and `0x59c806` refreshes the
  page after a change. Proceed runs the name check (`0x59abc1`, EAX = screen,
  only while the step reads 4) and the check's reply (`0x59e0b3`, its
  `call 0x59c806` at `0x59e101`) presses the face step's Proceed instead.
  Typing the name needs the race and class step active (the keys go to its
  window). The page opens that way, so the name can be typed at once; later a click on the name box (the camera reset button stands in) sets
  the step to 4 with the page unchanged and gives the click again; the next
  press elsewhere (seen by a game window subclass), Enter or Tab sets it back,
  through `0x59c806` if race, class or sex changed meanwhile.
- Client 1.127 creates a character in two steps of one screen object
  (`[0xf9387c]`, step at `+0xe55c`): 4 is race, class, sex and name (window
  `[+0]`), 5 is face, size and attributes (customize window `[+4]`, the
  attributes window `[+8]`, normally opened by "Adjust Attributes"). Both steps
  use the classic layout: on step 4 the attributes and face rows are greyed,
  on step 5 race, class and sex are (only the chosen ones lit), and clicking
  them goes back to step 4 (the customize window's Race/Class button covers
  them).
- The creation frame `0x59d645` (screen in ESI) is patched at: frame begin
  `call 0x65c380` (`0x59d64a`: the arch behind the 3D scene, the stone circle
  hidden, the frustum staged so the figure stands in the middle), UI pass
  begin/end (`0x59d667` / `0x59d6be`: the fitted 4:3 viewport, as on character
  select), and the two `mov eax,[ecx]; call [eax+0x60]` window draws
  (`0x59d689` customize, `0x59d697` step 4 / attributes): the window draws with
  colour writes off after its controls are moved under the classic words, then
  the classic screen is drawn. Message dialogs draw after it, as stock.
- Attributes raised with the points show their value and name in gold (the
  creation screen keeps each attribute's raise at `0x245bba8`, eight ints).
- Words SI drew (its buttons' race, class and size words) are used whole from
  `words.tga`; headings and names SI never had are set from the same
  buttons' lettering cut into letters (`glyphs.tga`). All lettering is
  AI-upscaled from SI's 23-pixel rows (`make_art.py`'s third argument,
  Real-ESRGAN's `realesrgan-ncnn-vulkan.exe`, anime model, on a 2x Lanczos copy;
  faint speckle below 0.18 coverage cleared first) and kept at 4x, so it stays
  sharp on large windows. chargen.tga's own headings (about 13 pixels) are too
  small to upscale cleanly and are not used. Button states come from the label colours the game sets (red chosen, grey
  unavailable).
- Face rows: every row the customize window has (labels 1070-1089 left of
  x 780), arrow rows (Face, Hair Style, ...) and slider rows (Nose, Eyes, Jaw,
  Ears, Tusks, Lips, Mood, Skin Tone; slider vtable `0x951360`, value `+0x9c`,
  0 to `+0x94`). Sliders stay off screen; the row's - and + set the value one
  step and send the slider's command through the customize window's command
  slot. More than six rows go in two columns.
- Controls are known by address and id, and forgotten when a creation screen
  opens: the game reuses addresses, and a reused one must not inherit another
  control's off-screen place (that hid race and class buttons now and then).
- Controls: buttons carry a label at `+0x90` (text pointer `+0x7c`, colour
  floats `+0x80`); edit boxes and text areas keep a std::string at `+0x90`
  (the name box shows its caret as `<`). The customize window's rows differ
  by race; each row is a feature label (`1070`-`1079`) with the two buttons
  and value label level with it. Its "Size" row is Short / Average / Tall:
  the feature lock buttons (`1050`-`1052`, unused here) sit under those plates
  and the customize window's command slot (vtable `0x95ac98 + 0x3c`) is
  redirected to press the size arrows until the size matches.
- Base classes: SI's Fighter, Acolyte, Rogue, Mage, Elementalist, Disciple;
  Viking, Mystic, Seer, Rogue; Guardian, Stalker, Naturalist, Magician,
  Forester are offered instead of the advanced classes (the server starts them
  as base classes and its trainers promote them at level 5). Creation rebuilds
  its tables each time it opens (`0x5b0350`: Albion `0x5b0fe7`, Midgard
  `0x5b2558`, Hibernia `0x5b3ab5`, each making its realm's races first, then
  the attributes `0x5b46b8`). After the last, the base classes are registered
  with the game's own `0x5b04c2` (thiscall on a descriptor; tables, id, realm,
  primary stats, weights, race ids by value, 3; races as the server's
  `playerclasses/base` allow), and every other class record gets an expansion
  (`+0x28`) past the screen's (`+0x4c`), which keeps it out of the list.
- Hovering a base class shows, right of the left column, what it becomes at
  level 5 with the trainer's one-line description of each (the classes
  `MasterTrainer.cs` offers, so Heretic, Valkyrie, Warlock, Bainshee and
  Vampiir are left out). Those the chosen race cannot become (races as the
  server's `playerclasses` EligibleRaces allow) are greyed, with "Not open to
  a Norseman. Open to: Kobold or Troll." under them. The game reddens a label under the cursor as it does
  the chosen one, so a hovered plate keeps the look it had off the cursor
  (yellow unless chosen).
- The camera is kept at its full-figure distance (`+0xe57c` = `+0xe580`, placed
  by `0x59ee41`, screen in EBX), so step 5 does not close in on the head.
- Install checks every patched byte first; on a mismatch it logs
  `Character creation: unexpected game code; not installed.` and creation stays
  stock (character select is unaffected).

### Lowering a starting stat

A race stat above 60 may be taken down to 60, 10 points in all, each point
one more to spend at the usual 1/2/3 costs (server rule:
`CharacterStatValidator.StatLowerFloor` / `MaxLoweredPoints`, also used by
the launcher's Attributes respec window). 1.127's attribute minus (0x59b2c1)
only takes back points put in, and its plus (0x59b0e1) compares them
unsigned, so the attributes window's two calls (0x59ce42 plus, 0x59ce50 minus,
stdcall screen + stat index) go through `OnStatPlus` / `OnStatMinus`. A
lowered stat is kept as negative points put in (0x245bba8); the create packet
sends start + raised as a byte, so it arrives lowered. Lowered values draw in
dull red. A race change that leaves a lowered stat under the floor undoes that
lowering and takes its points back (every point is put back if they were spent).
Attribute arrows light only where a click does something (a dead one is
faded out), and a Re-allocate row under Points Left (its own row, so the
attributes start lower and sit closer together) counts the points still to be
freed: gold while points can be freed, grey at 0 (as it always is for a race with no stat over 60); hovering it shows a tooltip (the
class tips' box, shared as DrawTip) explaining the rule. The background's + column is painted out fully
(`PLUS_COLUMN` in `make_art.py`): its dim remnants used to hide under the
old row spacing.
