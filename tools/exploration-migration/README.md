# Exploration storage migration

The tool has no database connection and needs no credentials. It generates one
standalone MariaDB SQL file:

```powershell
python tools/exploration-migration/migrate_exploration.py
```

Output:

```text
tools/exploration-migration/exploration_migration.sql
```

To choose another output path or batch size:

```powershell
python tools/exploration-migration/migrate_exploration.py `
  --output C:\temp\blackthorn-exploration-migration.sql `
  --batch-size 25000
```

Create/register the normalized exploration tables through the normal database
schema workflow first. Then run the generated file with a write-capable
MariaDB account after deploying the accompanying GameServer code:

```powershell
mariadb --host DB_HOST --user DB_USER --password --database DB_NAME `
  --execute="source D:/Projects/blackthorn/blackthorn-core/tools/exploration-migration/exploration_migration.sql"
```

The SQL file:

- installs a temporary trigger that mirrors discoveries made during migration;
- copies historical rows in committed batches and can be safely rerun;
- rejects malformed character UUIDs before committing their batch;
- validates that every legacy character/account membership exists;
- enables normalized reads and dual writes only after validation succeeds;
- retains both the mirror trigger and `player_explored` for rollback.

After it finishes successfully, restart every game-server process. Observe the
dual-write rollout through the desired rollback window. Then set:

```text
exploration_legacy_write_enabled=False
exploration_normalized_write_enabled=True
exploration_normalized_read_enabled=True
```

Restart all processes again, then remove the no-longer-needed trigger:

```sql
DROP TRIGGER IF EXISTS trg_player_explored_normalize;
```

Do not drop `player_explored` until backups and the rollback window have
expired.
