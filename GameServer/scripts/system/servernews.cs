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
            if (client.Account.PrivLevel > 1 && args.Length > 1 && args[1] == "update")
            {
                GameServer.Instance.ReloadPatchNotesFile(out string message);
                DisplayMessage(client, message);
                return;
            }

            GameServer.Instance.SendPatchNotesWindow(client);
        }
    }
}
