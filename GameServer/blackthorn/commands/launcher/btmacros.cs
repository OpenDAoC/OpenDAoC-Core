/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 * 
 */

using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using BlackthornLauncher;
using DOL.GS.API;
using Newtonsoft.Json;
using WebSocketSharp.Server;

namespace DOL.GS.Commands
{
    [Cmd(
        "&macros",
        ePrivLevel.Player,
        "macros.",
        "macros"
        )]
    public class BTMacrosWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            if (player == null) return;

            if (args.Length == 1)
            {
                OpenMacrosWindow(player);
                SendHelp(player);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "record":
                    if (player.IsRecording)
                        player.Out.SendMessage("Already recording. Type /macros save <name> to save or /macros cancel to abort.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    else
                        player.StartRecording();
                    break;

                case "cancel":
                    player.CancelRecording();
                    break;

                case "save":
                    if (args.Length < 3)
                    {
                        player.Out.SendMessage("Usage: /macros save <name>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    string saveName = string.Join(" ", args, 2, args.Length - 2);
                    if (!player.SaveRecording(saveName, out string saveError))
                        player.Out.SendMessage(saveError, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;

                case "delete":
                    if (args.Length < 3)
                    {
                        player.Out.SendMessage("Usage: /macros delete <name>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    string deleteName = string.Join(" ", args, 2, args.Length - 2);
                    player.DeleteMacro(deleteName);
                    break;
                case "help":
                    SendHelp(player);
                    break;

                default:
                    SendHelp(player);
                    break;
            }
        }

        private static void SendHelp(BTPlayer player)
        {
            player.Out.SendMessage("=== Macros System ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/macros record, Start recording a new macro (by trying to execute one you record it)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/macros save <name>, Save the current recording as a macro with the given name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/macros cancel, Discard the current recording without saving.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/macros delete <name>, Delete a saved macro by name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/macros help, Show this help message.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Limit: max 13 steps per macro.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void OpenMacrosWindow(BTPlayer player)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenWindow,
                Data = new WebSocketMessageDto_OpenWindow() { WindowName = "Macros" }
            };
            BTWebSocketServer.SendTo(token, JsonConvert.SerializeObject(msg));
        }
    }
}
