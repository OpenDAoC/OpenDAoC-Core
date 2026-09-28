# How the native client UI loads

This guide follows UI loading in `C:\games\btnew\game1127.dll`: pregame and
in-game resource contexts, skin selection, XML includes, fonts and textures,
template registration, live control construction, adapters, character layouts,
and failure handling. It complements the [DLL reference](client-dll-reference.md).

## Build and scope

Inspected on 26 September 2026: 5,910,528-byte x86 PE, SHA-256
`3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`.
This is the replacement build noted in the networking chapter, with an additional
`.btrot` section. The UI addresses below were inspected against this build;
addresses are preferred virtual addresses at image base `0x00400000`.

Evidence is [saved here](research/client-ui-1127/README.md), including reproducible
disassembly and an inventory of all 172 loose XML files under `ui` and `pregame`.
All 172 parsed in the inventory check. That verifies XML well-formedness, not
successful rendering or compatibility of every native binding. The client was
not launched. No character INI, credentials or archive payloads were copied.

## The loading sequence

UI loading has several distinct stages. Parsing XML registers reusable resources
and templates. Later native code requests windows by template name and constructs
their controls. Character configuration chooses persisted panel state. Game data
then reaches those controls through native adapters and event handling.

```mermaid
flowchart TD
    Context[Pregame or in-game context] --> Roots[Choose XML, include and resource roots]
    Roots --> Main[Parse uimain.xml]
    Main --> Include[Recursively parse includes with fallback]
    Include --> Assets[Load fonts and textures]
    Include --> Templates[Register styles and window templates]
    Templates --> Lookup[Request window by template name]
    Lookup --> Window[Allocate live window and child controls]
    Assets --> Window
    Window --> Bind[Resolve adapters and native identities]
    Config[Default and character INI] --> Panels[Restore panel layout/state]
    Bind --> Panels
    Data[Game state and native actions] --> Visible[Displayed and interactive UI]
    Panels --> Visible
```

The code does not simply display every `WindowTemplate` as soon as its XML is
read. Template existence, live window existence and panel visibility are different
conditions. An off-screen saved position can hide an otherwise valid window.

## Pregame versus in-game roots

Bootstrap `0x4e3f5f` accepts a resource factory plus filename, XML directory,
include directory and asset prefix. It forwards the latter four values and the
factory to recursive loader `0x4f7719`. The loader stores the asset prefix in
global string object `0x0099e6ec`, logged as `g_resourceDir`.

| Context | Main XML | Include directory | Asset prefix |
|---|---|---|---|
| Pregame | `pregame/uimain.xml` | `pregame` | Empty string |
| In-game | `ui/uimain.xml` | `ui/<selected skin>` | `ui/` |

Pregame call `0x441d69` passes `pregame` twice and an empty prefix after creating
its resource factory. The shipped `pregame/asset.xml` consequently uses filenames
such as `ui/fonts/arial09.tga`, which already include the `ui/` part.

In-game call `0x4b9911`, inside constructor `0x4b96bd`, passes `ui`, the selected
skin path, and `ui/`. Thus `ui/uimain.xml` is the shared entry manifest; its
`styles.xml` include is looked up under the chosen skin. A `File` of
`fonts/arial09.tga` becomes `ui/fonts/arial09.tga`, not automatically
`ui/<skin>/fonts/arial09.tga`.

The raw direct-call scan finds these two calls to the bootstrap. This is not
proof that no indirect call or separate UI subsystem exists.

### Skin selection

The branch at `0x4b9847` reads integer `0x01494e80`, appends a directory to
`ui/`, and supplies it to the bootstrap:

| Value | Directory suffix |
|---|---|
| 1 | `minimal` |
| 2 | `classic` |
| 3 | `atlantis` |
| 4 | `albion` |
| 5 | `midgard` |
| 6 | `hibernia` |
| 8 | `custom` |
| Other values, including 7 | `isles` |

This is the observed selector mapping, not a claim that every directory ships
with this installation or that every number is exposed by the options screen.
The loose `ui` tree inspected here contains `atlantis`, `isles`, `fonts`, `maps`
and `uimain.xml`; it does not contain a `custom` directory.

## Recursive XML loading and fallback

`0x4f7719` builds `<XML directory>/<filename>`, calls `xmlParseFile`, then
`xmlDocGetRootElement`. It logs the requested path. When there is no usable
root, it constructs fallback directory `ui/%s` using global `0x0099cd40`, whose
on-disk pointer names `Atlantis` in this build.

If the current directory differs from the fallback directory, it recursively
retries the same filename with both XML/include roots set to that fallback.
The asset prefix and factory are retained. If it is already the fallback
directory, it reports that the interface may be corrupted and returns.
The diagnostic says “not found,” but this branch also follows failure to obtain
an XML root; it is not limited to a missing-file test.

After obtaining a root, the loader records the constructed filename in its
loaded-file collection and walks the root's immediate children in document
order. Tags are compared using `xmlStrcasecmp`; the tag vocabulary is therefore
case-insensitive on this path. This does not establish case rules for every
resource name or file lookup.

For `Include`, it reads node text with `xmlNodeGetContent`, combines it with
the include directory, checks the loaded-file collection through `0x4f2a74`,
and recursively loads it if absent. It logs already-loaded files instead of
loading that candidate again. There is also an “Include directive with no path”
diagnostic. The collection prevents repeated recorded paths; path canonicalization,
alias handling and all possible include-cycle cases have not been established.

The loader dispatches recognized resource/template children to native parsers,
advances through siblings, then frees the XML document. An unmatched top-level
tag reaches the next-sibling path without a parser call in this routine. That
does not imply all nested unknown tags are silent: some child parsers have
explicit warnings.

### What the installed manifests contain

`ui/uimain.xml` has 76 includes, spanning styles, chat, stats, inventory-related
panels, groups, quests, maps, options, combat, merchants, realm-war and floating
windows. `styles.xml` appears first; `assets.xml` appears near the end. The
Atlantis directory supplies every listed filename. Isles lacks 18 of them,
including several newer group/floating/menu windows; the fallback branch above
explains how a partial skin can still obtain those definitions.

`pregame/uimain.xml` has 18 includes, beginning with `asset.xml` and `styles.xml`
and including realm/character selection, character creation/customization,
confirmation dialogs, keyboard configuration, splash and login. All 18 exist
under `pregame` in the inspected installation.

Do not assume every skin must duplicate every XML file, or that putting a new
XML file in a skin directory makes it reachable. The include graph must actually
refer to it. Do not infer arbitrary dependency-order independence from these
manifests: template references and immediate resource loading have different
consumers.

## Complete top-level parser dispatch

These are all recognized top-level branches in `0x4f7719`. They are parser
entry addresses, not necessarily constructors of live controls. `Include` is
handled inline by recursive loading.

| XML tag | Parser |
|---|---|
| `TTFFont` | `0x4f2cff` |
| `Font` | `0x4f2f87` |
| `GdiFont` | `0x4f30b7` |
| `Texture` | `0x4f32c1` |
| `Canvas` | `0x4f33ba` |
| `ButtonTemplate` | `0x4f346c` |
| `VerticalResizeImageTemplate` | `0x4f3866` |
| `HorizontalResizeImageTemplate` | `0x4f3aa1` |
| `FullResizeImageTemplate` | `0x4f3cdc` |
| `VerticalScrollbarTemplate` | `0x4f4064` |
| `MenuTemplate` | `0x4f4358` |
| `ExpandableMenuTemplate` | `0x4f47d5` |
| `ComboBoxTemplate` | `0x4f4a0c` |
| `ListBoxTemplate` | `0x4f4f1d` |
| `TextAreaTemplate` | `0x4f56ea` |
| `StatusBarTemplate` | `0x4f59f9` |
| `ImageAreaTemplate` | `0x4f5b93` |
| `StatusIconTemplate` | `0x4f5cb0` |
| `IconTemplate` | `0x4f5e5c` |
| `ChatControlTemplate` | `0x4f5fea` |
| `CheckBoxTemplate` | `0x4f60ec` |
| `VerticalStatusBarTemplate` | `0x4f657e` |
| `CompassControlTemplate` | `0x4f6718` |
| `TreeControlTemplate` | `0x4f67f5` |
| `IconSetTemplate` | `0x4f6a5e` |
| `EditBoxTemplate` | `0x4f6b53` |
| `HorizontalSliderTemplate` | `0x4f6e0e` |
| `VerticalSliderTemplate` | `0x4f6f63` |
| `ImagePickerTemplate` | `0x4f70b8` |
| `TabsTemplate` | `0x4f724f` |
| `HorizontalResizeButtonTemplate` | `0x4f73bd` |
| `ListBoxHeaderTemplate` | `0x4f4bc5` |
| `WindowTemplate` | `0x4ed565` |

These associations follow the decoded comparison branches, rather than assuming
that the tag-pointer table and parser calls share an identical order.

## Fonts, images and resource names

`TTFFont`, `Font` and `GdiFont` have separate native parsers. The sampled in-game
asset definitions use TGA bitmap fonts (`button_small`, `arial9`, `title`, etc.)
and TTF chat fonts with fields such as `Height`, `Antialiased` and `Hint`.

The TTF and bitmap-font parsers combine `g_resourceDir` and `File` with `%s%s`.
No separator is inserted there; the caller's `ui/` prefix matters. The TTF path
checks the requested filename and has an explicit missing-file fallback to
`ui/fonts/MyriadPro-Regular.ttf` with internal name `myriad`. Registration still
uses the requested XML name at the surrounding factory layer. This fallback
does not prove a general fallback for all font formats or malformed fonts.

Texture parser `0x4f32c1` reads name and filename, uses the same prefix
concatenation, invokes wrapper `0x576848`, and registers through `0x4e4031`.
The wrapper calls engine helper `0x677330`, uses reference-counted objects, and
stores a null wrapped texture if that helper returns null. Image/style consumers
can therefore fail later even though their XML definitions were parsed.

`Texture` names identify loaded resources; style templates refer to those names
and texture regions. `TemplateName` identifies a reusable style, while `File`
identifies a filesystem resource. Neither is a substitute for a control's ID.
For resize-image factories, the binary has separate diagnostics for missing
template and missing texture, confirming these distinct lookup stages.

## Window templates become live windows

`WindowTemplate` parser `0x4ed565` allocates a `0x9c`-byte template using
constructor `0x53e67a`, then walks its XML children. It records a `Name`, window
dimensions/constraints, close/move/resize options, identity and child definitions.
With a name, it registers through `0x4e442b`; without one, it releases the
template rather than registering it. The factory's window-template collection
is referenced at factory offset `+0x48`.

Observed template-level vocabulary includes:

| Purpose | Fields |
|---|---|
| Template identity | `Name` |
| Native window identity | `WindowId` |
| Size and title region | `Width`, `Height`, `TitleWidth`, `TitleHeight` |
| Constraints | `MinWidth`, `MinHeight` |
| Resizing | `ResizeableWidth`, `ResizeableHeight`, `ResizeableTwoWayWidth`, `ResizeableTwoWayHeight` |
| Frame controls | `CloseButton`, `CloseButtonOffset`, `MoveButton`, `TopRightResizeButton`, `BottomRightResizeButton`, `BottomLeftResizeButton`, `ResizeButtonOffsetX`, `ResizeButtonOffsetY` |

The spelling `Resizeable` is present in the assets. Field-specific defaults and
the exact meaning of every numeric constraint are not fully reconstructed here.

Lookup `0x4e3f1d` searches the named template and falls back to `notfound` if
absent. Bootstrap `0x4e3f5f`, after XML loading and `xmlCleanupParser`, explicitly
creates that fallback template with text `NOT FOUND` and dimensions set to 100.

Factory `0x4e3ec0` uses that lookup, allocates a `0xbc`-byte live window, and calls
`0x53f95b`. The constructor retains the factory at live-window offset `+0xb4`
and the source template at `+0xb8`, applies template dimensions/options, and
calls child-builder `0x53e7f5`.

The child-builder iterates the template's definition collection and switches on
the definition type through a 37-entry table for values 1–37. Its cases call
control-specific factories, resolve needed adapter names, and attach controls
through common helpers. A button case, for example, calls `0x4e2e4a` and emits
`couldn't construct button` if creation fails. Successfully parsing a button
definition is therefore not proof that its referenced style/resources produced
a live button.

## IDs, adapters and native actions

Four names that often look interchangeable have different roles:

| XML concept | Example | Role |
|---|---|---|
| Window template `Name` | `stats_attributes` | Resource-factory lookup |
| `WindowId` | `StatsAttributes` | Native window identity |
| `ControlId` | `BackgroundImage` or a numeric string | Control identity inside a window |
| Adapter name | `stats_name` | Named source of display/state data |

In `stats_attributes_window.xml`, a `LabelDef` uses `FontName=Arial11` and
`Adapter=stats_name`, while its background uses a `FullResizeImageDef` with
`TemplateName=dlg_lg_notitle_noresize`. This links one window to a font registry,
a data adapter and an image template; those are separate dependencies.

Child construction performs named adapter lookups, including calls to
`0x4b6de7`, `0x4b6e3e` and `0x4b6e95`. The inspected helpers search separate
collections and return zero if a name is absent. The binary also has registration
diagnostics for scalar, text, icon-list, two-column-list, complex-listbox, color,
chat and edit adapters. The saved inventory records adapter strings per file;
it does not claim to reconstruct every adapter's producer or update cadence.

Event fields describe native actions. For example, `command_window.xml` uses
`OnClickEvent` values `ToggleAttackMode`, `Sprint`, `ToggleSitting`, `Follow`,
`Stick` and `Face`. Other definitions expose change and shift-click events.
These values need corresponding client behavior; inventing an event or adapter
string in XML does not itself implement new gameplay. This chapter documents
loading and binding boundaries, not every event handler's implementation.

## Applying character layout and defaults

Wrapper `0x47e10f` constructs the in-game UI through `0x4b96bd`, stores it at
global `0x0104c2bc`, and then calls panel loader `0x4c66ca`. This proves the
ordering between resource/UI creation and the panel-loading phase.

The current-build slice revalidates these selection steps:

1. Determine display dimensions and a width bucket.
2. Try `default.ini` with `[Panels-WIDTHxHEIGHT]`; otherwise choose
   `default%d.ini` using the width bucket.
3. Construct `%s-%d.ini` for the character and state suffix, pass through the
   profile-resolution/migration helper and check existence.
4. Try legacy `%s.ini` if needed; if no character file exists, use defaults.
5. Open default and selected-profile readers separately. Defaults try the
   resolution-specific section and then `[Panels]`; the character branch uses
   `[Panels]`. The inspected continuation also reads `Alpha`.

The earlier [INI chapter](client-loading-architecture.md#8-ini-and-configuration-loading)
documents resolver/migration and save-side evidence from its explicitly named
build. The UI investigation does not inspect private character file contents or
infer a universal profile directory. Different panels have different record
formats; not every comma-separated setting means X/Y/width/height.

Changing XML dimensions or shipped defaults may leave an existing character's
persisted state in effect. Diagnose the chosen profile and resolution alongside
the XML template rather than assuming a failed reload.

## Reapplication, teardown and reload limits

`0x47e632` checks the current UI pointer and calls `0x4c66ca` with it and two zero
arguments. This is a confirmed panel/layout reapplication path. It does not call
the XML bootstrap in this wrapper, so it is not evidence of a full skin reload.

The loaded-file list has cleanup code at `0x4f7d54`/`0x4f7d61`. A raw direct-call
scan finds a caller at `0x4e2bd3`; its surrounding ownership/lifecycle has not been
fully traced. Clearing include bookkeeping, destroying live windows, releasing
resource factories and rebuilding them should not be conflated.

No file watcher, guaranteed live XML reload command, complete texture cache
eviction rule or device-reset UI reconstruction sequence is established by this
work. The external `btui_game_bridge.dll` is another implementation boundary;
the native XML path documented here does not explain added bridge panels.

## Diagnosing loading failures

| Symptom | Relevant layer and evidence |
|---|---|
| Skin edits have no effect | Confirm selector, selected include directory and whether the edited file is included |
| Default-looking window in a custom skin | Check recursive fallback and the requested path in loader logs |
| `NOT FOUND` window | Named window template lookup fell back; check `Name`, includes and registration |
| Window exists but a button/image is absent | Child factory failure, missing style or unresolved texture |
| Font differs from XML choice | Check composed filename and the TTF missing-file fallback |
| Label is blank or data never updates | Adapter spelling/type and corresponding native producer |
| Button displays but does nothing | Native event/control identity and binding, rather than XML parsing alone |
| Panel is missing or misplaced after an edit | Selected character profile, panel visibility and saved position |
| Duplicate-include diagnostic | Already-recorded constructed path; inspect include graph |
| XML edit appears ignored after layout reset | Layout reapplication does not establish XML resource reconstruction |

The evidence covers the complete top-level dispatch vocabulary and the principal
resource-to-template-to-window loading path. Exhaustive semantics of every child
field, every adapter/event, duplicate resource-name replacement, all allocation
failure paths, and actual runtime rendering remain outside the verified coverage.
