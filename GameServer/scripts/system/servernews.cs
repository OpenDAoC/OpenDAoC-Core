using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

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

                if (loadLocalFile)
                {
                    GameServer.Instance.ReloadPatchNotesFile(out string message);
                    DisplayMessage(client, message);
                    SendPatchNotesWindow(client.Player);
                }
                else
                {
                    _ = ReloadPatchNotesFromDiscordAsync(client);
                }
            }
        }

        private async Task ReloadPatchNotesFromDiscordAsync(GameClient client)
        {
            string message;

            try
            {
                message = await GameServer.Instance.ReloadPatchNotesFromDiscordAsync();
            }
            catch (Exception exception)
            {
                message = $"Could not refresh patch notes: {exception.Message} Showing cached patch notes.";
            }

            if (client?.Player == null)
                return;

            DisplayMessage(client, message);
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

            (List<string> PatchNotes, Dictionary<string, DiscordPatchNoteChannel> ChannelMentions) patchNotesWindowData =
                GameServer.Instance.GetPatchNotesWindowData();

            WebSocketMessageDto_OpenPatchNotes dto = new WebSocketMessageDto_OpenPatchNotes()
            {
                WindowName = "PatchNotes",
                PatchNotes = patchNotesWindowData.PatchNotes,
            };

            BlackthornWebSocket.PushOpenWindow(
                token,
                dto,
                extraData: new
                {
                    dto.PatchNotes,
                    PatchNoteChannels = patchNotesWindowData.ChannelMentions,
                });
        }
    }
}
