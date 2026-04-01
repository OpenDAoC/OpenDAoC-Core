using System;
using DOL.Database;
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

            client.CharacterPage = page;

            // DbAccountXCustomParam is already loaded via the Relation on DbAccount (AutoLoad = true).
            // Update in-memory only — dirty relations are persisted automatically when SaveObject(Account)
            // is called at disconnect, so no explicit DB call is needed here.
            var existing = Array.Find(client.Account.CustomParams ?? [], p => p.KeyName == "CharacterPage");
            if (existing != null)
            {
                existing.Value = page.ToString(); // setter marks Dirty = true
            }
            else
            {
                // First time this account uses /page — add a new entry and extend the loaded array
                // so it will be INSERT-ed by SaveObjectRelations at disconnect.
                var newParam = new DbAccountXCustomParam(client.Account.Name, "CharacterPage", page.ToString());
                var current = client.Account.CustomParams ?? [];
                var extended = new DbAccountXCustomParam[current.Length + 1];
                Array.Copy(current, extended, current.Length);
                extended[current.Length] = newParam;
                client.Account.CustomParams = extended;
            }

            client.Out.SendMessage(
                $"Character page set to {page}. When you log out and return to character selection, you will see page {page} characters.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
