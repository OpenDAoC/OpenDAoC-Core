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
            if (args.Length > 1 && (!int.TryParse(args[1], out top) || top <= 0))
            {
                DisplaySyntax(client);
                return;
            }

            top = Math.Min(top, 50);
            var snapshots = DatabaseDiagnostics.GetSnapshots().Take(top).ToList();

            if (snapshots.Count == 0)
            {
                DisplayMessage(client, "No database diagnostics recorded yet.");
                return;
            }

            DisplayMessage(client, $"Top {snapshots.Count} database operations by total time:");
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
