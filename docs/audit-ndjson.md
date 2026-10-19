# Audit NDJSON output

`AuditLogService.Record(...)` retains both existing overloads. New audit events are
written to `<server root>/logs/audit/audit-YYYYMMDD-<unique id>.ndjson` instead of
inserting into MariaDB's `auditlog` table. Existing table data is untouched.
Any consumers querying that table will not see new events after this change.
Collector forwarding is a separate deployment step.

Each UTF-8 line contains `EventId`, `Date` (UTC), `OwnerID`, `OwnerName`, `Type`,
and `Details` (structured JSON, not an escaped JSON string). Event IDs are assigned
once before enqueueing and remain stable across writer retries. Embedded newlines
in strings are JSON-escaped. Files have no byte-order mark.

## Buffering and lifecycle

- Producers serialize and enqueue records; all file writes run on one background thread.
- The writer combines records into batches up to 256 KiB, flushing at that threshold
  or every second. Under load it continuously drains complete batches.
- Each batch uses a file write followed by `Flush(flushToDisk: true)`. There is no
  per-event file open, write, or forced flush on gameplay threads.
- Files rotate before a batch would exceed 64 MiB, or on the first batch after a UTC
  date change. A single record larger than the limit gets its own oversized file;
  records are never split between files. Every process run uses unique filenames
  and never appends to an earlier run's potentially incomplete final line.
- Normal server shutdown drains after game-loop, world, disconnect, and save cleanup,
  waits for any active write, drains every accepted batch, and closes the file.
  Events racing the final close are either accepted and drained or rejected explicitly.

## Failures and retention

Pending UTF-8 payloads, including the active batch, are limited to 64 MiB (collection
and batch-buffer overhead is additional). New records exceeding that limit are
rejected with rate-limited error logging; gameplay does not wait for disk capacity.
Records submitted before initialization or after shutdown are also rejected.

Write failures retain the active batch and retry after five seconds. Before retrying,
the writer truncates the same file to its last confirmed batch boundary, removing
any partial write. A reader may already have observed a failed/unconfirmed batch;
downstream delivery must tolerate replay, using `EventId` for identification.
If the disk still fails during shutdown, shutdown reports the unwritten byte count
rather than claiming a successful drain or retrying forever.

Crashes can lose queued events and can leave an incomplete final line. Collectors
must handle that case. Successful batch flushes request durable storage, subject
to the filesystem and storage hardware's guarantees.

Rotation does **not** delete old files. Until collector delivery and a retention
policy are deployed, operators must monitor disk space and archive/remove files
according to the desired audit retention. Do not apply external copy/truncate
rotation to the active file. A collector should tail `*.ndjson`, persist offsets,
and use persistent outgoing queues.
