# Shared native chat links

PR #689 uses server-issued references for items, Wiki pages, BTMap locations,
and quests. Plain `[Item Name]` text has no special behavior and never resolves
against the viewer's inventory or the item-template cache.

## Player flow

- Open a native chat draft (for example `/send Friend `), then Shift-click an
  equipped/backpack item or drop it on the chat draft. The server snapshots that
  slot's item. The link is inserted at the caret; Enter remains the send action.
- On a Wiki article, use **Link in chat**.
- Right-click a BTMap point and use **Link in chat**. The realm-war map also
  offers this action. Existing group pings remain independent.
- Select a quest in BTMap and use **Link in chat** above its details.
- Hover an item link to inspect its captured stats. Click Wiki, location, or
  quest links to open the corresponding in-game window.

The wire format is `[Label|24-hex-reference]`. The supported native bridge
removes the reference bytes before line wrapping and keeps each ID attached to
its own history record and rendered label. Received chat displays `[Label]`;
identical labels and wrapped links keep independent identities. The draft still
contains the encoded reference, so avoid editing inside it. The native
255-character message limit applies to that encoded draft.

Shift-click a received link to insert the original reference into another draft
and forward it without taking a new item snapshot. Clients without the matching
bridge retain readable encoded text as a compatibility fallback.

## Server contract

`POST /chat/links/create` accepts one of:

- `{ kind: "item", slot, expectedName }`
- `{ kind: "wiki", pageId }`
- `{ kind: "location", zoneId, x, y, z? }` (zone-local BTMap coordinates)
- `{ kind: "quest", questId }`

The route requires an authenticated online character. Item ownership and slot
bounds are checked on the game loop; the expected name rejects stale inventory
hits but is never the resolution key. The existing item tooltip DTO is serialized
on the owning game loop, then private inventory position/lot/lock fields are
removed. Its public identity becomes the snapshot reference. Changing, moving,
selling, or deleting the source item does not alter an existing snapshot.

Wiki labels/IDs are validated against the existing Wiki cache. Locations require
a loaded zone and finite, bounded coordinates. Quest titles come from the
existing realm quest catalog or the sender's active quests. Links contain no
sender quest progress. Opening a quest selects the recipient's own quest data;
an unavailable quest produces a message rather than exposing another player's
progress or accepting the quest automatically.

`GET /chat/links?id=<reference>` resolves the stored link for an authenticated
online character. References use 96 cryptographically random bits. They are
shareable bearer references, including forwarding to another friend. Snapshots
are persisted in the automatically registered `chatlink` table, survive server
restarts, and are immutable after creation. Resolution uses a bounded 4,096-entry
server cache; cold misses query only the indexed token. Chat packet delivery and
native rendering do not query the database. Creation and resolution have separate
rate limits (60 and 600 per minute); the frontend deduplicates and bounds lookups.

## Native bridge and CEF

The existing shared-memory registry layout is retained. Additional command types
carry inventory-slot snapshot requests, safe printable draft insertion, and
link activation. Requests are processed off the render thread; insertion runs
on the game's window thread. Sending/closing the draft or losing focus invalidates
an outstanding item insertion. No insertion sends Enter or a chat packet.

The bridge recognizes only well-formed reference-bearing brackets in the wire message. Wrapped rows
retain the ID, and two identical labels retain independent identities. Link
activation opens only the four built-in destination types; it cannot execute
chat commands, teleport, or navigate an arbitrary URL.

Use the matching launcher frontend, native bridge, CEF host, and server together.
Restart the launcher/client after native changes. The local Kiki environment
uses its branch-local `build-cef-dev/bin/Release` runtime, pointing at the verified
native build under `apps/launcher/build/pr689-native/bin/Release`.

## Validation and interactive scenarios

- Release x86 bridge and CEF host builds; four native CTest suites.
- Frontend tests cover exact same-name snapshot IDs, slot requests, delayed
  insertion cancellation, hover lifetime, typed navigation, and ordinary text.
- `chat-hotlinks` Kiki seed creates two **Whisper Test Sword** items in backpack
  slots 1/2 with quality 97/100 and different Strength bonuses. It verifies that
  stored snapshots survive both source-item mutation and mutation by a reader.
- `chat-links-recipient` creates the separate friend account.
- This local database disables reward quests by default. The sender seed action
  **Load local quest catalog** enables them in this Kiki process and loads the
  real local catalog (911 templates during validation), without changing the
  shared database's server-property value. Repeat it after a server restart.
- Sender seed actions whisper both item snapshots or its current location to
  the recipient. Check both tooltips on the recipient, then exercise the native
  Shift-click/drop path and Wiki/map/quest **Link in chat** buttons.

## Native label ABI evidence

REA/Ghidra analysis of `game1127.dll`, SHA-256
`1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`:

- `0x0050b03c`: split text into history rows. Chat control is in EBX;
  four stack arguments are the VC7 string record and three native attributes;
  callee returns with `ret 16`. The bounded substitute string record is read-only.
- `0x0050ab33`: history ring insertion. Records are 0x28 bytes, capacity 2500;
  chat +0x7c4 is the record array, +0x7d0 its count, +0x7d4 the overwrite head.
- `0x0050ade6`: rebuild visible labels, one stack argument, `ret 4`.
- `0x00513ecc`: set label text. EDI holds the label, ECX the length, and the
  text pointer is a single stack argument (`ret 4`). Binding is active only
  inside chat rebuilds and uses the source history record's text pointer.

The bridge checks all entry signatures before enabling this group. If any hook
is unavailable it retains the encoded display and the normal reference parser;
it never falls back to looking up a name. History overwrites remove old bindings.

Analysis evidence: `ev_66113ab32e78d5b2562e5d2496dd0668c59b9ccab6458f10ae02f68fa7af7a7c`,
`ev_c633205386214c42e6a1599aa78e195563452cc6ff6bf1f7ea3195befd1fa4ba`,
`ev_6e9a80e869f1eae9f0f252ccc418eb56678e0fc7879b8b4752cdd6add3eeaded`,
`ev_82a2741ec83de8f92c6b41c1d534b1129f12da0e0c005f4155de8a140e5a4c01`.
Static ABI recovery is supplemented by live sender/recipient hook and binding logs;
mouse positioning and visual appearance still require the interactive client check.

## Performance behavior

- Visible text, wrapped ranges and history bindings are cached per chat control
  (maximum 32 controls). Split/rebuild hooks invalidate the cache. An unchanged
  draw does no text scan, concatenation or history-metadata locking. Once tint
  validation settles, draws outside chat return before walking cached rows.
  Hover computes glyph advances only for the row under the pointer.
- Successful immutable references remain validated until eviction/session reset;
  failed validation backs off for 60 seconds. Native tests cover success after
  a day, negative retry and reset. Cached tint refreshes on validation changes;
  unavailable native geometry retries without another successful lookup.
- Decoding a linked message no longer writes a synchronous diagnostic log.
- Quest creation reads the player's existing active/finished ID indexes and a
  versioned realm/level catalog index. It does not build a player journal DTO or
  allocate a filtered catalog for each share.
- Creation canonicalizes the public snapshot and uses a unique SHA-256 content
  index to reuse identical snapshots across requests and server restarts. A
  bounded 4096-entry hash-to-token cache avoids repeated indexed DB reads.
  Creation locks are striped; a unique-index race across processes resolves to
  the winning existing row. Changed item stats create a different snapshot.
- `ContentHash` is nullable so existing references remain valid without a table
  rewrite. Old rows are not retroactively deduplicated. New distinct snapshots
  still consume durable storage; there is deliberately no automatic expiry that
  would break saved links. The existing creation rate limit remains in effect.
- The Kiki sender seed includes **Verify snapshot deduplication**, checking
  repeated-reference reuse, changed-stat separation and original immutability.

Measured native allocation/frame results and reproduction steps are in
[the heavy-chat profile report](profiling/chat-links-2026-10-23.md).
