# Shared native chat links

PR #689 uses server-issued references for items, Wiki pages, BTMap locations,
and quests. Plain `[Item Name]` text has no special behavior and never resolves
against the viewer's inventory or the item-template cache.

## Player flow

- Open a native chat draft (for example `/send Friend `), then Shift-click an
  equipped/backpack item. The server snapshots that
  slot's item. The link is inserted at the caret; Enter remains the send action.
- Dragging an item onto native chat uses the game's original item parsing.
  It does not depend on the tooltip overlay or the snapshot API.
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
  Shift-click path and Wiki/map/quest **Link in chat** buttons. Separately verify
  that bag and equipped item drops still produce the game's normal item parse.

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

## Inventory gestures (25 October 2026)

Inventory name-buffer indices are not server inventory slots. Weapon drag
indices 0..3 map to protocol slots 10..13. Worn-item drag indices 10..18 and
21..26 map to protocol slots 21..29 and 32..37. Equipment hit-control IDs are
one-based instead; backpack IDs 40..79 already match protocol slots. Keep the
local name lookup and the authenticated server slot conversion separate.
Unused equipment positions, vaults and non-inventory controls are rejected.

Shift-click can open a draft before requesting the immutable snapshot. It does
not send a message and retains Enter/Escape/focus-loss cancellation of delayed
responses. It reads the game's existing cursor-call target so the Stats panel's
inverse scaling applies to the native inventory hit test too.

Validation: all six native suites pass, including weapon/armor/jewelry/backpack
slot conversions and invalid slots. Live authenticated API checks passed for
11 occupied equipped slots (10,11,12,21,22,23,25,26,27,28,29). Mouse-based drag
verification was interrupted by the user; those API checks are not a claim of
completed mouse acceptance testing.

REA observations for the same client SHA-256 recorded above: native chat-drop
cursor extraction and conversion in `0x005279d8`:
`ev_41f1835062b3a5ab3e107aa5d2b530a40a3c4f679492fd8ac56f1c8ca549e99e`,
`ev_55db5c046630c4116651fe019ef1ace2b829a5d1fcd621e792a088700f1af901`;
mouse cursor path `0x0042795b`:
`ev_0567adb220334ebb3b5a8e0b44060bbf2b867da5544ca475e2a8495d7317ee43`;
inventory hit-entry bytes `0x00543a18`:
`ev_0dccc2d3403fe68e689bd652c2133160e3f99b5d46dd0878c01c7c030ac019f7`.
Server slot values are defined in `GameServer/gameutils/IGameInventory.cs`.

### Shift-click input correction (26 October 2026)

Shift-click now queries the native window list at the mapped cursor position,
requires the topmost adapter to be the inventory page, and calls that adapter's
virtual item hit test (`vtable + 0x2c`). It no longer depends on cached selection
at `ui + 0x371b4` or invokes the XML control hit test directly on the inventory
data object. Client coordinates are converted to configured UI pixels after
the existing Stats cursor mapping. A valid inventory click takes keyboard focus
back from CEF before opening the chat draft. Clicks covered by a BTUI window
still follow the BTUI input path. Gesture-only diagnostics distinguish a missed
item hit from a draft/request failure; no per-frame logging was added.

Static client evidence: `0x004cc490` selects the topmost adapter and dispatches
through its virtual hit test before inspecting item type and slot
(`ev_e061d4d83516d5b1f40e36a334dfb7d2a2191b6bc13545234554e9856acd074d`).
`0x004cc3f3` walks the current window list and checks visibility and bounds
(`ev_cbc7488d56e3f0bf01435a7faf91d6bf0d60adf82a9904be6324330d4cf91c6d`).
These are static observations, not completed in-game Shift-click acceptance.

### Restore native item parsing (28 October 2026)

The chat-drop hook replaced the game's original item action with an asynchronous
snapshot request. Recognized item drops never reached the original handler,
including when the draft could not open, the shared-memory queue rejected the
request, or the frontend/API failed later. The frontend only logged failures,
so a player could lose the normal item parse without any chat output.

Remove the ChatTab action/drop detour entirely. The original client now owns
all drag-to-chat handling and cursor cleanup; Shift-click remains the explicit
exact-snapshot gesture. Link rendering and hover tooltips remain independent
of the restored native drop path. The earlier dated drag-conversion notes above
describe the superseded implementation.

Manual acceptance: use the `chat-hotlinks` seed's bag swords and generated worn
gear. Drop each onto chat with its draft both closed and open, compare the
native parse with an unmodified client, and repeat while the snapshot API or
tooltip overlay is unavailable. Separately Shift-click both same-name swords
and check that their exact snapshots still differ. These in-game cases remain
pending until exercised in the client.

### Scaled chat hover coordinates (1 November 2026)

Native chat controls, row positions, and glyph advances use the game's logical
UI coordinate space. Mouse hit testing and the CEF tooltip overlay use display
pixels. Comparing these directly left a phantom hover region above the rendered
link when the in-game UI scale exceeded 1x.

The bridge now maps the chat rectangle, row bounds, and individual link bounds
from the current logical UI dimensions to the current backbuffer dimensions.
The same display-space link rectangle is retained for hover lifetime, clicks,
and the tooltip anchor. Conversion runs on each draw, so changes to UI scale or
viewport do not require a new chat message or a cached text-layout rebuild.
The mapping uses bounded integer arithmetic and stack values without new heap
allocations. Fractional edges round outward to retain hoverable edge pixels.

Native geometry regression cases cover 1x, 1.25x, 1.5x, and 2x scaling, rejection
of the old unscaled hover location, clipped/fractional edges, independent axis
ratios, and unavailable dimensions. In-game visual acceptance remains pending:
use the `chat-hotlinks` seed action **Scaled chat link hover checks**, hover and
click the visible short and wrapped links at each scale, and change scale while
the same chat history is still displayed.

### Companion chat support (1 November 2026)

Companion launches now start a native chat session with only the click-through
tooltip surface preloaded. This supplies chat-reference validation, native item
snapshot requests, hover tooltips, and forwarding while regular BTUI panels
remain Electron windows on the selected Companion display. The session registry
is passed to the game at launch just as it is for in-game presentation. Recovery
also restores this session when the launcher reconnects to a compatible game.

Companion Wiki and map actions show **Copy chat link**, copy the server-issued
reference, and confirm the Ctrl+V paste step. Clipboard failures remain visible
and can be retried. Clicking a Wiki/location/quest reference from native chat
routes through a narrow launcher command that accepts only typed Wiki/Map
destinations and opens the existing Companion window with its payload.

Restart both launcher and game after updating: an older Companion game did not
inherit a chat registry. The companion tooltip service uses the bundled CEF
runtime; explicitly disabling that runtime also disables native chat tooltips.

Regression checks cover Companion host startup with only the tooltip surface,
bridge detection/recovery, typed destination routing, exact clipboard text,
clipboard errors, and the copy confirmation UI. Manual acceptance uses the
`chat-hotlinks` seed action **Companion chat checks**: hover both exact item
snapshots, copy a Wiki link from its Companion window, paste it into game chat,
and click the received link to open that article on the Companion display.
End-to-end multi-display acceptance remains pending.
