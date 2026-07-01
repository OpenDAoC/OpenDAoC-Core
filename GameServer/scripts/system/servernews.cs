namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&servernews",
         new string[] { "&sn", "&patch", "&notes" },
        ePrivLevel.Player,
        "Shows the current Server News",
        "Usage: /servernews",
        "Usage: /patch",
        "Usage: /notes")]
    public class ServerNewsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Account.PrivLevel > 1)
            {
                bool loadLocalFile = args.Length > 1 && args[1].Equals("local", System.StringComparison.OrdinalIgnoreCase);
                string message;

                if (loadLocalFile)
                    GameServer.Instance.ReloadPatchNotesFile(out message);
                else
                    GameServer.Instance.ReloadPatchNotesFromDiscord(out message);

                DisplayMessage(client, message);
            }

            GameServer.Instance.SendPatchNotesWindow(client);
        }
    }
}
