# AI Launcher Load Testing

`AI_LauncherLoadTesting` is a standalone launcher/API load runner for a live Blackthorn Core process.

It provisions deterministic load-test accounts through `/internal/loadtestauth`, logs each account in through `/login`, opens SignalR launcher connections against `/launcherhub`, registers all known launcher callbacks, exercises hub calls, runs account friend workflows, and then keeps generating sustained HTTP, SignalR, account-write, and friend-churn traffic for the configured hold time.

Example:

```powershell
dotnet run --project .\AI_LauncherLoadTesting\AI_LauncherLoadTesting.csproj -- `
  --base-url http://127.0.0.1:5000 `
  --accounts 1000 `
  --traffic-profile stress `
  --account-prefix aiload `
  --password loadtest `
  --btapi-key YOUR_BTAPI_KEY
```

Useful options:

- `--accounts 1000`
- `--base-url http://127.0.0.1:5000`
- `--traffic-profile smoke|soak|stress`
- `--account-prefix aiload`
- `--password loadtest`
- `--version 9999.0.0`
- `--btapi-key value`
- `--provision true|false`
- `--login-concurrency 8`
- `--connect-concurrency 100`
- `--friend-pairs 500`
- `--friend-removals 100`
- `--hold-seconds 300`
- `--account-home-poll-seconds 5`
- `--hub-interval-seconds 1`
- `--hub-bursts-per-interval 2`
- `--account-write-every-intervals 3`
- `--friend-churn-every-intervals 6`
- `--friend-churn-pairs 50`
- `--friend-churn-removals 25`
- `--friend-pair-offset 0`
- `--connection-churn-every-intervals 12`
- `--connection-churn-count 25`
- `--snapshot-seconds 5`
- `--startup-jitter-ms 1000`
- `--verbose true|false`

Sustained load behavior:

- The sustained phase runs independent workers, so SignalR bursts, account-home polling, account writes, friend churn, connection churn, and console snapshots are not locked to one synchronized loop.
- Every `--account-home-poll-seconds`, every logged-in account requests `/account/home`.
- Every `--hub-interval-seconds`, every connected SignalR client sends `--hub-bursts-per-interval` launcher hub bursts. Each burst calls `SetWindowOpen`, `SendChatMessage`, and `SubmitDialogResponse`.
- Every `--account-write-every-intervals` intervals, every account updates display name, status, privacy, character-page selection, and reads `/account/home`.
- Every `--friend-churn-every-intervals` intervals, the runner removes up to `--friend-churn-removals` existing friendships and creates or reconciles up to `--friend-churn-pairs` account pairs. Friend pairs are selected from the full account combination graph, so 10 accounts can exercise up to 45 distinct relationships instead of only 5 adjacent pairs.
- Every `--connection-churn-every-intervals` intervals, the runner disconnects and reconnects up to `--connection-churn-count` SignalR clients.
- Console snapshots include total HTTP success/failure counts, HTTP requests per second, SignalR messages sent and received, and SignalR message rates.
- The final endpoint summary includes average, p95, p99, and max latency buckets for HTTP endpoints and SignalR hub invokes.

Traffic profiles set stronger defaults while still allowing each option to be overridden:

- `smoke`: lighter quick verification.
- `soak`: steadier long-running traffic.
- `stress`: aggressive defaults for finding contention and rate problems.

When `--btapi-key` is supplied, the runner sends `BTAPI_KEY` plus `X-Blackthorn-Load-Test: true` on HTTP requests so a local Blackthorn Core process can exempt this intentional load-test traffic from API rate limiting.

The normal `/login` endpoint is rate limited in the server. Raise the server limit for stress runs, or lower `--login-concurrency` for slower soak tests.
