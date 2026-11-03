using Blackthorn.GS.Experience;
using DOL.Database;
using DOL.GS.PacketHandler;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&killpace",
        ePrivLevel.GM,
        "Reports observed PvE grinding pace stored in TimeXLevel",
        "/killpace <level> - Show kill pace by effective group size for a completed level")]
    public sealed class KillPaceCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length != 2 || !int.TryParse(args[1], out int level) || level is < 1 or > 50)
            {
                DisplaySyntax(client);
                return;
            }

            IList<DbTimeXLevel> records = GameServer.Database.SelectObjects<DbTimeXLevel>(
                DB.Column("Character_Level").IsEqualTo(level));
            IReadOnlyList<KillPaceReportRow> rows = KillPaceReport.Build(records);

            DisplayMessage(client, $"Kill pace for level {level} (histogram percentiles are approximate)");
            if (rows.Count == 0)
            {
                DisplayMessage(client, "No kill-pace samples have been recorded.");
                return;
            }

            foreach (KillPaceReportRow row in rows)
            {
                DisplayMessage(client,
                    $"Size {row.GroupSize}: samples={row.CharacterLevelSamples:N0} kills={row.Kills:N0} sessions={row.Sessions:N0} " +
                    $"kills/min={row.KillsPerMinute:F2} xp/min={row.NpcXpPerMinute:N0} " +
                    $"p25/p50/p75={row.P25Seconds}/{row.P50Seconds}/{row.P75Seconds}s " +
                    $"cons=[{KillPaceReport.FormatCons(row.Cons)}]");
            }
        }
    }
}
