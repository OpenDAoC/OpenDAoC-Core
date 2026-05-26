# Linux Launcher Compatibility

This branch makes Linux support an explicit launcher mode instead of trying to reuse the Windows overlay path everywhere.

## Runtime Model

- Windows keeps the current WebView2 overlay behavior, no-activate focus handoff, runtime hotkeys, chat sending, and inputbot path.
- Linux defaults to manual game launch and BTUI companion windows: opaque, decorated, resizable, and shown as normal desktop windows.
- Linux has an experimental X11 overlay mode for transparent, borderless, always-on-top BTUI windows. It is only offered when an X11 display is detected.
- Wayland stays on companion mode. Wayland does not provide a reliable global focus and click-through overlay model for this launcher without a compositor-specific protocol or portal-based redesign.

## Game Launching

Linux manual mode is the default. In manual mode the launcher resolves login details, waits for `game1127.dll`, and attaches BTUI after the user starts the game through their own Wine, umu, Steam, or Proton setup.

Automatic Linux launch remains experimental. It uses the native `nix_help` path and resolves a runner in this order:

1. the launcher setting `Custom command`
2. `BT_LAUNCHER_GAME_RUNNER`
3. `umu-run`
4. `wine`

When `Custom command` is set, the launcher executes it through `sh -lc`, so shell syntax such as environment assignments and `$HOME` expansion works the same way it does in a terminal.

If no runner is found in automatic mode, the launcher returns a clear UI error instead of a generic administrator prompt.

## Webview Notes

Tauri on Linux uses WebKitGTK, not WebView2. The launcher now avoids Windows-only overlay assumptions on Linux:

- no `WS_EX_NOACTIVATE`
- no Windows click-through title-region behavior
- no WebView2 focus workaround calls
- platform-specific Tauri config makes the static windows normal Linux windows

The safe release target is companion mode on both X11 and Wayland. X11 overlay mode should be treated as experimental until it is tested on real Linux machines with the game running through Wine or umu.

## Release Plan

1. CI gate: require `npm run build`, `cargo check`, and `npx tauri build --no-bundle --ci` on Ubuntu.
2. Smoke test on Ubuntu 24.04 X11:
   - launcher opens
   - patch/version checks work
   - login enters manual launch wait mode by default
   - BTUI companion windows open, close, resize, and survive focus changes
3. Smoke test on Ubuntu 24.04 Wayland:
   - companion mode remains the only supported mode
   - the settings panel reports Wayland and runner availability correctly
4. Experimental pass on X11 overlay mode:
   - transparent windows render
   - always-on-top behavior is usable
   - focus handoff does not trap keyboard input away from the game
5. Game-memory pass:
   - manual process detection finds `game1127.dll`
   - encryption and char-select patches apply under the selected runner
   - failures surface as actionable launcher errors
6. Package a Linux prerelease build and label it beta until X11 overlay and Wine/umu patching have been validated by at least two machines.

## Testing Playbook

Use three levels of testing. Each level answers a different question.

### Level 1: Ubuntu Build Gate

Run this in GitHub Actions and on one clean Ubuntu 24.04 VM:

```bash
sudo apt-get update
sudo apt-get install -y \
  build-essential \
  curl \
  file \
  libayatana-appindicator3-dev \
  libayatana-appindicator3-1 \
  librsvg2-dev \
  libssl-dev \
  libwebkit2gtk-4.1-dev \
  libxdo-dev \
  wget

npm ci
npm run build
(cd src-tauri && cargo check)
npx tauri build --no-bundle --ci
```

This proves the WebKitGTK/Tauri Linux target compiles. It does not prove launch, patching, or overlay behavior.

### Level 2: Linux Desktop Smoke

Run on a real graphical Linux session or a VM with desktop acceleration:

```bash
npm ci
npm run local
```

Check:

- launcher opens without transparent-window artifacts
- settings reports display server and runner status
- BTUI mode defaults to Companion
- Companion windows open as normal decorated Linux windows
- windows can be resized, closed, reopened, and moved
- right-click/context menus still work in WebKitGTK
- Wayland does not offer X11 Overlay unless `DISPLAY` is available

Run this once under a Wayland session and once under an X11 session. For Ubuntu, the login screen gear menu can switch between "Ubuntu" and "Ubuntu on Xorg".

### Level 3: DAoC Runner Smoke

Install one supported runner:

```bash
wine --version
umu-run --version
```

If using a custom runner wrapper:

```bash
export BT_LAUNCHER_GAME_RUNNER=/absolute/path/to/runner
npm run local
```

Check:

- manual mode waits for a user-started `game1127.dll`
- automatic mode missing runner produces a clear launcher error
- selected runner starts `game1127.dll`
- launcher detects the game process
- launcher minimizes while game runs and restores when the runner exits
- encryption patch logs success or an actionable failure
- character select/class button patches use the offsets from launcher config

### Level 4: Experimental X11 Overlay

Only run this on X11:

```bash
echo "$XDG_SESSION_TYPE"
echo "$DISPLAY"
```

Then select X11 Overlay in settings and check:

- BTUI windows are transparent and borderless
- windows remain above the game
- clicking BTUI does not permanently steal keyboard focus from DAoC
- closing/hiding overlays restores focus to the game
- no blank WebKitGTK window appears after repeated open/close cycles

Failing this level should not block a Linux beta release. Companion mode is the supported Linux path.

## Practical Test Matrix

Minimum beta signoff:

| Environment                         | Required     | Purpose                            |
| ----------------------------------- | ------------ | ---------------------------------- |
| GitHub Actions Ubuntu 24.04         | Yes          | Build gate                         |
| Ubuntu 24.04 Wayland VM             | Yes          | Default Linux desktop behavior     |
| Ubuntu 24.04 X11 VM                 | Yes          | X11 detection and optional overlay |
| Real Linux machine with Wine or umu | Yes          | Game launch and patch path         |
| Steam Deck desktop mode             | Nice to have | Proton-adjacent user environment   |
