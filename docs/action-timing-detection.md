# Action timing detection

The action-timing monitor is an audit-only signal for repeated, super-human
`UseSkill`, `UseSpell`, and `CommandHandler` packet bursts. It never blocks an
action or applies an automatic punishment.

## Client telemetry trailer

The patched 1.127 client appends six bytes to all three packet types after the
original payload:

| Offset | Size | Value |
| --- | ---: | --- |
| 0 | 2 | ASCII `BT` (`0x42 0x54`) |
| 2 | 4 | Unsigned monotonic millisecond tick, little-endian |

The packet length and checksum must cover the trailer. `GetTickCount()` is
appropriate in the 32-bit client; wraparound is expected and handled with
unsigned subtraction. Unpatched clients remain compatible and are scored from
server receive time with a lower evidence weight.

The timestamp is telemetry, not trusted proof. A modified client can forge it.
The server therefore also records its own monotonic receive time and the normal
packet sequence, and requires repeated burst evidence before alerting.

## Scoring

- Adjacent actions at most 30 ms apart form a burst.
- Fewer than three actions add no suspicion.
- Client-timed bursts carry slightly more weight than server-only bursts because
  TCP delivery can batch otherwise normal inputs.
- Repeating the exact action sequence within five minutes adds extra weight.
- Suspicion decays over time and alerts are rate-limited per connection.
- An alert is a structured warning in the server log. Staff must corroborate it
  with other evidence before enforcement.

Every completed burst that meets the configured minimum action count is queued
through `SuspiciousActionBurstPersistenceService` and batch-inserted into the
dedicated `suspiciousactionburst` table. Its typed columns include the account,
character, client version, score, action count, duration, timing source, ordered
action signature, reason, zone, region, and position. The packet handler never
waits for the database write. Command arguments are never retained; only the
lowercase command name appears in a signature.

All thresholds are server properties under the `blackthorn` category.

## Why the shared AHK scripts are detectable

The reviewed scripts use AHK v1 hotkeys scoped to `ahk_class DAoCMWC`. A single
physical key commonly executes three to eight consecutive `Send` statements
with no `Sleep`. Some scripts insert comma keypresses as padding, but those do
not create action packets and therefore do not hide the rapid `UseSkill` /
`UseSpell` sequence. The stable ordered sequence repeated on every hotkey press
is a stronger signal than one isolated short interval.
