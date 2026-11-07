using BlackthornLauncher;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&character",
        new[] { "&charsheet", "&btcharacter", "&paperdoll" },
        ePrivLevel.Player,
        "Open the BTUI Character & Bags window, or one of its parts in a window of its own.",
        "/character - every part, in tabs",
        "/character <equipment|bonuses|bags|vault|skills|titles> - just that part",
        "/charsheet",
        "/paperdoll"
        )]
    public class CharacterBagsWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            string part = args.Length > 1 ? args[1].ToLowerInvariant() : null;
            string window = part switch
            {
                null => "CharacterBags",
                "equipment" or "doll" or "paperdoll" => "CharacterEquipment",
                "bonuses" or "bonus" or "stats" => "CharacterBonuses",
                "bags" or "backpack" => "CharacterStorage",
                "vault" or "vaults" or "saddlebags" => "CharacterVault",
                "skills" or "styles" or "spells" or "abilities" => "CharacterSkills",
                "titles" or "title" => "CharacterTitles",
                _ => null,
            };
            if (window == null)
            {
                DisplaySyntax(client);
                return;
            }

            BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow { WindowName = window });
        }
    }
}
