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
        "&sequence",
        new[] { "&btsequence" },
        ePrivLevel.Admin,
        "Open the sequence editor and manage recorded command sequences.",
        "sequence",
        "btsequence"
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
                        player.Out.SendMessage("Already recording. Type /sequence save <name> to save or /sequence cancel to abort.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    else
                        player.StartRecording();
                    break;

                case "cancel":
                    player.CancelRecording();
                    break;

                case "save":
                    if (args.Length < 3)
                    {
                        player.Out.SendMessage("Usage: /sequence save <name>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    string saveName = string.Join(" ", args, 2, args.Length - 2);
                    if (!player.SaveRecording(saveName, out string saveError))
                        player.Out.SendMessage(saveError, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;

                case "delete":
                    if (args.Length < 3)
                    {
                        player.Out.SendMessage("Usage: /sequence delete <name>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
            player.Out.SendMessage("=== Sequence System ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/sequence, Open sequence editor", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/sequence record, Start recording a new sequence (by trying to execute one you record it)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/sequence save <name>, Save the current recording as a sequence with the given name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/sequence cancel, Discard the current recording without saving.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/sequence delete <name>, Delete a saved sequence by name.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("/sequence help, Show this help message.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Limit: max 13 steps per sequence.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void OpenMacrosWindow(BTPlayer player)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow() { WindowName = "Sequences" });
        }
    }
}
