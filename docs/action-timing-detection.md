# Action-timing review ranking

The action-timing system is a shadow-mode anti-cheat signal for `UseSkill`,
`UseSpell`, and `CommandHandler`. It ranks accounts for GM review. It never
blocks an action or applies an automatic punishment.

The `action_timing_detection_enabled` server property is the master tracking
switch and defaults to `false`. Setting it to `false` prevents the persistence timer from starting and
makes every packet hook return before collecting timestamps, client state, raw
captures, logs, or database records.

## Meaning and model

The patched 1.127 client appends ASCII `BT` and a little-endian unsigned
monotonic millisecond tick to each monitored packet. The server also records
receive time, packet sequence, normalized action key, session, character, and
whether the request resolved to a valid action.

Packets without the `BT` client timestamp are ignored completely: they do not
create action buckets, pair evidence, captures, or rankings. Server arrival
time is retained only as supporting capture context and is never used as a
fallback timing source.

The trusted timestamp describes packet construction, not physical key
provenance. A manual chord and synthetic input can produce identical individual
events. The system therefore reports repeated automation-like coupling, never
`AHK detected`.

Each action is an opportunity for an ordered pair. A following action in the
same session within 350 ms records its action keys, timing source, gap, accepted
state, sequence continuity, and timing band. The review model calculates
`P(B quickly follows A | A occurred)`, sample and session counts, accepted-pair
rate, delay mean/deviation, and population percentile.

Evidence remains insufficient until the initiator occurred at least 20 times
and the pair appeared in at least two sessions. Model `coupling-v1-shadow`
describes coupling as automation-like only at 80% or higher with no more than
25 ms delay deviation. These are calibration starting values, not enforcement
thresholds. Three-action chains have no independent score.

## Which model is active

The one-key burst model below is the one that flags. The pair model described
above is off by default: `action_timing_pair_model_enabled` (default `false`)
controls whether its data is stored at all. While it is off the server writes
no pair buckets, no chain buckets and starts no raw capture for a repeated
pair; action buckets, burst buckets, key holds and burst-triggered captures are
unaffected. DBEditor queues accounts on bursts only and shows pair findings,
where they exist, as supporting evidence. Turn the property on (it is read per
action, no restart needed) only to collect pair data again, for example to look
at scripts that wait more than 80 ms between keys.

## One-key bursts

The pair model above cannot tell one key from two fast fingers: it accepts any
gap up to 350 ms and judges it by its deviation, which the coarse client clock
blurs. The burst model looks for the thing itself: one key that sends
several different skills, styles or spells at once, again and again.

A burst is a run of different skill/spell actions in one session where each
step is at most 80 ms after the previous one on the client clock. It ends at
the first longer pause, at a missing timestamp, at 8 actions, or when an action
repeats, so a key that is held down or spammed gives the same burst many times
instead of one long run. Commands are skipped. Every burst of two or more
actions is stored in `actiontimingburstbucket` (five-minute rows, 30 days) with
its count, accepted count, span statistics, `TightCount` (every step at most
50 ms) and `SameTickCount`. `BurstHash` identifies the ordered actions and
`SetHash` the same actions in any order.

A pattern is the set of actions in a burst, whatever order they arrive in, so a
script that shuffles its keys is still one pattern (`SetHash`). Model
`burst-v4-shadow` calls a pattern one-key-like when, in one character session:

- the set arrived together at least 20 times, and
- coverage is at least 80% (90% for a set of two): bursts of the set divided by
  the total uses of one of its actions. For a pair that is the less-used action;
  for three or more it is the second least-used, so at least two actions must
  almost never be used without the whole set.

With key telemetry there is a second way in: the set arrived together at least 20
times, at least 90% of its key presses were synthetic input, and at least 90% of
their measured holds were under 40 ms (with key data for most of its actions).
A real AutoHotkey script holding each key 20 ms lost a key to the
one-action-per-frame limit on 16 of 44 presses, so its full set reached only
78% coverage; every one of its presses was synthetic and held 15-17 ms.

Synthetic input alone never flags. Remote-desktop, on-screen keyboard and
remapping tools produce synthetic presses too, but they relay a person's keys
with a person's hold times (about 50-150 ms), and a single key pressed at a time
is not a burst at all.

Timing and order do not decide the flag; they describe it. The reason says
whether the set came "at key-script speed" (90% of bursts with every step at
most 50 ms) or "with short pauses", and "in the same order" or "in shuffled
order" (most common order under 80%). The score is
`100 * min(1, bursts / 50) * (0.6 coverage + 0.4 tight share)`. The first time a
set becomes one-key-like in a session the server logs one `[ActionTimingBurst]`
warning and starts a raw capture with reason `burst:<hash>`, inside the usual
daily budget.

End-to-end run on the real client in kiki (16 November 2026, scripted key input,
two sessions per profile, 45 presses each):

| Input | Burst model | Pair model |
| --- | --- | --- |
| Key script, fixed order, keys held 20 ms | flagged in session 1 | flagged after session 2 |
| Key script, fixed order, 30-60 ms waits | flagged in session 1 | flagged after session 2 |
| Key script, shuffled order, keys held 20 ms | flagged in session 1 | never flagged |
| Key script, shuffled order, 30-60 ms waits | flagged in session 1 | never flagged |
| Simulated hand roll, about 110 ms between keys | not flagged, score under 10 | not flagged, but its top score (82.6) |
| Simulated three-finger mash | not flagged (coverage 44-58%) | not flagged |

The hand roll and the mash were simulated timings, not a person at a keyboard.

Limits: a practised two-key roll by hand can stay under 50 ms per step, so a
flagged two-action pattern is a reason to open the recording, not proof. Keys
pressed in the same instant are not a concern: the client turns them into one
action. A script that waits 30-60 ms between its actions is recorded and scores
high but is only about half tight, so it is ranked rather than marked; one that
waits more than 80 ms is not a burst and is left to the pair model. Thresholds are starting values, not calibrated.

Measured on the real 1.127 client in kiki (16 November 2026, scripted key input):
the client stamps packets with `GetTickCount` (about 16 ms steps) and performs
at most one quickbar action per frame, so keys that go down in the same instant
yield one action, not several. A script holding each key 20 ms produced steps of
0-47 ms (all at most 50 ms); one waiting 30-60 ms produced 15-79 ms. The 50 ms
tight limit and the 80 ms burst limit come from those two runs.

### Key hold and input source

A game1127.dll patched with
`apps/launcher/native/btui-ingame/tools/game1127/key_telemetry` adds five bytes
before the timestamp trailer: `'B' 'H' hold_ms(u16) flags(u8)`. The code lives
inside the DLL itself (spare room in its `.btui` page, state in the unused end
of `.data`), so it needs no launcher and works however the client is started.
A server that does not know the block still finds `BT` in the last six bytes,
and clients without the patch are simply missing the data.

To build the patched DLL (the input is never modified, and a DLL whose bytes do
not match is refused):

    cd apps/launcher/native/btui-ingame/tools/game1127/key_telemetry
    cmake -S . -B build -A Win32
    cmake --build build --config Release
    python patch_game_dll.py --dll game1127.dll --code build/Release/btkey.dll --out game1127.keys.dll
    python patch_game_dll.py --dll game1127.keys.dll --check

The image size and timestamp stay the same, so the launcher's runtime patches
still accept the client. Ship the result the way game1127.dll is normally
shipped.

- `hold_ms` is how long the key behind the **previous** stamped action was held.
  A key is still down when its own action is sent, so its hold travels with the
  next action; the server attaches it to the right one. It comes from window
  message time, so it moves in steps of about 16 ms.
- The flags say whether this action followed a key press or a mouse click, and
  whether Windows reported the key as synthetic input (`SendInput` and similar).
  That report needs Windows 8 or later and is absent under some Wine builds; it
  is then stored as unknown, never as "not injected".

`actiontimingactionbucket` gains `KeyPressCount`, `InjectedCount`, `HoldCount`,
`HoldSumMs`, `HoldSquareSum` and four hold bands (0, 1-39, 40-149, 150+ ms);
`actiontimingburstbucket` gains the same counts and sums plus
`MinimumHoldMs`/`MaximumHoldMs` and `ShortHoldCount` (holds under 40 ms). The columns are added at startup. Timestamp
logging prints the values per action. Raw capture events are unchanged.

Measured on the real client with scripted input: default `SendInput`/`Send`
presses arrive as 0 ms (0-16), a script holding each key 20 ms as 15-32 ms, and
a simulated 60 ms hand press as 31-94 ms. People hold a key roughly 50-150 ms.
Hold time is easy to fake by randomising it; the synthetic-input flag is not,
short of a driver or a hardware macro. The synthetic-input share can flag a set (see above); hold time is only shown. Eleven real key presses by hand read as not synthetic, with holds of 93-437 ms.

### Turning one-key detection on

1. Deploy the server. `actiontimingburstbucket` is created at startup; no manual
   migration is needed.
2. Set `action_timing_detection_enabled` to `true` and restart the server. The
   persistence worker only starts at startup, so changing the property on a
   running server is not enough.
3. Deploy DBEditor with the matching burst review change. Its worker publishes
   new review windows by itself (model `review-v4-one-key-bursts`); the queue
   shows a "being prepared" message until the first one is ready.
4. Only players on the patched 1.127 client are seen: packets without the `BT`
   timestamp are ignored.

What to look at afterwards:

- Server log: one `[ActionTimingBurst]` warning per character session and set of
  actions, with the counts behind it.
- DBEditor `/action-timing`: flagged accounts lead the queue with a "One key"
  line. Open the account, then the "One-key bursts" tab, then the `burst:`
  recording under Recordings (All events) to see the raw presses.
- A flag is a reason to review, never an automatic penalty. Close the case with
  an outcome and a note as for any other timing case.

To check the pipeline on a test account, add it to
`action_timing_controlled_test_accounts`, bind three styles to one key with a
key script (each key held about 20 ms), press it 20 or more times, and expect
the log line and a flagged entry once the five-minute bucket has closed.
`action_timing_timestamp_logging_enabled` logs every stamped action while you
validate; turn it off again afterwards.

## Persistence

Packet handlers enqueue observations and never wait for database I/O. Compact
five-minute summaries use `actiontimingactionbucket`,
`actiontimingpairbucket`, and `actiontimingchainbucket`. The worker accumulates
totals across its five-second flushes and emits completed five-minute buckets
after a one-flush grace period. It waits for the observation backlog to drain
before closing buckets. Raw capture events still flush every five seconds.
Selected seven-day raw captures use
`actiontimingcapture` and `actiontimingcaptureevent`. One percent of ordinary
sessions are sampled, and a session is captured after the same pair appears
five times. Table batches retry independently to avoid double-counting after a
partial failure.
Raw captures expire after seven days; buckets and score snapshots expire after
30 days. Frozen case evidence and review history are retained.

The accumulator's pressure threshold is 50,000 distinct groups across action,
pair, and chain totals. Each worker batch consumes at most 5,000 observations
(at most 15,000 new groups) and drains at most 5,000 rows per bucket table.
Under pressure it emits additive partial buckets early, preserving evidence
instead of allowing unbounded memory growth. Delayed observations and process
restarts can also produce additive partial rows; readers must still sum rows
with the same bucket identity. Failed writes use the existing bounded retry
queues. Graceful shutdown waits for the worker and drains unfinished buckets.
An abrupt crash can lose the unflushed in-memory totals, normally the current
five-minute bucket plus its grace period; a backlog can extend that window.
Summary visibility is correspondingly delayed until the bucket is emitted.

Before a controlled run, add its account to the
`action_timing_controlled_test_accounts` server property, then label the exact
time range in DBEditor. Timestamp info logging is separately controlled by
`action_timing_timestamp_logging_enabled` and defaults off.

Review data uses `actiontimingrisksummary`, `actiontimingcase`,
`actiontimingreviewhistory`, and `actiontiminglabelrange`. The legacy
`suspiciousactionburst` table is preserved read-only and receives no new rows.

## DBEditor and rollout

DBEditor provides `/action-timing` and an Action Timing account tab. Accounts with a
one-key burst lead the review queue, and the account view lists every burst
pattern under One-key bursts. A one-key burst is enough to open a case. All GMs
can open, claim, release, annotate, classify, clear, reopen, and label cases.
Completed outcomes require a note, every mutation appends immutable history,
and enforcement remains in the existing account-management workflow. Clearing
covers only the frozen evidence window; another case requires newer evidence.

Rollout requires timestamp/action validation, at least two weeks of shadow and
controlled-AHK data, calibration below one review candidate per 10,000
account-hours, an experimental GM beta, and a frozen versioned threshold set.
