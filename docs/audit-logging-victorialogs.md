# Audit logging through VictoriaLogs

Blackthorn audit events are written as buffered NDJSON on the game-server host,
tailed by the host OpenTelemetry Collector, forwarded through the tools-server
OTel gateway, and stored in VictoriaLogs for 90 days.

## Configuration

`serverconfig.xml` supports two settings:

```xml
<AuditLogSink>dual</AuditLogSink>
<AuditLogFile>/var/log/blackthorn/audit.ndjson</AuditLogFile>
```

`AuditLogSink` accepts:

- `mysql`: write only to the existing `auditlog` table. This remains the code
  default for installations which have not configured the migration.
- `dual`: write independently to MySQL and NDJSON. Production starts in this
  mode so both destinations can be compared before cutover.
- `ndjson`: stop adding rows to MySQL and write only to NDJSON.

The configured filename is a base name. The writer creates files such as
`audit-20260816-000.ndjson`, starts a new segment at 128 MiB, starts a new file
on each UTC day, and retains seven UTC days locally.

## Record schema

Every line is one complete JSON object:

```json
{
  "timestamp": "2026-08-16T14:30:00.123456Z",
  "event_id": "b902e49710ad454bab2cfd92913e22d2",
  "category": "audit",
  "event_type": "PlayerTradeCompleted",
  "owner_id": "character-object-id",
  "owner_name": "Example",
  "details_json": "{\"owner\":{...},\"partner\":{...}}"
}
```

`owner_id` is intentionally a top-level field. It is the stable character ID
returned by `AuditLogService.GetPlayerId`, not an account name or display name.
It must remain an ordinary VictoriaLogs field rather than a stream field because
its cardinality is high.

## Common LogsQL queries

Exact owner lookup:

```logsql
owner_id:="character-object-id"
```

Owner and event type:

```logsql
owner_id:="character-object-id" AND event_type:="PlayerTradeCompleted"
```

Owner activity over the Grafana-selected time range grouped by event type:

```logsql
owner_id:="character-object-id" | stats by (event_type) count()
```

The exact filter (`:=`) should be used for IDs. Do not use a full-text word
filter for `owner_id`.

## Buffering and failure behavior

Gameplay paths only serialize and enqueue an event. A background timer drains
up to 500 NDJSON records at a time every second. The file remains open and the
managed stream is flushed once per batch; the writer does not open, close, or
force an operating-system `fsync` for each event.

MySQL and NDJSON have separate queues in `dual` mode. Failure in one sink does
not block or duplicate the successful sink. Failed batches are requeued for a
later attempt, and graceful shutdown drains every batch rather than only the
first batch.

The following OTel metrics describe the migration:

- `daoc.audit.mysql.records_written`
- `daoc.audit.mysql.write_failures`
- `daoc.audit.mysql.pending`
- `daoc.audit.ndjson.records_written`
- `daoc.audit.ndjson.write_failures`
- `daoc.audit.ndjson.pending`

## Rollout

1. Deploy the OTel agent configuration before or with the game-server build.
2. Run `dual` mode for at least 48 hours.
3. Compare MySQL and VictoriaLogs counts by hour and `event_type`, allowing for
   the MySQL one-minute flush interval.
4. Test exact `owner_id` queries for representative characters.
5. Confirm both pending gauges return to zero and both failure counters remain
   unchanged.
6. Change `blackthorn_srv_audit_log_sink` to `ndjson` and redeploy the game
   configuration.
7. Keep the MySQL table for at least 90 days as rollback/history before removing
   it.

Rollback is a configuration change back to `dual` or `mysql`; no call-site
changes are required.
