using BlackthornLauncher;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;
using System;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&nameplates",
        ePrivLevel.Player,
        "Sets mob nameplate distance in the Blackthorn Launcher.",
        "/nameplates <range>"
    )]
    public class NameplatesCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int MinMonsterRange = 1200;
        private const int MaxMonsterRange = 4000;

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (player == null)
            {
                return;
            }

            if (args.Length < 2 || !int.TryParse(args[1], out int monsterRange))
            {
                player.Out.SendMessage("Usage: /nameplates <range>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            monsterRange = Math.Clamp(monsterRange, MinMonsterRange, MaxMonsterRange);

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.NameplateDistancePatch,
                Data = new
                {
                    monsterRange
                }
            };

            string str = JsonConvert.SerializeObject(msg);
            _ = BlackthornWebSocket.SendToLauncherAsync(token, str);
            player.Out.SendMessage($"Mob nameplate distance set to {monsterRange}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
