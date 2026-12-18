namespace DOL.GS.Commands
{
    [Cmd(
        "&time",
        ePrivLevel.Player,
        "time in game",
        "/time")]
    public class TimeCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "time", 1000))
                return;

            if (client.Player == null)
                return;

            uint cTime = WorldMgr.GetCurrentGameTime(client.Player);
            uint hour = cTime / 1000 / 60 / 60;
            uint minute = cTime / 1000 / 60 % 60;
            uint seconds = cTime / 1000 % 60;
            bool pm = false;

            if (hour == 12)
                pm = true;
            else if (hour > 12)
            {
                hour -= 12;
                pm = true;
            }
            else if (hour == 0)
                hour = 12;

            DisplayMessage(client, $"It is {hour}:{minute:00}:{seconds:00} {(pm ? "pm" : "am")}");
            DisplayMessage(client, $"Night time: {client.Player.CurrentRegion.IsNightTime}");
        }
    }
}
