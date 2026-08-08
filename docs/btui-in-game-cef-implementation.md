# BTUI In-Game CEF Implementation

Status: Windows multi-window rendering proven inside the live DAoC client on
2026-07-16. Launcher lifecycle integration and Linux/Wine validation remain.

## What this implements

BTUI React routes render inside Dark Age of Camelot's D3D9 frame instead of in
transparent desktop windows. DAoC remains the foreground OS window.

The working vertical slice supports:

- dynamically created independent BTUI windows, bounded by the shared registry;
- one off-screen CEF browser per React route;
- independently sized, positioned, visible, and ordered surfaces;
- premultiplied-alpha composition into DAoC's final backbuffer;
- click-to-front and alpha-aware topmost hit testing;
- pointer capture through mouse-up;
- one logical keyboard owner at a time;
- React text input followed by immediate return to DAoC input;
- host-side restart and bridge-side discovery of surface additions/removals.
- command-driven show/hide parity for the legacy plain slash-command toggles.

## Process architecture

```text
Vite or packaged BTUI assets
        |
        v
32-bit CEF OSR host
  one CefBrowser per route
        |
        | premultiplied BGRA frames + input rings
        v
mapped window registry + one mapped surface per window
        |
        v
32-bit injected DAoC bridge
  one D3D9 texture per window
        |
        v
primary full-viewport DAoC backbuffer only
```

CEF remains out of process. Chromium failure or restart therefore does not
directly terminate `game1127.dll`. Only the small D3D9/input bridge is injected
into the game.

## Source map

- `native/btui-ingame/src/cef_host.cpp`: creates CEF OSR browsers, publishes
  frames, and forwards native input to CEF.
- `native/btui-ingame/src/bridge_win.cpp`: discovers windows, uploads textures,
  composites them into DAoC, and routes Win32 input.
- `native/btui-ingame/include/btui/protocol.h`: fixed-width surface and input
  ABI shared by Windows and Linux builds.
- `native/btui-ingame/src/shared_surface.cpp`: Windows file mappings and POSIX
  `mmap` implementation.
- `native/btui-ingame/src/window_registry.cpp`: window discovery, z-order, and
  focused-window ownership.
- `native/btui-ingame/src/injector_win.cpp`: minimal x86 DLL injector.
- `native/btui-ingame/src/mock_host.cpp`: deterministic three-window publisher.
- `native/btui-ingame/src/registry_probe.cpp`: frame, focus, and input probe.
- `src/http/http.ts`: distinguishes Electron, CEF in-game, and ordinary web hosts.
- `src/btui/components/BTUIProvider.tsx`: applies a transparent document root
  for CEF while retaining the black background used by browser previews.

## Shared multi-window model

The registry contains lightweight descriptors, not pixels. Every descriptor
has a stable ID, key, z-order, generation, and mapped-surface path. Each window
surface independently contains:

- current position, dimensions, stride, and visibility;
- two premultiplied BGRA frame slots;
- a monotonically increasing published-frame sequence;
- a single-producer/single-consumer input ring;
- keyboard-capture and health counters.

Keeping pixels in separate mappings prevents a large Map repaint or resize
from overwriting Craft, Items, or another window. The bridge discovers registry
changes on a background thread; the render hook never opens files or waits for
the CEF host. Launcher-owned registries live in isolated per-launch session
directories. The bridge requires the explicit inherited registry path and only
renders a surface after its host heartbeat advances; abandoned disk mappings
therefore cannot reappear after a reboot or a direct `connect.exe` launch.

## D3D9 composition contract

The most important rule is:

> Draw BTUI only when render target 0 is the real swap-chain backbuffer and the
> viewport covers that complete backbuffer.

DAoC calls `EndScene` while different render targets may be active. Drawing
unconditionally at every `EndScene` writes BTUI pixels into intermediate world,
terrain, or character render targets. Those textures are later consumed by
DAoC and appear as black terrain, silhouettes, or other scene corruption.

`IsPrimaryBackBuffer` prevents this by requiring both:

1. `GetRenderTarget(0)` and `GetBackBuffer(0, 0, MONO)` return the same surface;
2. the current viewport begins at `(0, 0)` and matches the full backbuffer.

Only then does the bridge:

1. capture `D3DSBT_ALL` state;
2. explicitly save stream 0 and the index buffer;
3. bind a bridge-owned vertex buffer;
4. configure the complete fixed-function texture and blend pipeline;
5. draw visible windows back-to-front;
6. restore captured state and explicit geometry bindings.

CEF supplies premultiplied BGRA, so composition uses:

```text
source blend      = ONE
destination blend = INVSRCALPHA
blend operation   = ADD
```

Fully transparent texels are rejected with an alpha test before touching the
backbuffer. Texture stages 1-7 are disabled during composition so DAoC's
previous fixed-function configuration cannot alter the overlay.

Do not remove the primary-backbuffer guard as an optimization or simplification.
It is a correctness boundary, not merely a performance check.

## React transparency contract

CEF OSR is created with a transparent browser background. The document must
also remain transparent outside the actual BTUI artwork.

Ordinary non-launcher web previews add `body.is-web`, which deliberately supplies
a black page background. CEF uses `body.is-cef-ingame` instead. Treating CEF as
a generic web preview makes every surface rectangular and opaque.

A healthy surface usually has both zero-alpha and nonzero-alpha pixels. A
completely opaque route can be legitimate if its artwork fills the window, but
it should be checked when unexpected black rectangles appear.

## Input ownership

The DAoC window remains physically focused. Input ownership is logical:

- the topmost non-transparent BTUI pixel receives pointer input;
- mouse-down raises and captures that BTUI window;
- mouse-up returns to the window that received mouse-down;
- Shift + left-drag repositions the grabbed BTUI window and consumes the drag
  before it reaches React or DAoC;
- dragging the bottom-right corner uniformly resizes only that BTUI surface;
- the React close control hides its current CEF surface without destroying the
  preloaded browser, allowing the matching slash command to reopen it;
- launcher startup resets every preloaded surface to hidden before injecting,
  including when reusing a CEF host left alive by an earlier game session;
- focusing an input, textarea, or contenteditable element enables keyboard
  capture for that browser;
- focusing a different BTUI window blurs the previous owner;
- clicking outside every BTUI surface or pressing Escape releases capture and
  returns keyboard input to DAoC.

The current bridge operates on Win32 window messages. Whether DAoC also needs
DirectInput filtering must still be measured before production rollout.

## Command-driven visibility

CEF browsers can be created on demand so adding a React route does not require
another startup argument or native route definition. Their shared surfaces are
hidden by default. The
React `OpenWindowHandler` detects `btuiHost=cef` and sends the resolved route to
the native CEF host instead of navigating the current browser.

Launcher-controlled CEF routes receive the current game API token through the
shared registry. The launcher republishes it on every game launch, including
when reusing a CEF host from an earlier login. The host observes the registry
generation, updates every browser's local storage, and emits an auth-change
event without exposing the JWT in a command-line argument.

Hidden launcher-controlled routes defer player-dependent API requests until
their surface is shown. If DAoC is still connecting, `no player found` is
treated as a valid authenticated session that is not ready yet and player info
is retried while the window remains visible. This prevents failed preload
responses from being cached as real inventory, quest, or crafting data.

The plain legacy toggle commands are `Map`, `Craft`, `Group`, `Inventory`,
`Items`, `Template`, and `MiniMenu`. With no payload, the first command shows
the matching surface and the next command hides it. Other window requests and
all payload-bearing requests force-show the target; for example, `Enhance`
shows the preloaded Craft browser and switches its stored tab to Enhance.

Every preloaded browser can receive the same SignalR event. Native requests
include a deterministic signature, and the host ignores identical signatures
received within 500 ms. This prevents four CEF pages from applying the same
toggle four times. Only the target route changes visibility; other BTUI windows
keep their current state.

Use `--show-at-start` to retain the old all-visible startup behavior for
standalone rendering and input diagnostics.

### Integrated local launcher mode

On Windows, `npm run local` now sets `BTUI_CEF_MODE=1` and
`VITE_BTUI_CEF_MODE=true`. When the player launches or reconnects to DAoC, the
Electron main process starts the preloaded hidden CEF host, passes the current game API
token through the child environment, republishes it through protocol-v2 shared
auth state, and retries bridge injection until the game process exists. An
older running host with an incompatible registry is restarted automatically.
The Electron launcher remains the single SignalR command authority.

`OpenWindowHandler` routes supported windows to `request_cef_window`, which
invokes the small cross-platform shared-surface control helper. Consequently a
plain `/craft` toggles only the Craft surface and does not create a WebView2
window. The CEF pages use `btuiController=launcher`, so they do not establish
duplicate SignalR command subscriptions. The automatic floating UI and BT menu
WebView startup is also suppressed in this development mode.

The local runtime currently preloads Map, Craft, Items, Command Center,
Inventory, Group, Template, and MiniMenu. Dynamic creation for the remaining
routes is still a follow-up.

## Reproducing the proven Windows test

From `D:\Projects\blackthorn\bt-launcher`, start Vite:

```powershell
npm run dev
```

Start the CEF host from its directory. Each repeated `--window` value is
`key|url|width|height|x|y`:

```powershell
cd native\btui-ingame\build-cef-win32\bin\Release

.\btui_cef_host.exe `
  '--registry=D:\Projects\blackthorn\bt-launcher\native\btui-ingame\build-win32\bin\Release\btui-mvp.registry' `
  '--window=map|http://localhost:1420/btui/map?mock=1|976|641|20|20' `
  '--window=craft|http://localhost:1420/btui/craft?mock=1|760|572|500|250' `
  '--window=items|http://localhost:1420/btui/itemdatabase?mock=1|950|620|900|80' `
  '--window=command|http://localhost:1420/btui/commandcenter?mock=1|640|456|300|100'
```

The four surfaces will initially be hidden. The example uses `mock=1` for its
original rendering test. For slash-command testing, use an authenticated CEF
profile and omit `mock=1`, then type `/craft`, `/map`, or another supported
command to toggle its configured route. For probe-only testing, append
`--show-at-start` to the host command.

Wait for the routes to paint, then inspect them:

```powershell
cd D:\Projects\blackthorn\bt-launcher\native\btui-ingame\build-win32\bin\Release
.\btui_registry_probe.exe .\btui-mvp.registry
```

Build the current x86 bridge from source rather than depending on one of the
temporary `fixed*` diagnostic build directories:

```powershell
cd D:\Projects\blackthorn\bt-launcher
cmake -S native\btui-ingame -B native\btui-ingame\build-win32-current `
  -A Win32 -DBTUI_BUILD_BRIDGE=ON -DBTUI_BUILD_CEF_HOST=OFF
cmake --build native\btui-ingame\build-win32-current --config Release
```

Either set `BTUI_MVP_REGISTRY_PATH` before starting DAoC or place/link the
registry beside the bridge DLL. Then start DAoC and inject:

```powershell
cd native\btui-ingame\build-win32-current\bin\Release
.\btui_bridge_injector.exe
```

If surfaces were hidden during diagnostics, restore them with:

```powershell
.\btui_registry_probe.exe .\btui-mvp.registry --show-all
```

## Validation completed

The following have been exercised successfully:

- portable and x86 protocol/registry tests;
- four concurrent real React routes in CEF OSR;
- independent nonempty frames for Map, Craft, Item Database, and Command Center;
- synthetic click into a real Command Center input;
- character input causing a new CEF frame;
- keyboard capture release and focus transfer to another BTUI window;
- click-to-front z-order updates;
- live injection and multi-window rendering inside DAoC;
- transparent composition without corrupting world or character rendering;
- DAoC character rendering after the bridge-owned vertex-buffer change.

This does not yet satisfy the complete production go gate. Long-duration,
device-reset, resolution-change, DirectInput, performance, and Linux/Wine tests
remain.

## Failure history and diagnostics

### Full black window rectangles

Symptom: every CEF window had a rectangular black background and probes showed
`nonzeroAlphaPixels == width * height`.

Cause: `BTUIProvider` applied the normal browser-preview `body.is-web` class to
CEF. That class intentionally paints the document black.

Fix: identify `btuiHost=cef`, remove `is-web`, and apply `is-cef-ingame` with a
transparent background.

### Character rendered as a black silhouette

Symptom: UI rendered, but the DAoC character mesh became black or disappeared.

Contributing risk: the first renderer used `DrawPrimitiveUP`, which explicitly
clears stream source 0 after drawing. Sharing that device state with DAoC is
fragile.

Fix: use a bridge-owned vertex buffer with `DrawPrimitive` and defensively
restore the game's stream and index bindings.

### Terrain and world geometry became black

Symptom: black regions followed terrain/world geometry while BTUI remained
visible. Hiding every BTUI surface immediately removed both the UI and the
corruption.

Cause: the `EndScene` hook drew without confirming that the primary backbuffer
was active. BTUI therefore contaminated DAoC intermediate render targets.

Fix: require the real primary backbuffer and full viewport before every overlay
draw. This was the decisive correction validated in the live client.

### Nothing appeared after switching build directories

Symptom: injection succeeded but no BTUI textures appeared.

Cause: the bridge defaults to a registry beside its own DLL, while CEF was
publishing to a registry under another build directory.

Fix: use `BTUI_MVP_REGISTRY_PATH` inherited by the DAoC process or put a hard
link/copy of the registry at the bridge's expected path.

## Remaining production work

- Electron-owned host/injector startup, shutdown, and health monitoring.
- Runtime create, close, move, resize, hide, and persist-window commands.
- Authentication/session handoff without development query flags.
- Dirty-rectangle texture uploads and render-hook performance telemetry.
- Broader DirectInput verification, including buffered/custom data formats;
  standard keyboard-state filtering is implemented.
- Clipboard, IME, cursor shape, drag/drop, and accessibility completion.
- CEF sandboxing, navigation restrictions, signed runtime packaging, and
  pinned dependency hashes.
- Wine/Proton with DXVK and WineD3D on X11 and Wayland.
- Long-duration play, reset, resolution, alt-tab, and crash-recovery testing.
