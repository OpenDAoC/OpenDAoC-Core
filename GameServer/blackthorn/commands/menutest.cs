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
        "&menu",
        ePrivLevel.Admin,
        "menu.",
        "menu"
        )]
    public class menucommandhandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;

            string menuText = $"Welcome to Blackthorn\nDo you want to [learn] about our new features? or do you need [support]?";

            player.TargetObject = player;
            player.Out.SendMessage(menuText, eChatType.CT_System, eChatLoc.CL_PopupWindow);
            Dictionary<string, BTDialogMenu> actions = new()
            {
                { 
                    "learn",  new BTDialogMenu()
                    {
                        Action = (BTPlayer player, BTDialogMenu previousMenu) =>
                        {
                            string text = $"Some text about learning crap";
                            player.TargetObject = player;
                            player.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                        }
                    }
                }
            };
            player.TempProperties.SetProperty($"currentmenu", actions);



        }
    }
    public class BTDialogMenu
    {
        public Action<BTPlayer, BTDialogMenu> Action
        {
            get;
            set;
        }  
    }
}