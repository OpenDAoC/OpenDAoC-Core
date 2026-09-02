# Launcher test harness

The launcher uses a layered suite so most failures are caught without starting
the full Electron, GameServer, database, and game-client stack.

## Commands

| Command                          | Coverage                                                                 |
| -------------------------------- | ------------------------------------------------------------------------ |
| `npm run test:frontend`          | Vitest unit, component, API-wrapper, and MSW tests                       |
| `npm run test:frontend:coverage` | Frontend tests with an enforced baseline report                          |
| `npm run test:node`              | Electron, native-adapter, patcher, CEF, and Node service tests           |
| `npm run test:e2e:mocked`        | Every registered BTUI route in Chromium with deterministic HTTP fixtures |
| `npm run test:contracts`         | Launcher HTTP calls matched against blackthorn-core route declarations   |
| `npm run test:e2e:core`          | Real core TestHost REST/auth/SignalR integration                         |
| `npm run test:electron`          | Built Electron host and preload bridge smoke test                        |
| `npm run test:native`            | Portable native BTUI protocol CTest                                      |
| `npm run test:quick`             | Fast local launcher verification ladder                                  |
| `npm run test:all`               | Every layer above, including Storybook and the real core host            |

Playwright failure traces, screenshots, and videos are written beneath
`artifacts/playwright`. Frontend coverage is written beneath
`artifacts/coverage/frontend`.

## Core test host

`test:e2e:core` uses the monorepo root two directories above the launcher.
Override its location with `BLACKTHORN_CORE_PATH`. The runner starts
`Tests/LauncherTestHost/Blackthorn.Launcher.TestHost.csproj` on loopback. Its
`/__test` controls exist only in that test executable and are not mapped by the
production GameServer.

## Adding a BTUI route

The route sweep discovers paths from `src/main.tsx`; a new `/btui/*` route is
automatically included. Add scenario-specific fixtures when a screen needs more
than the shared authenticated-player and empty-data defaults. Tests reject
uncaught browser errors and retain diagnostics on failure.

## Contract gaps

The contract audit fails when a launcher call has no matching core route. A
small explicit baseline currently tracks legacy gaps for merchant state,
spellcraftable armour, public player lookup, and realm-honour calls. Removing a
gap from either side should also remove its baseline entry from
`scripts/audit-launcher-api-contracts.mjs`.

## Nightly schedule

The nightly workflow runs at 01:17 UTC and evaluates the previous calendar day
in `Europe/London`. The expensive jobs run only when `master` received a commit
in that window; manual dispatch always runs them. Linux web/core integration,
Windows Electron, and Windows native CTest execute separately and retain failure
artifacts for 14 days.
