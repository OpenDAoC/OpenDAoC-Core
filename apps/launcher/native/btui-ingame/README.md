# BTUI in-game MVP

This project is the first vertical implementation of the architecture in
[`docs/btui-in-game-cef-plan.md`](../../docs/btui-in-game-cef-plan.md).

The proven Windows implementation, D3D9 invariants, failure history, and live
DAoC test procedure are documented in
[`docs/btui-in-game-cef-implementation.md`](../../docs/btui-in-game-cef-implementation.md).

It deliberately stays independent from the Electron launcher lifecycle so the
shared frame and input path can be developed and verified inside DAoC.

## Current pieces

- A versioned, fixed-width shared surface and input-ring protocol.
- Windows file mappings and POSIX `mmap` using the same on-disk ABI.
- A deterministic mock publisher that lets the D3D9 bridge be tested before
  CEF is available.
- Surface and registry probes that verify complete non-transparent frames,
  focus transfer, and keyboard ownership.
- A CEF off-screen host source target.
- A 32-bit D3D9 bridge DLL and minimal injector.
- Focused shared protocol tests.

The MVP supports up to 64 independently sized BTUI windows. Each has its own
CEF browser, mapped pixel surface, input queue, D3D9 texture, position, and
z-order. Launcher-managed browser creation is delivered through the shared
registry command queue, while startup window arguments remain available for
development diagnostics.

## Portable protocol build

This builds the protocol tests and mock host without CEF or the x86 bridge:

```powershell
cmake -S native/btui-ingame -B native/btui-ingame/build-host `
  -DBTUI_BUILD_BRIDGE=OFF
cmake --build native/btui-ingame/build-host --config Release
ctest --test-dir native/btui-ingame/build-host -C Release --output-on-failure
```

On Linux, use the same commands without the PowerShell continuation marker.

## Windows x86 bridge build

```powershell
cmake -S native/btui-ingame -B native/btui-ingame/build-win32 `
  -A Win32 -DBTUI_BUILD_BRIDGE=ON
cmake --build native/btui-ingame/build-win32 --config Release
```

Run `btui_mock_host.exe` from the output directory, start DAoC, then run
`btui_bridge_injector.exe`. The mock publishes three overlapping windows named
Map, Craft, and Items through `btui-mvp.registry`. Set
`BTUI_MVP_REGISTRY_PATH` before starting DAoC when the registry is elsewhere;
the injected bridge reads the game process's environment. The CMake targets
place the mock, probes, host, bridge, and injector under `bin/<configuration>`
so their defaults align when they are run from that directory.

The mock panel contains a dark input rectangle. Clicking it enables logical
keyboard capture and displays typed characters as bars. Clicking outside the
panel returns input to DAoC. Escape always releases capture.

## CEF host build

Use a CEF binary distribution matching the host target architecture. DAoC and
the injected bridge must be x86, but the out-of-process host may be x64 because
the mapped-file ABI is fixed-width and verified at compile time. The first
Windows smoke test used a Windows x86 CEF distribution; the intended native
Linux host uses a Linux x64 distribution with the same ABI.

The injector remains a Windows development/legacy diagnostic tool. Production
clients are distributed with `game1127.dll` pre-patched to load the x86 bridge
itself. The Linux native-host/session design is documented in
[`docs/linux-btui-cef-strategy.md`](../../docs/linux-btui-cef-strategy.md).

`build-cef-win32` is a generated CMake directory and is intentionally not
committed. On a fresh clone, run the configure command before invoking
`cmake --build`; otherwise CMake will report that the directory does not
exist. For the Windows launcher runtime, use the Windows **32-bit** CEF binary
distribution because the game bridge is x86.

```powershell
cmake -S native/btui-ingame -B native/btui-ingame/build-cef-win32 `
  -A Win32 `
  -DBTUI_BUILD_CEF_HOST=ON `
  -DBTUI_CEF_ROOT=D:/path/to/cef_binary_windows32
cmake --build native/btui-ingame/build-cef-win32 --config Release
```

The CMake target copies the distribution's `Release` and `Resources`
directories beside `btui_cef_host`. A production runtime pack and its pinned
hash are deliberately not committed by this MVP.

Start Vite and point the MVP host at one or more BTUI routes. A repeated
`--window` value is `key|url|width|height|x|y`:

```powershell
npm run dev
btui_cef_host.exe `
  --registry=btui-mvp.registry `
  '--window=map|http://localhost:1420/btui/map?mock=1|976|641|40|40' `
  '--window=craft|http://localhost:1420/btui/craft?mock=1|760|572|260|160' `
  '--window=items|http://localhost:1420/btui/itemdatabase?mock=1|950|620|500|80'
```

The host automatically appends `btuiHost=cef`. React uses that capability to
render BTUI routes which are also available in Electron launcher windows.

Configured windows may be preloaded for development, but production browsers
are created on demand. Server window commands
such as `/craft`, `/map`, and `/items` show the matching route, and issuing a
plain toggle command again hides it. Add `--show-at-start` when doing standalone
render/input diagnostics that need every configured surface visible immediately.
Commands carrying payload data force-show their target rather than toggling it.

Each preloaded browser receives the same SignalR command. The CEF host therefore
deduplicates identical native window requests arriving within 500 ms so a single
slash command still produces exactly one visibility transition.

For the integrated Windows development path, use `npm run local`. The launcher
starts this host and the injector automatically, while `btui_window_control`
applies launcher-owned show/toggle requests to the shared surfaces. Do not also
start a separate Vite or CEF host process in that mode.

When changing the native CEF host or bridge, use the self-contained development
command instead:

```powershell
npm run local:cef
```

On its first run it downloads the pinned Windows x86 CEF SDK into the ignored
`.cache/cef` directory. Every run incrementally rebuilds the host and bridge,
installs the matching bridge into the configured game directory, starts the
local launcher against those exact binaries, and disables client patching so
the development bridge is not replaced. The original installed bridge is saved
once as `btui_game_bridge.dll.pre-local-cef.bak`. Close DAoC before running the
command so Windows can replace the loaded bridge. `npm run cef:build` performs
the same setup/build without installing the bridge or starting the launcher.

To test a different bridge build with `npm run local:cef`, set
`BTUI_CEF_DEV_BRIDGE` before running the command. The selected DLL is copied to
the fixed `btui_game_bridge.dll` name that the patched game loads. The same
variable is also honored by `npm run electron:dev`; in that mode the copy is
performed when the game is launched, so the normal configured server remains
active:

```powershell
$env:BTUI_CEF_DEV_BRIDGE = 'D:\path\to\test\btui_game_bridge.dll'
npm run electron:dev
```

On Windows, `npm run electron:dev` builds the x86 bridge automatically and
sets `BTUI_CEF_DEV_BRIDGE` to the generated DLL when no override is supplied.

### Adding a CEF BTUI window

The CEF host is deliberately generic. Its surface definitions live in
`src/btui/runtime/cefWindowManifest.json`, rather than in C++. Add one entry
there for the new key, route, default dimensions, and the server window-name
aliases that should open it. `toggle: true` makes a payload-free repeat command
hide an already-open window; commands carrying data always show it.

For example, a new `/guildbank` server command can be wired to a new React
route without rebuilding `btui_cef_host.exe`:

```json
{
  "key": "guildbank",
  "path": "/btui/guildbank",
  "width": 900,
  "height": 650,
  "x": 240,
  "y": 110,
  "aliases": [{ "windowName": "GuildBank", "toggle": true }]
}
```

The launcher reads this manifest when it starts the host and React reads the
same file when it resolves an incoming server window command. Rebuild the
launcher/frontend to publish that change, but the installed CEF sidecar runtime
does not change.

### Separate CEF runtime distribution

CEF is not bundled into `BlackthornLauncher.exe`. When CEF mode is enabled, an
installed launcher fetches the small runtime manifest at:

```text
https://client.blackthorn-daoc.com/cef/manifest.json
```

It downloads the requested ZIP only when the active cached version differs,
validates the SHA-256 before extraction, and installs it atomically under:

```text
%LOCALAPPDATA%\Blackthorn\btui-cef\<version>
```

The archive must contain the _contents_ of the CMake `bin/Release` directory:
the BTUI executables/DLL plus CEF's `libcef.dll`, `resources.pak`, and `locales`
directory. Do not ship the full CEF SDK. A source checkout with a valid
`native/btui-ingame/build-cef-win32/bin/Release` directory uses that development
runtime and never downloads the sidecar.

After building the native runtime, create the uploadable archive and manifest:

```powershell
.\scripts\create-cef-runtime-package.ps1 `
  -Version 1.0.0 `
  -ArchiveUrl https://client.blackthorn-daoc.com/cef/btui-cef-windows-x86-1.0.0.zip `
  -SigningCertificatePath C:\secure\blackthorn-code-signing.pfx `
  -SigningCertificatePassword $env:BT_CODE_SIGNING_PASSWORD
```

Packaging refuses to emit a player runtime unless every Blackthorn-owned EXE
and DLL has a valid Authenticode signature. This includes the small
`btui_window_control.exe` helper, which antivirus heuristics otherwise see as
an unknown executable manipulating another process's shared runtime state. Use
`-AllowUnsignedForDevelopment` only for a package that will remain local.

Upload both generated files to the matching CDN paths. Publish the ZIP first,
then replace `manifest.json`; that ordering prevents a launcher from observing
a manifest for an archive that is not yet available. Set
`BTUI_CEF_RUNTIME_MANIFEST_URL` only for staging or local integration testing.

The bridge discovers new registry entries on a background thread. It uploads
only windows with a newer frame sequence, draws visible textures back-to-front,
and removes textures whose entries disappear. Clicks are resolved from the
highest z-order down using the latest pixel alpha, so a transparent corner can
fall through to a lower BTUI window or DAoC. Clicking raises the target and
transfers the single logical keyboard owner. Mouse-up remains routed to the
window that received mouse-down even after the pointer leaves its rectangle.
Hold Shift and drag with the left mouse button over a visible BTUI pixel to
reposition that CEF window. The bridge consumes the drag, so it does not click
the React UI or pass the drag through to DAoC.
Drag the bottom-right 36-pixel corner to resize a window uniformly from 50% to
150%; double-click that corner to reset it. Pointer coordinates are mapped back
to the source CEF frame, so React controls remain accurate at every scale. The
selected scale is restored from the user's local application-data directory.
BTMap uses the same native preview: its existing CEF frame follows the corner
smoothly while the pointer is held, and CEF receives the final view size once
the drag ends. Logical layout changes such as opening the map quest panel,
switching the Craft template tab, or changing effect/compass settings still
resize their CEF view through the page-driven layout path. Windows that disable
the resize control keep their bottom-right corner as normal page input.
The standard React close button hides only its own shared surface and `/craft`,
`/items`, and the other matching commands can show it again.
When the launcher begins a new injection it first hides every preloaded surface,
so visibility from an earlier DAoC session is never restored automatically.

The version-2 registry also carries generation-tracked authentication state.
The launcher invokes `btui_window_control <registry> @auth refresh` with the
token supplied through `BTUI_ACCESS_TOKEN`; the token is never placed on the
helper's command line. A running host pushes changes into every CEF browser and
the React routes refetch player state when a visible window receives an update.
Player-dependent requests are deferred while a preloaded surface is hidden.

### Critical D3D9 rule

The bridge must draw only when render target 0 is the real swap-chain
backbuffer and the viewport covers that complete backbuffer. DAoC uses
intermediate render targets during its frame. Drawing BTUI at every `EndScene`
contaminates those targets and produces black terrain, character silhouettes,
or other world-rendering corruption.

The current `IsPrimaryBackBuffer` guard is therefore mandatory. Keep the
bridge-owned vertex buffer, full state restoration, premultiplied blend mode,
and disabled extra texture stages when changing the compositor.

The probe can also click a known input coordinate, verify CEF reports logical
keyboard capture, send a character, blur the browser, and verify capture is
released:

```powershell
btui_surface_probe.exe btui-mvp.surface 200 74
```

For a multi-window session, inspect every registered surface and optionally
exercise a known input in one window before transferring focus to another:

```powershell
btui_registry_probe.exe btui-mvp.registry
btui_registry_probe.exe btui-mvp.registry command 200 74
```

## MVP limitations

- A maximum of 64 registered windows; dynamic browser creation is supported by
  the shared registry command queue.
- Keyboard capture filters Win32 messages plus DAoC's DirectInput keyboard
  state and buffered event queue while a CEF text field is focused.
- CPU full-frame copies; dirty-rectangle uploads are a production follow-up.
- CEF text fields do not yet provide IME, clipboard, cursor-shape, drag/drop,
  or accessibility completion. Native DAoC chat Ctrl+V is handled by the
  bridge on both Windows and Linux/Wine, can be disabled in Gameplay settings,
  and is capped at 2,048 characters.
- The Linux native-host/Wine mapping path still requires on-machine testing.
- CEF runs without its sandbox in this MVP. Production packaging must enable a
  supported sandbox configuration.
