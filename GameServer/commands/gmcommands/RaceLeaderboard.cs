using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&raceleaderboard",
        new[] { "&race50leaderboard" },
        ePrivLevel.GM,
        "Manage the Race to 50 leaderboard cache",
        "/raceleaderboard refresh - Rebuild the Race to 50 leaderboard immediately")]
    public sealed class RaceLeaderboardCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2 || !args[1].Equals("refresh", System.StringComparison.OrdinalIgnoreCase))
            {
                client.Out.SendMessage("Usage: /raceleaderboard refresh", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            RaceTo50LeaderboardService.RebuildLeaderboard();
            client.Out.SendMessage("Race to 50 leaderboard rebuilt successfully.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
