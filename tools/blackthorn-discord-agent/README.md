# Blackthorn Discord Agent

An [eve](https://eve.dev/) agent that runs on your own host and answers trusted Discord users' questions about the local Blackthorn codebase and remote read-only world data using OpenAI models.

It is deliberately read-only:

- Discord requests are accepted only from explicitly allowed guild and channel IDs.
- Both `/ask` and direct `@Markjacobs` mentions are supported in allowed channels.
- Code is read from a registry of local checkouts, with bounded literal, symbol, full-text, and optional embedding retrieval.
- Code citations identify the repository and link to its exact checked-out commit and line range.
- MariaDB access supports guarded SELECT queries across application tables plus schema discovery. The database user must itself have only `SELECT` privileges.
- SQL is restricted to one read-only statement, explicit columns, a five-second execution limit, and at most 100 returned rows. Credential, token, contact, IP, Discord-ID, and private-notes fields are blocked.
- Character query results include DB editor links such as `https://legion.blackthorn-daoc.com/players/Empty`.
- Eve's default shell and file-writing tools are disabled for this agent.

## Local setup

Requirements: Node.js 24+, `rg` (ripgrep), an OpenAI API key with API billing enabled, a Discord application, a local Blackthorn checkout, and a remote MariaDB user granted only `SELECT` plus metadata visibility.

The project pins eve 0.29.5 because the latest release, eve 0.30.6, still fails `eve build` with duplicate `connection_search` declarations (`__eve_dynamic_exec_0/1`). Re-test `npm run check` before upgrading.

```bash
cp .env.example .env.local
npm install
npm run index
npm run dev
```

## Tools-server hosting

Production follows the same deployment pattern as the live DB Editor: GitHub
Actions builds a private GHCR image,
`/opt/blackthorn-discord-agent/compose.yaml` runs it behind the tools server's
shared Traefik network, and the existing opt-in Dockhand service updates images
labelled `dockhand.enable=true`. The agent has one persistent addition,
`./data:/data`, for Eve state, repository clones, and the code index.

1. Merge the agent and `.github/workflows/deploy-discord-agent.yml` to
   `master`. The workflow publishes
   `ghcr.io/daoc-blackthorn/blackthorn-discord-agent:latest`.
2. On `blackthorn-prod-tools`, create `/opt/blackthorn-discord-agent`, copy
   `deploy/compose.yaml` there, and copy `deploy/.env.example` to `.env`.
3. Fill the production secrets only in the server-side `.env`. Use a
   fine-grained read-only `GITHUB_TOKEN` for the configured repositories and
   keep the MariaDB account server-side `SELECT`-only.
4. Ensure the server's existing GHCR login can pull the package, then run
   `docker compose pull && docker compose up -d` from that directory.
5. Point `markjacobs.blackthorn-daoc.com` at the tools server and set Discord's
   Interactions Endpoint URL to
   `https://markjacobs.blackthorn-daoc.com/eve/v1/discord`.
6. Register commands once with the production environment loaded using
   `docker compose exec blackthorn-discord-agent npm run discord:register`.

The image uses Node.js 24, Git, ripgrep, and Tini. On startup it shallow-clones
the configured Blackthorn repositories, builds the code index, and refreshes
checkouts every five minutes. Citations remain pinned to the exact fetched
commit. The container health check is `/eve/v1/health` and its 15-minute start
period allows the initial repository clone and index to complete.

Run exactly one agent container: multiple replicas would open duplicate Discord
Gateway sessions and split the local SQLite conversation state. Mentions use
Discord's outbound Gateway WebSocket, so no Cloudflare tunnel is required.
`BLACKTHORN_DB_SSL_CA` can remain unset because this deployment's read-only
MariaDB connection does not use TLS.

The model defaults to `gpt-5.6-luna`, OpenAI's cost-sensitive GPT-5.6 option. Set `OPENAI_MODEL` to another supported OpenAI model if needed. Model prompts and retrieved snippets are sent to OpenAI; Eve, workflow state, repository access, Discord handling, and database access remain on your host.

Fill in `.env.local`, then create these Discord application commands:

- `/ask` with a required string option named `message`.
- `/agent-status` with no options.
- `/agent-logs` with an optional integer option named `limit`; access is still enforced from `DISCORD_ADMIN_ROLE_IDS` inside the tool.
- `/agent-context` to show context metadata, and `/agent-forget` to erase the caller's saved channel context.

The GameServer notification bot owns `/status`, `/server`, `/pve`, and `/rvr`.
The AI application deliberately does not register those names. Running
`npm run discord:register` also removes stale copies of those four commands from
the AI application's guild command set.

Set the application's Interactions Endpoint URL to:

```text
https://YOUR_AGENT_HOST/eve/v1/discord
```

Register or update the AI guild commands without removing unrelated commands:

```powershell
npm run discord:register
```

Discord requires a public HTTPS Interactions Endpoint. Put a tunnel or your own reverse proxy in front of the local port and forward `/eve/` and `/.well-known/workflow/`. The service, workflow state, repository access, and database client remain on your host; inference goes directly to OpenAI.

## Discord scoping

`DISCORD_ALLOWED_GUILD_IDS` and `DISCORD_ALLOWED_CHANNEL_IDS` are comma-separated allowlists. Both must contain the incoming interaction IDs or the agent silently ignores the command. Use Discord Developer Mode to copy IDs.

The bot needs only the permissions required to receive application commands and post replies. Do not grant Administrator.

For `@Markjacobs` mentions, enable **Message Content Intent** under **Discord Developer Portal → Bot → Privileged Gateway Intents**. Set `DISCORD_GATEWAY_WEBHOOK_URL=http://127.0.0.1:2000/eve/v1/discord_mentions` (change the port if your Eve server uses another one), then restart the agent. The persistent local Eve process opens Discord's Gateway WebSocket and forwards mention events into this local webhook. Mention answers are posted directly in the originating channel rather than creating Discord threads; `/ask` continues to use the configured public HTTP Interactions Endpoint.

## Repository registry and durable context

Copy `repositories.local.example.json` to `repositories.local.json`, adjust the paths and GitHub URLs, and set `BLACKTHORN_REPOSITORIES_FILE=./repositories.local.json`. The example covers core, launcher, website, Legion/DB editor, Herald, client runtimes, and pipelines.

Replying to Markjacobs continues the same conversation. `/ask` and mentions from the same user and channel share recent context for 60 minutes. `/agent-context` makes this visible and `/agent-forget` erases it. Conversation state, request/tool telemetry, hashed database-query audits, and the code index live in `.eve/blackthorn-agent.sqlite`.

The running agent checks repository commits every minute and refreshes a stale index in the background. The second command below adds OpenAI embeddings and incurs API usage; indexing skips repositories whose commit is already current.

```powershell
npm run index
npm run index:embeddings
```

Guild and channel IDs are the access boundary: every user in an allowed channel can invoke the agent and its guarded read-only SQL tool. Role IDs tune answer depth only; `DISCORD_ADMIN_ROLE_IDS` still controls redacted operational failure access. Per-user limits use `DISCORD_RATE_LIMIT_PER_MINUTE` and `DISCORD_MAX_CONCURRENT_PER_USER`.

## Operational capabilities

Deterministic routing selects dedicated tools for live population, player/alternate-character lookups, daily quest rankings, public service health, deployment/version state, live runtime metrics, recent Git changes, mechanics, and explicit bug-ticket creation. Simple population requests bypass the model entirely. Identical live requests are collapsed and cached for five seconds. Ticket creation calls the protected Blackthorn API and always requires an Eve approval.

Population, explicit player/account-character lookups, today's quest leaderboard, and public-health checks use direct deterministic fast paths for both mentions and `/ask`. Long-running mention placeholders include a user-bound Cancel button; the final edited answer removes it.

Set `BLACKTHORN_AGENT_METRICS_TOKEN` to enable authenticated JSON and Prometheus views on the metrics channel's `/dashboard` and `/metrics` routes. Supply the token as `Authorization: Bearer …`. The dashboard includes 24-hour failures and P50/P95/P99 latency; Prometheus output includes request and per-tool counters.

Set `DISCORD_AGENT_ALERT_CHANNEL_ID` to opt into hourly-deduplicated alerts when the 24-hour failure rate exceeds 10% or P95 latency exceeds 60 seconds. Daily digests remain separately opt-in.

Production build identity is read from `/api/agent/version` (website, Legion and Herald) and `/api/agent/version` on the game API after those service changes are deployed. Configure every live URL in `BLACKTHORN_VERSION_ENDPOINTS_JSON`; repository heads remain supplemental and are never treated as proof of deployment.

Player reports prefer the protected, server-side `/api/agent/reports/player/{name}` endpoint and fall back to the direct read-only database until that endpoint is deployed. Set `BLACKTHORN_REPORT_API_REQUIRED=true` afterward to enforce the reporting-service boundary.

`get_agent_status` returns safe aggregate uptime, model, repository/index age, conversation counts, and 24-hour request/tool health. `get_agent_logs` returns only redacted failure metadata and checks the authenticated Discord administrator role.

## Verification

```powershell
npm run check
```

The suite covers deterministic routing, durable reply chains, Discord citations and chunk boundaries, public API behavior, and SQL guards before producing a production build.

## Always-on local service

Build and run the self-hosted Nitro server:

```bash
npm run build
npm start
```

Run it under your normal local service manager and persist the entire `.eve` directory. Configure the values from `.env.example`, verify `GET /eve/v1/health`, then test `/ask`, a mention, and a direct reply in one allowed channel plus a request in one disallowed channel.

For the remote database, enforce `SELECT`-only grants server-side and preferably use a read replica. The code also starts a read-only session, imposes a five-second execution limit, caps results, and exposes only fixed parameterized world-data queries. These are defense in depth, not substitutes for database grants.
