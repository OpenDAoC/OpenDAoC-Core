using System;
using System.Collections.Generic;
using BlackthornLauncher;
using DOL.GS.PacketHandler;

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
            if (client?.Player == null)
                return;

            //if (client.Account.PrivLevel > (uint)ePrivLevel.Player)
            {
                bool loadLocalFile = args.Length > 1 && args[1].Equals("local", StringComparison.OrdinalIgnoreCase);
                string message;

                if (loadLocalFile)
                    GameServer.Instance.ReloadPatchNotesFile(out message);
                else
                    GameServer.Instance.ReloadPatchNotesFromDiscord(out message);

                DisplayMessage(client, message);
            }

            SendPatchNotesWindow(client.Player);
        }

        public static void SendPatchNotesWindow(GamePlayer gamePlayer, bool notifyOnMissingLauncher = true)
        {
            if (gamePlayer is not BTPlayer player)
                return;

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                if (notifyOnMissingLauncher)
                    player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);

                GameServer.Instance.GetPatchNotesForDisplay(gamePlayer.Client);
                return;
            }

            List<string> patchNotes = GameServer.Instance.GetPatchNotesForDisplay();

            WebSocketMessageDto_OpenPatchNotes dto = new WebSocketMessageDto_OpenPatchNotes()
            {
                WindowName = "PatchNotes",
                PatchNotes = patchNotes,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto, extraData: new { dto.PatchNotes });
        }
    }
}
