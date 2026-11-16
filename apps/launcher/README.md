# Blackthorn Launcher

The launcher uses React/Vite for its UI and Electron/Node for its desktop host.
The in-game BTUI renderer remains the separate CEF/D3D9 runtime documented in
`native/btui-ingame/README.md`.

## Development

```powershell
npm ci
npm run electron:dev
```

Use `npm run dev:local` when only the browser renderer is needed. Local mode
targets the development Blackthorn API configured by `scripts/run-env.mjs`.

## Verification

```powershell
npm run build
npm run electron:build
```

The Electron migration completion gate is:

```powershell
node scripts/audit-electron-migration.mjs
```

It intentionally fails while Tauri packages, Tauri-coupled renderer files,
Rust/Cargo files, legacy .NET files, or the old `src-tauri`/`src-dotnet` hosts
remain.

## Packaging

```powershell
npm run electron:dist:windows
npm run electron:dist:linux
```

Versioned output is written below `artifacts/electron/`. Windows uses NSIS;
Linux produces AppImage, deb, and rpm packages.

## Updates and deployment

Production packages use `electron-updater` with the generic feed at:

```text
https://patch.blackthorn-daoc.com/
```

`electron-builder` generates the platform package, blockmap, and `latest.yml`
or `latest-linux.yml`. Publish payloads before metadata so installed clients
cannot discover an incomplete release.

Production Windows builds should receive `WIN_CSC_LINK` and
`WIN_CSC_KEY_PASSWORD` through the release environment. Do not commit the
certificate or its password. Signed releases avoid the unknown-publisher path
and let the updater verify installer identity.

Create and dispatch a tagged release with:

```powershell
npm run deploy:launcher
```

Publish already-built Electron artifacts directly with:

```powershell
npm run publish:launcher -- --platform windows
npm run publish:launcher -- --platform linux
```

Both scripts require the same repository and production credentials as the
previous launcher release workflow.

_Ceremonial launcher boop: the monorepo release pipeline lives (boop #2, 2026-11-16)!_ 🚀
