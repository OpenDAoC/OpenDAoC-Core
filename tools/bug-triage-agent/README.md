# Blackthorn Bug Triage Agent

This worker uses the Cursor SDK to inspect open Blackthorn bug reports, reason over the
local `blackthorn-core` checkout, and post a triage comment back to the ticket.

## Server Endpoint

The game API exposes a protected queue endpoint:

```text
GET /bugs/agent/pending?limit=3
```

It requires the `BTAPI_KEY` header and returns bug tickets plus recent comments and
metadata. By default it skips tickets that already have a comment from
`agent-bug-triage`.

## Running Locally

```powershell
cd tools/bug-triage-agent
npm install
copy .env.example .env
# fill CURSOR_API_KEY and BLACKTHORN_BTAPI_KEY
npm run triage:dry-run
npm run triage
```

The worker posts comments through the existing:

```text
POST /bugs/{ticketId}/comment
```

endpoint using `BTAPI_KEY`, so comments are stored in `ticketcomment`, indexed in
Typesense, mirrored to Discord threads, and surfaced to players through the existing
notification path.

## Environment

- `CURSOR_API_KEY`: Cursor SDK key.
- `CURSOR_MODEL`: Cursor model ID. Defaults to `composer-2`.
- `BLACKTHORN_API_BASE_URL`: Game API base URL. Defaults to `http://localhost:5000`.
- `BLACKTHORN_BTAPI_KEY`: API key matching server property `BTAPI_KEY`.
- `BUG_TRIAGE_LIMIT`: Number of untriaged tickets to process per run. Defaults to `3`.
- `BUG_TRIAGE_OWNER_ID`: Comment owner ID. Defaults to `agent-bug-triage`.
- `BUG_TRIAGE_OWNER_NAME`: Comment display name. Defaults to `Bug Triage Agent`.
- `BUG_TRIAGE_INCLUDE_TRIAGED`: Set `true` to re-triage tickets already commented on by this agent.
- `BUG_TRIAGE_DRY_RUN`: Set `true` to print comments instead of posting them.
- `BUG_TRIAGE_REPO_ROOT`: Local repo root for Cursor's code agent. Defaults to `../..`.
