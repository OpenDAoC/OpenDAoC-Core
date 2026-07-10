# Blackthorn Bug Agents

This package contains Node-based agents for the Blackthorn bug workflow:

- `npm run discord`: starts Markjacobs, a Discord bot that creates bug tickets when mentioned.
- `npm run triage`: runs the OpenAI-backed worker that reviews open bug reports and comments back on tickets.

## Discord Intake

Mention the bot in Discord to create a bug ticket from the current discussion:

```text
@Markjacobs create a bug ticket for this, high priority
```

The bot gathers recent messages from the current channel or thread, drafts a ticket title
and description, and posts it to the standard bug-report endpoint:

```text
POST /bugs/report
```

For in-game reports this endpoint still uses the `BT` player token. For Markjacobs it
accepts `BTAPI_KEY`, records the ticket as Discord-owned, and links the ticket to the
existing Discord thread when the command is used inside one.

### Discord Setup

Create a Discord bot with these gateway intents enabled:

- Server Members is not required.
- Message Content Intent is required.
- Guild Messages is required.

Invite the bot with permissions to read messages, send messages, and use threads in the
channels where staff will mention it.

Run locally:

```powershell
cd tools/bug-triage-agent
npm install
copy .env.example .env
# fill DISCORD_BOT_TOKEN and BLACKTHORN_BTAPI_KEY
npm run discord
```

Use `MARKJACOBS_DRY_RUN=true` to preview the ticket draft in Discord without creating a
ticket. The Discord intake path does not call OpenAI yet; it uses local parsing and the
standard Blackthorn bug endpoint.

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
# fill OPENAI_API_KEY and BLACKTHORN_BTAPI_KEY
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

The triage worker uses the OpenAI Responses API against ticket JSON and recent comments.
It does not inspect the local repository unless repo-search tooling is added separately.

## Environment

- `OPENAI_API_KEY`: OpenAI API key for automated triage.
- `OPENAI_MODEL`: OpenAI model ID. Defaults to `gpt-5.5`.
- `DISCORD_BOT_TOKEN`: Discord bot token for Markjacobs.
- `BLACKTHORN_API_BASE_URL`: Game API base URL. Defaults to `http://localhost:5000`.
- `BLACKTHORN_BTAPI_KEY`: API key matching server property `BTAPI_KEY`.
- `MARKJACOBS_CONTEXT_LIMIT`: Number of Discord messages to include in ticket context. Defaults to `25`.
- `MARKJACOBS_ALLOWED_CHANNEL_IDS`: Optional comma-separated Discord channel IDs where Markjacobs is allowed.
- `MARKJACOBS_DRY_RUN`: Set `true` to reply with the ticket draft instead of creating a ticket.
- `BUG_TRIAGE_LIMIT`: Number of untriaged tickets to process per run. Defaults to `3`.
- `BUG_TRIAGE_OWNER_ID`: Comment owner ID. Defaults to `agent-bug-triage`.
- `BUG_TRIAGE_OWNER_NAME`: Comment display name. Defaults to `Bug Triage Agent`.
- `BUG_TRIAGE_INCLUDE_TRIAGED`: Set `true` to re-triage tickets already commented on by this agent.
- `BUG_TRIAGE_DRY_RUN`: Set `true` to print comments instead of posting them.
