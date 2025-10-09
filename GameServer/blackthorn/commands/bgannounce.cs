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

using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Effects;
using DOL.GS.Friends;
using DOL.GS.GameEvents;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Scripts;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.Language;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using WebSocketSharp.Server; 

namespace DOL.GS.Commands
{
    [Cmd(
        "&bm",
        ePrivLevel.Player,
        "Broadcast a message to the battlegroup.",
        "Broadcast a message to the battlegroup."
        )]
    public class BGBroadcastCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            BattleGroup mybattlegroup = client.Player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            if (mybattlegroup == null)
            {
                client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.InBattleGroup"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!mybattlegroup.IsBGLeader(client.Player))
            {
                client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Battlegroup.LeaderCommand"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length < 2)
            {
                client.Out.SendMessage("Usage: /bm <message>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            StringBuilder text = new StringBuilder();
            text.Append(args[1]);
            for (int i = 2; i < args.Length; i++)
            {
                text.Append(" ");
                text.Append(args[i]);
            }

            string broadcastMessage = $"[{client.Player.Name}]: {text.ToString()}";

            foreach (GamePlayer ply in mybattlegroup.Members.Keys)
            {
                if (ply.IgnoreList.Contains(client.Player)) continue;
                ply.Out.SendMessage(broadcastMessage, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    } 
}