using System;
using System.Diagnostics;

namespace DOL.GS.Commands
{
    [Cmd("&serverlos", ePrivLevel.GM,
        "Check authoritative server line of sight.",
        "/serverlos - check your selected target",
        "/serverlos ground - check your ground target")]
    public class ServerLosCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(typeof(ServerLosCommandHandler));

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (IsSpammingCommand(player, "serverlos"))
                return;
            if (args.Length > 2 || (args.Length == 2 && !string.Equals(args[1], "ground", StringComparison.OrdinalIgnoreCase)))
            {
                DisplaySyntax(client);
                return;
            }

            if (args.Length == 2)
            {
                long started = Stopwatch.GetTimestamp();
                bool clear = ServerLineOfSight.HasLineOfSight(player, player.GroundTarget);
                double microseconds = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
                string message = $"Server LoS to ground ({player.GroundTarget.X}, {player.GroundTarget.Y}, {player.GroundTarget.Z}): {(clear ? "CLEAR" : "BLOCKED OR UNSUPPORTED")}. Took {microseconds:F2} us. Region {player.CurrentRegionID}, zone {player.CurrentZone?.ID}.";
                log.Info($"{player.Name}: {message}");
                DisplayMessage(client, message);
                return;
            }

            GameObject target = player.TargetObject;
            if (target == null)
            {
                DisplayMessage(client, "Select a target, then use /serverlos. Use /serverlos ground for your ground target.");
                return;
            }

            long targetStarted = Stopwatch.GetTimestamp();
            bool visible = ServerLineOfSight.HasLineOfSight(player, target);
            double targetMicroseconds = Stopwatch.GetElapsedTime(targetStarted).TotalMicroseconds;
            string targetMessage = $"Server LoS to {target.Name} ({target.X}, {target.Y}, {target.Z}): {(visible ? "CLEAR" : "BLOCKED OR UNSUPPORTED")}. Took {targetMicroseconds:F2} us. Region {player.CurrentRegionID}, zone {player.CurrentZone?.ID}.";
            log.Info($"{player.Name}: {targetMessage}");
            DisplayMessage(client, targetMessage);
        }
    }
}
