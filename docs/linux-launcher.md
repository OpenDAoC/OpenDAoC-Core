# Linux launcher

The desktop launcher uses Electron on Linux. Chromium is bundled with the app,
so rendering no longer depends on the distribution's WebKitGTK version.

## Build

Use Node.js 24 and install the locked dependency tree:

```bash
npm ci
npm run electron:dist:linux
```

The release build must produce AppImage and standalone `.tar.gz` packages under
`artifacts/electron/<version>/`. Debian and RPM packages are optional
conveniences; they must never be the only Linux downloads. CI runs the same
packaging flow and uploads all supported artifacts.

Linux artifacts must be built in Linux. Windows developers can reproduce the
build through Docker Desktop or WSL2, but the packaging command must run inside
a pinned Linux environment. The release workflow should pin Node.js, Electron,
Electron Builder, and its container/toolchain rather than depending on mutable
runner defaults. Native Node dependencies must either provide Linux-compatible
prebuilt binaries or compile inside that Linux environment.

Publishing only a `.deb` does not qualify as Linux support. The AppImage and
`.tar.gz` artifacts are release requirements and must not require `apt`,
`dpkg`, `dnf`, `rpm`, `snapd`, systemd, root access, or installation into a
system directory.

## Runtime

The Electron launcher always runs natively on Linux. Wine is used only for
DAoC and its Windows integration helpers. The Wine executable is selected in
this order:

1. the Wine executable configured in launcher settings;
2. `BT_LAUNCHER_WINE_BINARY`, when set;
3. `wine` from `PATH`.

Native file and directory choosers prefer the XDG desktop portal, including
portal version 1 implementations, so the launcher does not depend on GTK's X11
shared-memory rendering path. On older portals the chooser may open at its
default location instead of the currently configured game path.

The configured executable and `WINEPREFIX` are used for DAoC and its Win32
helpers. The target BTUI architecture runs CEF OSR natively on Linux; the
pre-patched game loads the x86 bridge itself, so no injector is part of the
Linux lifecycle. See
[`linux-btui-cef-strategy.md`](linux-btui-cef-strategy.md) for the native/Wine
session path contract.
umu, Lutris, Bottles, and Proton are optional user-managed wrappers; the
launcher does not require or automatically prefer them.

Launcher configuration is stored in the XDG config directory. An existing
portable launcher configuration is retained and migrated rather than silently
discarded.

Configuration, persistent data, caches, logs, and downloaded runtimes must
follow the XDG Base Directory convention, including standard per-user fallbacks
when an `XDG_*` variable is unset. Downloaded runtimes must live outside DAoC
directories so multiple installations and reinstalls share the same cache.
The BTUI runtime location is `$XDG_DATA_HOME/blackthorn/btui-cef`, falling back
to `~/.local/share/blackthorn/btui-cef` when `XDG_DATA_HOME` is unset. Linux
paths must never depend on Windows `APPDATA` or `LOCALAPPDATA` variables.

Do not hard-code Debian library paths, package-manager commands, a desktop
environment, a systemd service, Steam, or a particular Wine prefix. Detect
Wine, retain an explicit custom-runner option, and keep normal
launcher/companion-window behavior usable on both X11
and Wayland. Any X11-only overlay behavior must remain optional and clearly
labelled.

Companion mode tracks the foreground DAoC/Camelot process on X11 through the
standard `_NET_ACTIVE_WINDOW` and `_NET_WM_PID` properties when `xprop` is
available. It hides companion panels non-destructively while another X11
application is active and restores the same visible set when the game returns.
The **Keep visible outside the game** setting disables that hide/restore policy;
when it is enabled, companion panels remain visible while another application
is active. On Windows, normal companion-panel mouse interaction uses the native
no-activate style, so clicking a panel leaves DAoC focused; text fields are the
intentional exception because they must temporarily receive keyboard focus.
Native Wayland does not provide a compositor-independent global foreground
process API to Electron, so this exact focus-following behavior is a documented
best-effort fallback there; the launcher never forces focus and retains its
non-activating show behavior.

## Validation

Before publishing a Linux build, run:

```bash
npm run electron:check
npm run test:node
npm run electron:dist:linux
```

Then test the packaged AppImage and `.tar.gz`, not only the development build,
on current Ubuntu/Mint, Fedora-family, and Arch-family systems. The minimum
matrix includes an X11 session, a Wayland session, first launch without existing
Blackthorn data, cache reuse across multiple DAoC directories, and a real game
automatic launch and manual attach through plain Wine on at least one machine.

Smoke-test login, client update, game launch, tray behavior, external-link
handling, and a launcher update. Linux selects and downloads the native x64 CEF
runtime; Windows selects the native x86 CEF runtime. Only DAoC, the preloaded
x86 bridge, and the PE32 bootstrap helper run through Wine. Validate composition
with both DXVK and WineD3D.
