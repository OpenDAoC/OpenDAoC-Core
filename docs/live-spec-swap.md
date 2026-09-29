# Live spec swaps and launcher quickbars

This ports the in-world build activation from PR #559 onto the quickbar backup
protections from #822. A successful swap stays in the world.

## Protocol and recovery

1. The confirmed command creates a transaction for the current player, active
   slot and target slot. It sends `LiveSpecSwapRequested`, not the legacy
   `SpecSwapUpdated` logout event.
2. The launcher verifies that transaction with the authenticated hub before
   accessing files or native memory. The bridge also verifies the current
   character and client build before saving.
3. Native `save-spec` saves the current memory profile on the game window thread.
   The launcher reads the destination, atomically backs up the outgoing slot,
   and journals both layouts before acknowledging preparation.
4. On the game loop, the server revalidates the player and applies the stored
   skills/realm abilities. The controlled pet is released, including commander
   minions. Buffs and concentration end; debuffs, immunity and
   absolute cooldowns remain. It sends the new skill lists and then a unique
   marker on the same game TCP stream.
5. The launcher replaces the active INI and requests `reload-spec`. The bridge
   waits for the matching marker before invoking the native profile loader.
   Completion is acknowledged only after that reload succeeds.

The first visit to a slot preserves window settings but starts all three bars
empty. Missing keys are cleared by the native loader; GroupSize=10 covers all
100 positions. Existing per-slot INIs retain their saved layouts.

Repeated notifications share serialized file/native operations. Replayed hub
acknowledgements do not reactivate the build or resend skill lists. Failed
reloads retain the incoming layout in the journal and never resave the outgoing
bars. Repeating `/spec swap <id>` while a committed swap is pending retries its
reload; SignalR reconnects also retry renderer-owned requests.

Layout reads, snapshot saves/applies, default-profile saves, deferred panel writes,
and live/legacy spec swaps share a launcher transaction queue. The queue covers
the complete file and native operation so another profile flush cannot overwrite
an incoming INI between replacement and reload.

After a game disconnect, a new server transaction identifies the actual active
slot. If a previous swap was interrupted, preparation restores that slot from
the journal before backing it up. This prevents stale memory from overwriting
the good saved slot. Recovery does not automatically run at login: repeat the
spec command if the last swap was interrupted.

## Native addresses (game1127)

Verified against local game1127.dll (SHA-256
`1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb`):

- 0x004c1844: stdcall save of character profile, including quickbars.
- 0x0047e632: cdecl reload wrapper; its callee 0x004c66ca loads macros and
  Quickbar/Quickbar2/Quickbar3 (hotkey loop at 0x004cc23c).
- 0x00410556: six-argument cdecl packet dispatcher used by the TCP receive loop
  at 0x00419b45. The hook consumes only the matching transaction's
  `[BT-SPEC-READY:<32 hex characters>]` Message (0xAF) payload.
- 0x0104a7f8: pointer to the current encoded character name. The native save
  wrapper at 0x00493fb4 decodes it through 0x004adf9f, which swaps the nibbles
  of odd-indexed bytes. The bridge uses bounded reads and compares that name.

All addresses relocate with the loaded module. The dispatcher, save and reload
entry points are checked before use. An unsupported bridge/client refuses
preparation, leaving the build unchanged. Ordinary profile operations keep
their existing chat-layout behavior.

## Release and manual validation

Deploy the server, launcher and a rebuilt BTUI native runtime together. Updating
only the TypeScript launcher while continuing to distribute an old downloaded
CEF/bridge runtime does not enable this feature. Publish the rebuilt runtime
through the existing signed runtime packaging/release process for Windows and
the Wine bridge used on Linux. This PR does not publish a runtime or deploy a
server. Old servers retain the legacy logout INI handler.

Automated coverage includes server state/abilities/cooldowns, file round trips,
first visits, destination read failure, save/reload failure, duplicate requests,
stale character notifications, reconnect recovery and packet marker matching.
The native PR job builds the actual Win32 bridge and runs CTest.

Before release, smoke-test with the rebuilt runtime on Windows and Wine:

- Set different spells/styles/macros on all three bars in slots 1 and 2.
  Switch both directions without reaching character selection.
- Delete a slot-2-only spell and return to slot 1; its original bar must remain.
- Open an unused slot; all bars must start empty and previous slots must survive.
- Check a downgraded ability, a passive RA, concentration, a debuff and an
  active cooldown across both directions.
- Summon a spec-dependent pet and swap; the pet must be released, including a
  bonedancer's commander and minions when a minion is selected.
- Open the layout snapshot picker during a swap; both specs must keep their bars.
- Disconnect SignalR between preparation and completion, then reconnect/retry.
  Repeat with a game disconnect, then request another swap after login.
- Attempt a swap with an older bridge and while entering combat during
  preparation. The original build must remain active.

Live client smoke tests are separate from unit tests and compilation; they have
not been performed as part of this change.
