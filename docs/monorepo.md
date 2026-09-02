# Blackthorn monorepo

Blackthorn keeps the OpenDAoC-derived server at the repository root so its
paths and Git ancestry remain compatible with `OpenDAoC/OpenDAoC-Core`.
Independently runnable Blackthorn applications live under `apps/`.

## Layout

```text
CoreBase/             OpenDAoC-derived server
CoreDatabase/
CoreServer/
GameServer/
Pathing/
Tests/
apps/
  launcher/           Blackthorn desktop launcher and BTUI
```

Do not move the server into an `apps/server/` or `server/` directory. Keeping
the upstream paths stable is what allows ordinary OpenDAoC merges to continue.
Developer and content utilities remain under `tools/`; they are not apps.

## Launcher development

Run launcher commands from its module directory:

```powershell
Set-Location apps/launcher
npm ci
npm run build
npm run test:quick
```

The launcher contract audit and real-core browser harness use the monorepo root
by default. `BLACKTHORN_CORE_PATH` remains available for exceptional cases.

Full-stack features should change server routes or messages, launcher callers,
and integration coverage in one branch and one pull request.

The repository owns one root `.husky/` hook set. Installing launcher
dependencies configures those hooks; launcher-specific staged-file checks run
through the launcher module without taking ownership of a second hooks path.

## Releases

The server and launcher remain independently versioned and deployable.
Launcher releases use `launcher-v*` tags and the launcher-specific workflows
in `.github/workflows/`. A server-only change does not require a launcher
release, and a launcher-only change does not require a server deployment.

## OpenDAoC upstream merges

Keep an `upstream` remote pointing at the canonical repository:

```powershell
git remote add upstream https://github.com/OpenDAoC/OpenDAoC-Core.git
git fetch upstream master
git switch -c merge/opendaoc-YYYY-MM-DD master
git merge --no-ff upstream/master
```

OpenDAoC has no `apps/launcher/` path, so normal upstream merges leave the
launcher untouched. Resolve conflicts only in server or shared root files,
then run the server suite plus launcher contract and real-core integration
tests before merging the synchronization branch.

## Licensing

The root GPL files describe the OpenDAoC-derived server. The launcher's
licensing must be documented explicitly before the old launcher repository is
archived; moving source into this repository does not itself settle that
question.
