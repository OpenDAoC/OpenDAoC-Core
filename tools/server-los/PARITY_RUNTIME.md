# Client/server comparison

`ClientLosProbe` is an explicitly started admin diagnostic. Gameplay never reads
its client replies. Legacy replies are ignored outside an active diagnostic
session. Requests are serial, timed out, bound to a player and object-ID pair,
and pairs cannot be reused on that player object because the protocol has no nonce.

`ClientLosParityRun` consumes the CSV described in `PARITY_SAMPLING.md`. It moves
the observer to each sample, waits for region/position readiness, explicitly sends
the two stationary NPC proxies, waits another second, then requests the real
client result. Proxies use model 920, size 50, BlankBrain, PEACE and FLYING flags;
their world feet coordinates remain fixed. Objects are retained until the run
ends to avoid object-ID reuse. They are then removed from the world, never saved
to the database.

Client model 920 has Tall 75 in the installed monsters.csv. Live native endpoint
captures verify an LoS eye offset of 60 at size 50. The initial 400 valid
comparisons used the server's previous fixed offset of 64. The model-height
asset now supplies the native NPC offset; original measurements remain unchanged.
Recomputed results and fresh client replays must be identified separately.

FLYING does not prevent all client visual grounding: native captures show terrain
and water lifting some proxy feet above their server coordinates. Thus fixed
server proxy positions do not imply identical native visual endpoints. Such
disagreements remain failures, with endpoint evidence recorded separately.

The result file records the sample, object IDs, server answer, actual client
answer, status, response latency and request-time observer position. No reply,
unready observer or a failed placement is not a successful comparison. A fixed
settling delay and position acknowledgment do not independently prove every
client scene node has loaded; suspicious clear results need longer-delay replays.

The Kiki seed is `server-los-parity`, source `ClientLosParitySeed.cs`. Run its
`Run pilot` action before `Run 400 comparisons`; use `Status` or `Stop` to inspect
or end the run. Files go under the local `Debug/collision` directory with a unique
UTC timestamp. `FileMode.CreateNew` protects previous evidence from overwrite.

The first pilot collected nine matches, zero mismatches and zero timeouts in
zones 0, 1 and 19, then stopped on a temporary loading state while moving to
zone 50. This exposed a diagnostic lifecycle bug, not a successful Avalon test.
The harness was changed to wait for loading and confirm observer readiness.
