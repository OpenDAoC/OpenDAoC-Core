namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&gameloop",
        ePrivLevel.Admin,
        "Temporary game loop diagnostics.",
        "/gameloop busywaitthreshold")]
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
                DisplayMessage(client, $"GameLoop._tickPacer._busyWaitThreshold = {GameLoop.BusyWaitThreshold}");
                return;
            }

            DisplaySyntax(client);
        }
    }
}
