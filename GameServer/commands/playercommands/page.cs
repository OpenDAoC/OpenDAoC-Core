using System;
using BlackthornLauncher;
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
            // We update in-memory and save immediately on the game loop (single row — cheap).
            // Deferring to disconnect is not safe: the player could log out and back in before
            // the disconnect save runs, causing the next session to load the old value.
            var existing = Array.Find(client.Account.CustomParams ?? [], p => p.KeyName == "CharacterPage");
            if (existing != null)
            {
                existing.Value = page.ToString(); // setter marks Dirty = true
                GameServer.Database.SaveObject(existing);
            }
            else
            {
                // First time this account uses /page — insert the row and extend the loaded array
                // so SaveObjectRelations at disconnect doesn't try to INSERT it a second time.
                var newParam = new DbAccountXCustomParam(client.Account.Name, "CharacterPage", page.ToString());
                GameServer.Database.AddObject(newParam); // marks IsPersisted = true
                var current = client.Account.CustomParams ?? [];
                var extended = new DbAccountXCustomParam[current.Length + 1];
                Array.Copy(current, extended, current.Length);
                extended[current.Length] = newParam;
                client.Account.CustomParams = extended;
            }

            AccountFriendService.PushAccountHomeUpdate(client.Account.Name);

            client.Out.SendMessage(
                $"Character page set to {page}. When you log out and return to character selection, you will see page {page} characters.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
