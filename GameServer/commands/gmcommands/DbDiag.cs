using System;
using System.Linq;
using DOL.Database.Diagnostics;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&dbdiag",
        ePrivLevel.GM,
        "Shows database operation diagnostics.",
        "/dbdiag",
        "/dbdiag <top>",
        "/dbdiag view <operation>",
        "/dbdiag view <operation> <top>",
        "/dbdiag sources",
        "/dbdiag sources <on|off>",
        "/dbdiag sources <operation>",
        "/dbdiag sources <operation> <top>",
        "/dbdiag reset")]
    public class DbDiagCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client == null || !client.IsPlaying)
                return;

            if (args.Length > 1 && args[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
            {
                DatabaseDiagnostics.Reset();
                DisplayMessage(client, "Database diagnostics reset.");
                return;
            }

            if (args.Length > 1 && args[1].Equals("sources", StringComparison.OrdinalIgnoreCase))
            {
                DisplaySources(client, args);
                return;
            }

            int top = 15;
            string operationFilter = null;

            if (args.Length > 1 && args[1].Equals("view", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3)
                {
                    DisplaySyntax(client);
                    return;
                }

                operationFilter = args[2];

                if (args.Length > 3 && (!int.TryParse(args[3], out top) || top <= 0))
                {
                    DisplaySyntax(client);
                    return;
                }
            }
            else if (args.Length > 1 && (!int.TryParse(args[1], out top) || top <= 0))
            {
                DisplaySyntax(client);
                return;
            }

            top = Math.Min(top, 50);
            var query = DatabaseDiagnostics.GetSnapshots().AsEnumerable();

            if (!string.IsNullOrWhiteSpace(operationFilter))
                query = query.Where(snapshot => snapshot.Operation.Equals(operationFilter, StringComparison.OrdinalIgnoreCase));

            var snapshots = query.Take(top).ToList();

            if (snapshots.Count == 0)
            {
                DisplayMessage(
                    client,
                    string.IsNullOrWhiteSpace(operationFilter)
                        ? "No database diagnostics recorded yet."
                        : $"No database diagnostics recorded for operation '{operationFilter}'.");
                return;
            }

            DisplayMessage(
                client,
                string.IsNullOrWhiteSpace(operationFilter)
                    ? $"Top {snapshots.Count} database operations by total time:"
                    : $"Top {snapshots.Count} '{operationFilter}' database operations by total time:");
            DisplayMessage(client, "table | op | calls | rows | avg ms | max ms | total ms");

            foreach (var snapshot in snapshots)
            {
                DisplayMessage(
                    client,
                    $"{snapshot.TableName} | {snapshot.Operation} | {snapshot.Count:n0} | {snapshot.Rows:n0} | {snapshot.AverageElapsedMs:n2} | {snapshot.MaxElapsedMs:n0} | {snapshot.TotalElapsedMs:n0}");
            }
        }

        private void DisplaySources(GameClient client, string[] args)
        {
            if (args.Length > 2 && args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length > 3)
                {
                    DisplaySyntax(client);
                    return;
                }

                DatabaseDiagnostics.ResetSources();
                DatabaseDiagnostics.SetSourceTrackingEnabled(true);
                DisplayMessage(client, "Database source tracking turned on and previous source diagnostics cleared.");
                return;
            }

            if (args.Length > 2 && args[2].Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length > 3)
                {
                    DisplaySyntax(client);
                    return;
                }

                DatabaseDiagnostics.SetSourceTrackingEnabled(false);
                DisplayMessage(client, "Database source tracking turned off.");
                return;
            }

            string operationFilter = args.Length > 2 ? args[2] : null;
            int top = 15;

            if (args.Length > 3 && (!int.TryParse(args[3], out top) || top <= 0) || args.Length > 4)
            {
                DisplaySyntax(client);
                return;
            }

            top = Math.Min(top, 50);
            var query = DatabaseDiagnostics.GetSourceSnapshots().AsEnumerable();
            if (!string.IsNullOrWhiteSpace(operationFilter))
                query = query.Where(snapshot => snapshot.Operation.Equals(operationFilter, StringComparison.OrdinalIgnoreCase));

            var snapshots = query.Take(top).ToList();
            if (snapshots.Count == 0)
            {
                string trackingHint = DatabaseDiagnostics.IsSourceTrackingEnabled
                    ? string.Empty
                    : " Use /dbdiag sources on to start source tracking.";
                DisplayMessage(
                    client,
                    string.IsNullOrWhiteSpace(operationFilter)
                        ? $"No database source diagnostics recorded yet.{trackingHint}"
                        : $"No database source diagnostics recorded for operation '{operationFilter}'.{trackingHint}");
                return;
            }

            DisplayMessage(
                client,
                string.IsNullOrWhiteSpace(operationFilter)
                    ? $"Top {snapshots.Count} database call sites by total time:"
                    : $"Top {snapshots.Count} '{operationFilter}' database call sites by total time:");

            foreach (DatabaseDiagnosticSourceSnapshot snapshot in snapshots)
            {
                DisplayMessage(
                    client,
                    $"{snapshot.TableName} | {snapshot.Operation} | {snapshot.Count:n0} calls | {snapshot.AverageElapsedMs:n2} avg | {snapshot.MaxElapsedMs:n0} max | {snapshot.TotalElapsedMs:n0} total ms");
                DisplayMessage(client, $"  {snapshot.Source}");
            }
        }
    }
}
