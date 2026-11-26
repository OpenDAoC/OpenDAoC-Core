# Shared group planner: Discord, website and /btgrp

The planner uses the existing `lfg_posting`, `lfg_posting_role` and `lfg_join_request` records. There is no separate Discord roster. Existing LFG posts appear alongside new plans; apply, accept and withdraw routes use the same authorization and capacity checks as the planner. Scheduled player availability and unaccepted invitations use two new tables, `lfg_availability` and `lfg_planner_invitation`, registered by the normal core database startup. Deploy core first so these tables exist before the website uses them.

## Player flow

- In game, open `/grp` or `/btgrp` and select **Planner**.
- On the website, open `/groups` and sign in with a game account. A Discord-only website session needs a game-account login to select characters.
- Group rows show only level range, PvE/RvR and remaining spaces. Select a row for the description, time, leader, roles and applications. Filter by realm, level, activity and local playtime. New groups choose PvE or RvR; legacy mixed/unspecified activities display PvE / RvR.
- Create a plan up to 21 days ahead with a leader, activity, local start time, level band and up to seven available places. The leader takes the eighth place. Each account can lead up to five active plans.
- New planner groups start with one **Places to fill** count and welcome any class. The launcher and in-game planner can later edit the schedule, details, visibility, level range and role quotas. Applicants and available players show character name, class and level so leaders can review the actual characters. Existing LFG listings with explicit role requirements retain their role selection for compatibility; internally, new plans use a single `Any` role in the shared LFG tables.
- Apply with an owned character in the correct realm and level range. One active application or reservation is allowed per account per plan.
- Leaders can edit their plan, accept or decline applications and remove reservations. Applicants can withdraw while pending or after acceptance. Pending applications are only visible to their owner and the leader; accepted names form the shared roster.
- A reservation is not live group membership. **Invite in game** sends the normal consent-based invite when the planned leader and applicant are both online, subject to game grouping rules. Live/starting-soon open joins and acceptances also attempt an invite, preserving the older LFG flow.
- Share the website link with **Copy invite link**. The `?plan=` URL opens that plan after login. Times are stored in UTC and shown in the viewer's time zone.
- Cancelling closes the plan across the shared APIs. Scheduled postings expire after their start time, rather than before a distant scheduled event.

## Player availability and invitations

**Find players** lets a player post when they will be LFG, using a specific character or any owned character in a realm. Choose PvE, RvR or either, a start within 21 days, and an optional end. Without an end, availability lasts six hours; explicit windows can be up to 24 hours. Each account can hold five active listings. The form explains which character names/levels become visible. Account names are never exposed. These listings survive logout and do not alter online-only LFG flags.

Leaders can filter players and offer an open place in a group whose start falls within the availability window. Realm, activity, character level and ownership are checked on the server. The invitation appears under **My plans**, and sends the existing in-game/offline/Discord notification. Sending an invitation does **not** reserve a slot. The recipient chooses an eligible character and accepts or declines; the leader can withdraw an unanswered invitation.

Acceptance rechecks eligibility, current leader ownership, activity, time, duplicate applications and capacity under the shared planner lock. It creates an accepted request in the existing LFG roster and closes that availability listing and its outstanding offers. Competing invitations cannot overbook the final place. Expired/cancelled listings or groups cannot be accepted. A full role leaves the invitation unaccepted. `?view=players` and `?view=mine` link directly to the relevant website tabs.

## Discord setup

The existing gateway must be enabled by `DiscordNotificationsEnabled` in the server configuration. Set these server properties:

```text
discord_group_planner_enabled = true
discord_guild_id = <Blackthorn Discord server ID>
discord_bot_token = <existing bot token>
blackthorn_homepage_link = https://blackthorn-daoc.com
```

The planner is disabled by default. The bot needs the `applications.commands` scope and permission to use application commands in the guild. No new channel or voice-channel permissions are needed. On gateway readiness, `/grp` and `/btgrp` are upserted; unrelated bot commands are not overwritten.

`/grp` and `/btgrp` both open the same private planner. Users choose a linked game account, browse simple level/activity/space listings, select a role and eligible character, apply, withdraw, and review applications without entering the game. Leaders can accept/decline or send an in-game invitation. Recipients can review availability invitations and accept with a character or decline directly in Discord. **Plan on website**, **Find players / post availability** and **My plans** open the corresponding website views. Discord displays native localized timestamps and relative countdowns.

Each interaction authenticates the invoking Discord user. When using game characters, it also checks the current `account_settings.DiscordID` link. Discord-only applications use their stored Discord user ID without an account link. The same ownership, level, realm and capacity checks then run in core. Unlinking the account revokes access. Private interaction sessions expire after 15 minutes; use `/btgrp` again after a restart or expiry. Older controls cannot silently act on a more recently selected group. Lists page through 25 plans; large legacy rosters/applicant lists can be managed on the website.

Applications, decisions, withdrawals and cancellations notify affected characters in game or through the existing offline-message queue. Linked users also receive the existing Discord direct-message notification when the gateway is available. Delivery failures do not undo a saved reservation.

Optional in-game code linking uses only the existing channel configured by
`discord_link_channel_id`. Leave it empty to disable that channel-based flow.
The server never creates a `discord-link` channel or posts setup instructions on
startup, and never replaces the configured channel ID. If you use this optional
flow, configure an existing channel and its permissions in Discord yourself.

## Website deployment

Deploy the core changes and companion `blackthorn-website` change together (core first). The website uses its existing `BLACKTHORN_API_URL` and HttpOnly account cookie. Its fixed `/api/groups/planner` proxy forwards the account token as `BT` to `/lfg/planner`; core validates current-token status and derives account identity. No bot token or internal API key is sent to the browser, and browser-supplied account names are never authentication.

POST bodies use `action`: `list`, `create`, `update`, `apply`, `accept`, `reject`, `withdraw`, `invite`, `cancel`, `set-availability`, `cancel-availability`, `offer`, `accept-offer`, or `decline-offer`. `update` is leader-only and edits the plan fields while preserving accepted reservations that still fit the new role and level limits. `set-availability` accepts `characterId` (or empty plus `realm`), `activityType` (0 either, 1 RvR, 2 PvE), `startTime` and optional `endTime`. `offer` takes `availabilityId`, `postingId` and `roleId`; `accept-offer` takes `invitationId` and `characterId`; `decline-offer` takes `invitationId`. `list` includes realm-visible `availability` and private `invitations` alongside `postings` and `characters`.

The transport-independent views live in `apps/launcher/src/btui/group/GroupPlanner.tsx` and `GroupAvailability.tsx` and are mirrored in the companion website's `components/groups/` directory; keep those copies aligned. Both poll every 30 seconds and refresh after mutations.

## Verification and screenshots

- Core: `dotnet test Tests/Tests.csproj --filter "FullyQualifiedName~GroupPlannerEndpointTests|FullyQualifiedName~LfgCreateEndpointTests"`. The repository's build expects an ignored `CoreServer/config/serverconfig.xml`; local tests use a non-secret placeholder, as CI does.
- Launcher: `npm run build`, `npm run test:contracts`, and `npx playwright test tests/e2e/group-planner.spec.ts`.
- Set `PLANNER_WEBSITE_URL` to a running local website URL to enable the website browser tests in that spec. Optional `PLANNER_SCREENSHOTS` selects the screenshot output directory.
- Website: `npx tsx --test scripts/group-planner-api.test.ts`, `npx tsc --noEmit`, and `npm run build`.

The screenshots below show actual rendered pages using browser-test fixtures, not live player data. Live Discord command registration and message delivery require the configured bot and are not exercised by the offline test suite.

![Website group board](screenshots/group-planner/website-groups.png)
![Mobile group browser](screenshots/group-planner/website-mobile-browse.png)
![Post availability](screenshots/group-planner/website-post-availability.png)
![Invite available players](screenshots/group-planner/website-find-players.png)
![Accept a planner invitation](screenshots/group-planner/website-invitation.png)
![Website applications](screenshots/group-planner/website-manage-group.png)
![Plan creation](screenshots/group-planner/website-create-group.png)
![Mobile application](screenshots/group-planner/website-mobile-group.png)
![In-game btgrp planner](screenshots/group-planner/btgrp-planner.png)
![In-game application](screenshots/group-planner/btgrp-application.png)


## Markjacobs HTTP interaction routing

When Markjacobs uses its Eve HTTP Interactions Endpoint, deploy the companion
discordagent planner-routing change as well as core. Leave Discord's existing
Interactions Endpoint URL unchanged. Gateway registration still publishes both
commands; HTTP delivery now reaches the same planner and private sessions.

The agent uses its existing BLACKTHORN_API_BASE_URL, BLACKTHORN_BTAPI_KEY and
DISCORD_PUBLIC_KEY settings. It verifies Discord's signed request and forwards
only /btgrp, /grp and btplan: buttons/select menus to
POST /discord/planner-interaction. Core requires BTAPI_KEY, validates the
forwarded signature and timestamp, then uses the shared planner for follow-ups.
The agent acknowledges Discord directly before forwarding to core and returns
HTTP 202 after the callback acknowledgement. The public key header is
trusted only from that authenticated relay. No browser credentials are involved.
Deploy core first, then the agent. Older planner controls still expire normally.


### Discord participation without account linking

/btgrp and /grp work without a game-account link. Unlinked users browse active
groups in all realms, view details, choose a place and apply using their Discord
identity. They can review and withdraw their own application or reservation.
Leaders approve or decline Discord applications against the same shared capacity.
Discord-only applications always require approval, including open-join groups.
They show as Discord members; no character, class, level or ownership is claimed.
Participants arrange suitable characters with the leader. Direct in-game invites
remain available for verified character reservations only.

The optional existing account link selects owned characters for the integrated
character workflow. Website/game leaders can manage Discord applications without
linking their own Discord identity. Guest browsing does not expose other users'
applications, roster details, character IDs, availability or invitations.

Discord-only requests persist DiscordUserId in lfg_join_request; normal database
startup adds that nullable column and index. Their game AccountName and CharacterId
remain empty. Discord actor IDs always come from signed interactions. A submitted
character ID cannot claim an owned character for an unlinked participant.
