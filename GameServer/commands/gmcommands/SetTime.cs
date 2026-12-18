namespace DOL.GS.Commands
{
    [Cmd(
        "&settime",
        ePrivLevel.GM,
        "Set the game time and day speed",
        "/settime <speed> <time> - speed: 24 is normal, higher is faster. time: 1-1000 (starting time).")]
    public class SetTimeCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length != 3)
            {
                DisplaySyntax(client);
                return;
            }

            if (!uint.TryParse(args[1], out uint speed) || !uint.TryParse(args[2], out uint time))
            {
                DisplaySyntax(client);
                return;
            }

            try
            {
                WorldMgr.ChangeGameTime(speed, time / 1000.0);
            }
            catch
            {
                DisplayMessage(client, "An error occurred while changing the game time.");
                throw;
            }

            DisplayMessage(client, $"Game time changed: speed={speed}, time={time}.");
        }
    }
}
