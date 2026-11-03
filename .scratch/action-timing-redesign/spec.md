# Action timing collector v2

The editor implementation and rollout notes are in `D:/Projects/blackthorn/dol-db-editor/.scratch/action-timing-redesign/implementation.md`; the original evidence audit and plan are adjacent in `spec.md`.

Collector changes: cached stable skill IDs, raw packet/name retention, telemetry version 2, character ownership boundaries, missing-timestamp stream breaks, terminal chain finalization, and bounded queues with drop logging. The client clock/protocol is unchanged. Apply the editor's additive capture-event migration before deploying the collector.

Focused validation: `dotnet test .scratch/action-timing-redesign/ActionTiming.Tests.csproj`. This links the real action-timing test sources and references GameServer, avoiding an unrelated compilation error in the full unit-test project. No server or production database was started or changed by this validation.
