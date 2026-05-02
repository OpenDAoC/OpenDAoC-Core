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
    }
}