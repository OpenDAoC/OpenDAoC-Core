# Tauri + React + Typescript

This template should help get you started developing with Tauri, React and Typescript in Vite.

## Launcher Deploy

Use `npm run deploy:launcher` to create the next launcher release tag, push it, and dispatch the pipelines deployment workflow at [daoc-blackthorn/pipelines](https://github.com/daoc-blackthorn/pipelines/blob/main/.github/workflows/stop-deploy-start.yaml).

The script:

- requires a clean git worktree
- fetches the latest remote tags from `origin`
- updates `src-tauri/tauri.conf.json` to the next version
- creates a `chore: release vX.Y.Z` commit
- pushes the commit and tag
- dispatches the deployment workflow with that tag

Authentication is provided with `GITHUB_TOKEN` or `GH_TOKEN`. You can preview the next tag without changing anything via `npm run deploy:launcher -- --dry-run`.

## Recommended IDE Setup

- [VS Code](https://code.visualstudio.com/) + [Tauri](https://marketplace.visualstudio.com/items?itemName=tauri-apps.tauri-vscode) + [rust-analyzer](https://marketplace.visualstudio.com/items?itemName=rust-lang.rust-analyzer)
