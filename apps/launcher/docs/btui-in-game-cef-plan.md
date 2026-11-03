# BTUI In-Game CEF Plan

Status: accepted direction; updated for the Electron launcher migration.
The multi-window vertical MVP rendered successfully in the live Windows DAoC
client on 2026-07-16. Extended stability/performance testing and Linux
validation remain pending.

## Goal

Render the existing React BTUI inside Dark Age of Camelot's frame instead of
placing transparent desktop webview windows above the game.

The interaction contract is:

1. Clicking a React control sends pointer input to CEF without changing the OS
   foreground window.
2. Clicking a React text field gives BTUI logical keyboard ownership, so typed
   keys go to the input and not to DAoC.
3. Clicking the game outside a BTUI surface blurs the web UI and immediately
   returns logical keyboard and mouse ownership to DAoC.
4. Escape always releases BTUI keyboard ownership.
5. Switching ownership synthesizes releases where necessary so DAoC cannot be
   left with a stuck key or mouse button.

DAoC remains the foreground OS window throughout. The bridge changes input
routing inside that window; it does not focus a separate browser window.

## Decision

Use an out-of-process CEF off-screen-rendering host and a small 32-bit bridge
inside DAoC:

```text
Electron launcher
    |
    | starts/authenticates/monitors
    v
Native CEF host (Windows or Linux)
    |
    | versioned control protocol + shared pixel surfaces
    v
32-bit Win32 bridge DLL inside game1127.dll
    |
    | alpha-textured quads before the primary D3D9 frame is presented
    v
DAoC backbuffer
```

CEF stays outside `game1127.dll`. Only the small renderer/input bridge is
injected. This isolates Chromium crashes and memory use from the game and lets
the host be restarted independently.

On Linux, DAoC and the bridge remain Win32/x86 code running together under
Wine, umu, or Proton. The external CEF host is a native Linux build. DXVK or
wined3d translates the game's D3D9 calls after the bridge has drawn, so the
bridge can use the same D3D9 contract on both operating systems.

This is one architecture and one React application, but it still requires a
native CEF-host build for each desktop OS.

## Why CEF

CEF explicitly supports rendering web content off-screen for applications
that own their drawing framework. In that mode the host receives rendered
pixel buffers and forwards mouse, wheel, keyboard, focus, and resize events.

FiveM's NUI is the relevant GTA precedent: it uses CEF to run HTML, CSS,
JavaScript, React, and similar UI inside its game modification framework. CEF
provides the browser; FiveM's game integration turns browser output into game
textures and routes input.

WebView2 composition is not the selected solution. Its visual hosting is tied
to Windows DirectComposition and does not provide the shared Windows/Linux
D3D9 surface contract required here.

Primary references:

- [CEF general usage and off-screen rendering](https://chromiumembedded.github.io/cef/general_usage.html)
- [CEF render handler](https://cef-builds.spotifycdn.com/docs/145.0/classCefRenderHandler.html)
- [CEF browser input API](https://cef-builds.spotifycdn.com/docs/115.2/classCefBrowserHost.html)
- [FiveM NUI documentation](https://docs.fivem.net/docs/scripting-manual/nui-development/)
- [DXVK](https://github.com/ValveSoftware/dxvk)

## Components

### Launcher coordinator

The Electron main process remains responsible for login, updates,
starting or attaching to DAoC, session credentials, server connections, and
selecting the renderer mode.

Renderer modes remain available during rollout:

- `cefInGame`
- `externalOverlay`
- `companion`

The old renderer is the automatic fallback until the in-game path is proven.

### CEF host

The host will:

- create one windowless `CefBrowser` per visible BTUI route;
- serve the packaged Vite application through a locked-down application
  scheme in production;
- render only each BTUI window's real dimensions;
- publish premultiplied BGRA frames into double- or triple-buffered shared
  surfaces;
- cap ordinary UI at 30 FPS and suspend hidden browsers;
- consume input events from the bridge and forward them through
  `CefBrowserHost`;
- expose an asynchronous `BTUIRuntime` JavaScript bridge;
- report whether a text-editing element currently owns the keyboard;
- remain restartable without terminating DAoC.

The first portable renderer uses CPU pixel buffers and dirty rectangles.
CEF's accelerated handles are platform-specific (D3D11/12 resources on
Windows and native pixmap/dmabuf planes on Linux), while DAoC consumes D3D9.
Platform-specific accelerated paths can be added later behind the same surface
protocol.

### Shared protocol

Use a versioned, fixed-width ABI containing:

- protocol magic and version;
- surface capacity, current dimensions, position, visibility, and z-order;
- pixel format and stride;
- two or more frame slots with a monotonically increasing published sequence;
- a single-producer/single-consumer input event ring;
- logical keyboard-capture state;
- dropped-event and health counters.

The game render thread must never wait for the CEF host, launcher, network, or
an inter-process mutex. It consumes the newest complete frame or skips the
update.

### D3D9 bridge

The injected bridge will:

- find the game's primary D3D9 device;
- hook the appropriate frame and reset points;
- upload new shared frames to D3D9 textures;
- draw BTUI surfaces in z-order with premultiplied alpha;
- capture and restore all modified game state;
- safely recreate resources after a device reset;
- stop drawing without affecting the game when the host disappears.

The MVP established a non-negotiable implementation rule: the bridge may draw
only when render target 0 is the primary swap-chain backbuffer and the viewport
covers that full backbuffer. DAoC uses intermediate render targets around
`EndScene`; drawing into them corrupts later terrain, world, and character
passes. See `docs/btui-in-game-cef-implementation.md` for the proven render
contract and failure history.

The local `game1127-rectangle-overlay` experiment already proves 32-bit DLL
injection, D3D9 hooks, primary-backbuffer detection, and complete state-block
restoration against this client.

### Input bridge

The bridge initially subclasses DAoC's window procedure:

- pointer events over a BTUI rectangle are forwarded to CEF;
- clicks and wheel events handled by BTUI are not passed to DAoC;
- a click outside all BTUI surfaces sends a blur event and returns ownership
  to DAoC immediately;
- keyboard events are consumed only while CEF reports text/widget capture;
- Escape always exits capture.

The MVP must determine whether DAoC also consumes DirectInput independently of
window messages. If it does, the production bridge must filter consumed events
at `GetDeviceState`/`GetDeviceData` as well.

## Delivery phases

### Phase 0: contracts and baseline

- Record current focus failures, open latency, memory, CPU, and alt-tab
  behaviour.
- Define the surface, input, window-management, and runtime protocol versions.
- Define logical/physical coordinate scaling and persisted positions.
- Keep the Electron companion-window path as fallback.

### Phase 1: go/no-go MVP

- Render one transparent React route using CEF OSR.
- Publish its pixels through a shared surface.
- Draw the surface into DAoC's D3D9 frame.
- Route click, wheel, drag, text input, blur, and Escape.
- Exercise resize, alt-tab, device loss, host restart, and game exit.
- Repeat under Wine/umu using DXVK and wined3d on both X11 and Wayland.

Go criteria:

- no separate BTUI desktop window;
- no OS focus change while interacting;
- typing in React never moves the character;
- clicking DAoC restores game input immediately;
- no click-through when a React control consumes a click;
- no stuck keys or buttons after ownership changes;
- no game crash during a 60-minute run and 100 alt-tab/reset cycles;
- render-hook overhead below 2 ms p95 at 1080p with four representative
  surfaces;
- input round-trip below 50 ms p95;
- the Linux path works on X11 and Wayland without compositor overlay support.

Do not begin wholesale React migration until Windows and Linux pass this gate.

### Phase 2: decouple React from the desktop host

Introduce a `BTUIRuntime` interface for invoke/listen, window management,
input capture, session access, storage, and clipboard operations.

Provide:

- `ElectronBTUIRuntime` for the launcher renderer;
- `CefBTUIRuntime` for the in-game renderer;
- `BrowserPreviewRuntime` for Vite, Storybook, and Playwright.

The application has many `/btui` routes, so the runtime abstraction keeps
Electron IPC out of feature components and remains useful for CEF and previews.

### Phase 3: production CEF host

- Pin CEF versions and archive hashes.
- Add the production application scheme and navigation restrictions.
- Add authenticated local control IPC and protocol negotiation.
- Add watchdogs, structured logs, crash dumps, and development DevTools.
- Create, suspend, resize, and destroy browser instances on demand.

### Phase 4: production bridge

- Harden primary-swap-chain and reset handling.
- Add non-blocking multi-surface consumption and z-order.
- Complete mouse, keyboard, modifiers, cursor, clipboard, and IME support.
- Add DirectInput filtering if the MVP proves it necessary.
- Add frame time, upload size, skipped-frame, and input-latency diagnostics.

### Phase 5: staged BTUI migration

Migrate in increasing interaction risk:

1. BT menu, Tips, Journal.
2. Map and Craft.
3. Command Center, Chat, and forms.
4. Inventory, drag/drop, and context menus.
5. Remaining routes.

### Phase 6: Linux runners and packaging

- Integrate Wine/umu/Proton prefix discovery and startup.
- Validate native-host-to-Wine shared surfaces and local control IPC.
- Test Ubuntu, Fedora, SteamOS, X11, Wayland, DXVK, and wined3d.
- Ship CEF as a signed, hash-verified, versioned runtime pack so routine
  launcher updates do not repeatedly carry the full browser distribution.

If native-Linux-host shared memory is not reliable through Wine, the fallback
experiment is a Windows CEF host running inside the same prefix. That reduces
the IPC boundary but increases CEF-on-Wine compatibility risk.

### Phase 7: rollout

1. Developer flag.
2. Opt-in experimental renderer.
3. Canary cohort with automatic fallback.
4. Windows default.
5. Default on validated Linux configurations.
6. Retire external overlays only after sustained crash/performance evidence.

## MVP source scope

The first source tree lives under `native/btui-ingame` and contains:

- a platform-neutral shared surface/input protocol;
- Windows and POSIX memory-mapping implementations;
- a deterministic mock frame publisher for testing the D3D9 bridge without
  CEF;
- the CEF OSR host;
- the x86 D3D9 bridge DLL;
- a minimal injector;
- focused protocol tests.

The implemented multi-window extension adds a fixed-size session registry and
independent surface files. The current limit is 64 simultaneous windows, with
dynamic browser creation available for routes added by the launcher. The
bridge discovers additions/removals off the render thread, owns one D3D9
texture per visible window, draws in z-order, raises clicked windows, preserves
mouse capture through button-up, enforces one keyboard owner, and performs
alpha-aware topmost hit-testing. The CEF host accepts repeated startup window
specifications and creates one OSR browser per route.

This separates the uncertain rendering and input path from launcher lifecycle
integration. Once the vertical path works in DAoC, Electron will start and monitor
the host/injector and send create/close window commands using the same versioned
session protocol.

## Risks

| Risk                                          | Mitigation                                                                        |
| --------------------------------------------- | --------------------------------------------------------------------------------- |
| Wine injection or shared mapping fails        | Linux is part of the Phase 1 gate; compare native and in-prefix host variants     |
| Input leaks to DAoC                           | Test Win32 and DirectInput consumption early; explicit capture state and releases |
| CPU upload is expensive                       | Per-window surfaces, dirty rectangles, 30 FPS cap, idle suspension                |
| Chromium increases package size/security work | Separate runtime pack, pinned hashes, scheduled CEF updates                       |
| React becomes desktop-host-coupled            | Keep host access behind `BTUIRuntime`                                             |
| Bridge failure terminates the game            | Keep CEF external and keep render hooks allocation-free and non-blocking          |

## Estimate

The complete guarded rollout is approximately 12-16 engineer-weeks. With a
graphics/C++ engineer and a React/Electron engineer working in parallel, the
calendar estimate is approximately 8-12 weeks.
