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

DBEditor provides `/action-timing` and an Action Timing account tab. All GMs
can open, claim, release, annotate, classify, clear, reopen, and label cases.
Completed outcomes require a note, every mutation appends immutable history,
and enforcement remains in the existing account-management workflow. Clearing
covers only the frozen evidence window; another case requires newer evidence.

Rollout requires timestamp/action validation, at least two weeks of shadow and
controlled-AHK data, calibration below one review candidate per 10,000
account-hours, an experimental GM beta, and a frozen versioned threshold set.
