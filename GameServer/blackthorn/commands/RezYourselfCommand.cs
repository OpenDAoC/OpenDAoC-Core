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

namespace DOL.GS.Commands
{
    [Cmd(
        "&rez",
        ePrivLevel.InternalTester,
        "Rez yourself.",
        "rez urself"
        )]
    public class RezyourselfCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer selfplayer = client.Player;

            if (!(selfplayer.IsAlive))
            {
                selfplayer.Health = selfplayer.MaxHealth;
                selfplayer.Mana = selfplayer.MaxMana;
                selfplayer.Endurance = selfplayer.MaxEndurance;
                selfplayer.MoveTo(client.Player.CurrentRegionID, client.Player.X, client.Player.Y, client.Player.Z,
                                  client.Player.Heading);

                selfplayer.Out.SendMessage("You revive yourself.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                selfplayer.StopReleaseTimer();
                selfplayer.Out.SendPlayerRevive(selfplayer);
                selfplayer.Out.SendStatusUpdate();
                selfplayer.Notify(GamePlayerEvent.Revive, selfplayer);
            }
            else
            {
                client.Out.SendMessage("You are not dead!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

        }
    }
}