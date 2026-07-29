# Linux launcher

The desktop launcher uses Electron on Linux. Chromium is bundled with the app,
so rendering no longer depends on the distribution's WebKitGTK version.

## Build

Use Node.js 24 and install the locked dependency tree:

```bash
npm ci
npm run electron:dist:linux
```

The build produces AppImage, Debian, and RPM packages under
`artifacts/electron/<version>/`. CI runs the same command and uploads those
artifacts.

## Runtime

The Node service layer selects a Linux game runner in this order:

1. the configured custom command;
2. Wine;
3. Proton, when a usable installation is available.

Launcher configuration is stored in the XDG config directory. An existing
portable launcher configuration is retained and migrated rather than silently
discarded.

## Validation

Before publishing a Linux build, run:

```bash
npm run electron:check
npm run test:node
npm run electron:dist:linux
```

Then smoke-test login, client update, game launch, tray behavior, external-link
handling, and a launcher update on a supported distribution. The Windows-only
in-game CEF injection and process-memory features fail explicitly on Linux;
ordinary launcher windows and the Linux game runner do not depend on them.
