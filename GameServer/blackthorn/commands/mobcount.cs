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
using log4net;

namespace DOL.GS.Commands
{
    [Cmd(
        "&mobcount",
        ePrivLevel.GM,
        "mobcount.",
        "mobcount"
        )]
    public class MobCountCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            client.Player.Out.SendMessage($"  ", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            int count = 0;
            foreach (GameNPC npc in client.Player.GetObjectsInRadiusdebug<GameNPC>(eGameObjectType.NPC, 6000))
            {
                if (npc.ObjectState != GameObject.eObjectState.Active)
                    client.Player.Out.SendMessage($"whats going on with {npc.Name}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                count += 1;
            }
            client.Player.Out.SendMessage($"There are {count} mobs nearby", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

        }
    }
}