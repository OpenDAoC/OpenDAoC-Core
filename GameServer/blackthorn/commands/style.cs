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
using DOL.GS.API;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;
using System.Numerics;
using System.Reflection;

namespace DOL.GS.Commands
{
    [Cmd(
        "&style",
        ePrivLevel.Player,
        "Executes a style by name",
        "Executes a style by name"
        )]
    public class StyleByNameCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            if (args.Length < 2) return;
            string name = String.Join(" ", args, 1, args.Length - 1);


            var styles = player.styleComponent.GetStyleList();
            List<Tuple<SpellLine, List<Skill>>> snap = player.GetAllUsableListSpells();
            Style style = null;

            foreach (var skill in styles)
            {
                if (skill.Name == name && skill is Style)
                {
                    style = skill as Style;
                    break;
                }
            }
        
            if (style == null )
            {
                player.Out.SendMessage($"You don't have access to a style named '{name}'", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }
            player.styleComponent.ExecuteWeaponStyle(style);
           
        }
    }
}