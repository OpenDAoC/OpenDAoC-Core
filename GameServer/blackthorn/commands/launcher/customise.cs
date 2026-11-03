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
        "&customise",
        new[] { "&btcustomise", "&btcustomize", "&customize" },
        ePrivLevel.Player,
        "Open character customisation in a capital city. Resetting your starting stats needs the Stat Respec realm standing bonus.",
        "customise",
        "btcustomise"
        )]
    public class customiseWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {

                player.Out.SendMessage($"Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            if (!player.CurrentRegion.IsCapitalCity)
            {

                player.Out.SendMessage($"You must be in a capital city to use this command!", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            if (StatRespecPolicy.TryGetLockedMessage(player, out string locked))
            {
                player.Out.SendMessage(locked, eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"Saving a new stat distribution costs {Money.GetString(StatRespecPolicy.RespecCost)}. Closing the window costs you nothing.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            int scale = 100;
            if (args.Length > 1)
            {
                if (int.TryParse(args[1], out int parsedScale))
                {
                    // Validate scale range (e.g., 25-200%)
                    if (parsedScale >= 25 && parsedScale <= 200)
                    {
                        scale = parsedScale;
                    }
                }
            }
            WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "Customise",
                Scale = scale
            };
            BlackthornWebSocket.PushOpenWindow(token, iii);
        }
    }
}
