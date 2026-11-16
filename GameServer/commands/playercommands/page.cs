using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute("&page", ePrivLevel.Player, "Switches your character selection page.",
        "/page 1/2 Switches page of your character selection screen.")]
    public class PageCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "page"))
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            if (!int.TryParse(args[1], out int page) || page < 1 || page > 2)
            {
                client.Out.SendMessage("Invalid page number. Use /page 1 or /page 2.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (client.CharacterPage == page)
            {
                client.Out.SendMessage($"You are already set to character page {page}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            CharacterPages.Set(client, page);

            client.Out.SendMessage(
                $"Character page set to {page}. When you log out and return to character selection, you will see page {page} characters.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
