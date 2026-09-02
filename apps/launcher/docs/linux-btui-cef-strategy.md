# Linux BTUI CEF strategy

Status: proposed architecture and implementation contract. The portable shared
surface code and Linux CEF build target exist; end-to-end Wine validation and
launcher lifecycle integration are not complete.

## Decision

Run the launcher and CEF OSR host as native Linux x64 processes. Run only DAoC
and the pre-patched x86 `btui_game_bridge.dll` under Wine. Do not run Chromium
under Wine and do not inject the bridge: the distributed `game1127.dll` loads
the bridge during its own startup.

```text
native Electron launcher
  |-- native Linux x64 CEF host
  |     |-- registry + BGRA surface files (mmap, MAP_SHARED)
  |     `-- loopback BTUI asset/API connections
  `-- Wine runner
        `-- game1127.dll (x86, pre-patched)
              `-- btui_game_bridge.dll (x86 Win32/D3D9)
                    `-- CreateFileMapping/MapViewOfFile of the same files
```

This keeps Chromium on its supported platform, avoids a 32-bit CEF dependency,
works independently of X11/Wayland overlay behavior, and leaves DXVK/WineD3D
behind the bridge's existing D3D9 contract.

## Session paths and shared memory

Use file-backed shared memory, not POSIX named shared memory or Wine named
kernel objects. A regular file can be opened by native Linux and Win32 code in
Wine, with both mappings coherent through the Linux page cache. The existing
fixed-width ABI, double frame slots, release/acquire publication, and SPSC input
ring remain appropriate.

Do not put live sessions in a versioned runtime directory. Create a unique 0700
session directory below `$XDG_RUNTIME_DIR/blackthorn/btui/<nonce>` when
available, with an XDG cache/data fallback. The launcher owns stale cleanup.

Every session file needs two path representations:

- `nativePath`: absolute Linux path used by CEF/native control tools;
- `winePath`: DOS path used by the bridge, for example
  `B:\\btui\\<nonce>\\session.registry`.

Create and verify a dedicated Wine `dosdevices` mapping for the session root.
Do not assume `Z:` exists; sandboxed or hardened prefixes can remove it. Do not
put a Linux absolute path in the registry and expect `CreateFileW` to interpret
it. Registry/surface entries carry the Wine-visible alias while the host maps
the corresponding native path. Add an explicit host option or session
descriptor for this dual-path contract; never infer it by string replacement
inside C++.

Keep mappings on a local filesystem. Reject or warn on NFS, CIFS, FUSE portals,
and filesystems without reliable shared mmap/atomic coherence. Use 0600 files,
validate owner/mode, unpredictable names, and do not follow untrusted symlinks.

Keep the compile-time ABI sizes and lock-free 32-bit atomic assertions on Linux
x64 and Windows x86. CPU buffers are the right first implementation. DMA-BUF or
Vulkan/D3D shared textures tie the protocol to DXVK and driver handle-passing
and should wait until profiling proves full-frame upload is the bottleneck.

## Input and graphics translation

The Wine bridge remains the sole owner of game input interception and D3D9
composition. It writes pointer/key/focus events to the rings; native CEF polls
and forwards them to `CefBrowserHost`. CEF writes premultiplied BGRA frames; the
bridge uploads the newest complete slot and draws only on the real primary,
full-viewport backbuffer.

DXVK and WineD3D require no separate sharing design. Both expose D3D9 to the
bridge before translating to Vulkan or OpenGL. Test both because reset,
swap-chain, state restoration, texture-lock, and latency behavior differ. Do
not reach through DXVK to Vulkan in the first release.

## Lifecycle

The launcher is the session supervisor:

1. Resolve the exact Wine executable and prefix selected for the game.
2. Create the session directory and Wine drive mapping.
3. Start native CEF with native paths and Wine aliases.
4. Wait for a compatible registry and host heartbeat.
5. Put the Wine registry path and session ID in DAoC's environment.
6. Launch DAoC; the patched game loads the bridge.
7. Require a bridge heartbeat within a bounded interval, but let DAoC continue
   without BTUI on failure.
8. Restart CEF against the same session, republish auth, and repaint without
   restarting DAoC.
9. On game exit, stop CEF, revoke auth, close relay/server, then remove the
   session after mappings close.

Use the managed child PID plus session nonce for host discovery, not process
name scans. Use heartbeat state for bridge readiness, not injector success.
Multiple games require separate sessions. Pass the registry path before game
creation; the bridge's `LOCALAPPDATA` fallback is not a Linux contract.

Custom runner commands must preserve the exported session/Wine path variables.
Report degraded BTUI state if the resulting game cannot be associated with the
selected prefix.

## Authentication and IPC

Keep account/API credentials out of command lines, URLs, filenames, logs, and
persistent files. Generate two short-lived per-session capabilities: one for
host control/auth updates over inherited stdin or a 0600 Unix socket, and one
for the loopback realtime relay.

The mapped generation-tracked token can remain only as a transition mechanism;
the Wine process can read it and it must be cleared on logout/exit. Prefer auth
updates over authenticated local IPC and expose credentials to pages via the
CEF runtime bridge, not query parameters. Bind services to loopback, validate
Origin and session capability, restrict navigation, use a per-session CEF
profile, and enable the supported Linux CEF sandbox in production.

## Packaging and updates

Publish platform/architecture-specific signed manifests (`linux-x64`,
`windows-x86`) with version, protocol range, URL, size, and SHA-256. The Linux
pack contains the native host/control tools, `libcef.so`, resources, locales,
and subprocess support. The small x86 bridge belongs with the patched DAoC
client, not the native CEF pack.

Install immutable, content-addressed runtimes atomically below
`$XDG_DATA_HOME/blackthorn/btui-cef/<version>-<sha-prefix>`. Store the complete
manifest SHA in a runtime receipt, retain the previous known-good runtime, and
fall back to it when a manifest fetch or update fails. Collect only runtimes
unused by live sessions. AppImage/tarball updates must not download unchanged
CEF. Build on a pinned Linux toolchain and target the oldest supported glibc.

## Phased implementation and tests

### A. Contract and portable build

- Build the CEF target as Linux x64.
- Add a session descriptor with native/Wine paths and a random ID.
- Make the host publish Wine aliases while mapping native files.
- Add native mock/probe and x86 ABI layout tests.

Exit: native publisher and Wine probe exchange frames/input for 60 minutes.

### B. Pre-patched lifecycle

- Remove injector polling and injector from required Linux artifacts.
- Pass the registry Wine path into DAoC before startup.
- Add host/bridge heartbeats, ownership, recovery, and concurrent sessions.

Exit: launch, exit, host restart, launcher crash recovery, and stale cleanup are
deterministic.

### C. CEF and graphics matrix

- Run real React routes in native CEF OSR.
- Test click, wheel, text, focus, Escape, resize, alt-tab, and device reset.
- Test DXVK and WineD3D on X11 and Wayland.
- Measure upload time, hook p95, input latency, dropped events, and CPU.

Exit: the existing Phase 1 gate passes under plain Wine with both backends;
Proton/umu/Lutris/Bottles follow.

### D. Security and release

- Enable CEF sandbox/navigation restrictions.
- Replace mapped auth with authenticated local control IPC.
- Publish verified packs with rollback.
- Test packaged AppImage/tarball on Ubuntu/Mint, Fedora, Arch, and SteamOS-like
  environments.

Roll out opt-in with companion-mode fallback, then promote only validated
runner/backend combinations.

## Immediate repository gaps

- `electron/main.ts` wraps the entire Windows CEF toolset in Wine on Linux.
- `cef-coordinator.ts` requires Windows `.exe`/`.dll` artifacts on Linux.
- `CefLifecycle` treats injector completion as bridge readiness.
- bridge fallback searches Windows `LOCALAPPDATA`, not XDG/a selected prefix.
- registry entries have one path spelling, so native creation and Wine opening
  need the explicit dual-path session contract.

Change these together after the path contract lands; a partial switch can start
a native host that publishes files the bridge cannot reliably open.
