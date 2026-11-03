namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&gameloop",
        ePrivLevel.Admin,
        "Temporary game loop diagnostics.",
        "/gameloop busywaitthreshold",
        "/gameloop waittiming <on|off|status>")]
    public class GameLoopCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            if (args[1].Equals("busywaitthreshold", System.StringComparison.OrdinalIgnoreCase))
            {
                DisplayMessage(client, $"GameLoop._tickPacer._busyWaitThreshold = {GameLoop.BusyWaitThresholdMs}");
                return;
            }

            if (args[1].Equals("waittiming", System.StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3 || args[2].Equals("status", System.StringComparison.OrdinalIgnoreCase))
                {
                    DisplayMessage(client, $"GameLoop wait timing logging is {(GameLoop.LogWaitTiming ? "enabled" : "disabled")}; busyWaitThreshold = {GameLoop.BusyWaitThresholdMs}ms");
                    return;
                }

                if (args[2].Equals("on", System.StringComparison.OrdinalIgnoreCase))
                {
                    GameLoop.LogWaitTiming = true;
                    DisplayMessage(client, $"GameLoop wait timing logging enabled; busyWaitThreshold = {GameLoop.BusyWaitThresholdMs}ms");
                    return;
                }

                if (args[2].Equals("off", System.StringComparison.OrdinalIgnoreCase))
                {
                    GameLoop.LogWaitTiming = false;
                    DisplayMessage(client, $"GameLoop wait timing logging disabled; busyWaitThreshold = {GameLoop.BusyWaitThresholdMs}ms");
                    return;
                }
            }

            DisplaySyntax(client);
        }
    }
}
