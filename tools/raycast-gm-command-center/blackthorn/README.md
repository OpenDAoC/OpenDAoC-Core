# Blackthorn GM Command Center

A Windows-first Raycast extension for Blackthorn operators.

## Commands

- **GM Command Center** — searchable, categorized GM command templates sourced from the server's English command reference. Commands are safety-labelled, can be favorited, and can be copied or pasted. Destructive templates deliberately omit the direct-paste action.
- **Tags** — the 20 latest published Git tags for `bt-launcher` and `blackthorn-core`, including publication date, commit message, SHA, repository links, and tag comparisons.

## Requirements

- Raycast for Windows
- [GitHub CLI](https://cli.github.com/) authenticated with access to the private `daoc-blackthorn` repositories (`gh auth login`)

The Tags command calls the GitHub GraphQL API through `gh` in one batch. No GitHub token is stored in the extension.

## Development

```powershell
npm install
npm run dev
```

Run `npm run lint` and `npm run build` before shipping changes.
