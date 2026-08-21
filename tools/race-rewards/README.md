# Race to 50 reward report

Install dependencies in this directory, then run:

```powershell
npm install
node .\race-rewards.mjs C:\path\to\race-rewards.json
```

The script uses the read-only variables from `C:\Users\joshg\.codex\secrets\blackthorn-prod-db.env`. It never writes to the database. `RACE_EVENT_START` and `RACE_EVENT_END` can override the default event window; the report includes all completed Race to 50 runs recorded in `TimeXLevel` and applies the in-game leaderboard rules.
