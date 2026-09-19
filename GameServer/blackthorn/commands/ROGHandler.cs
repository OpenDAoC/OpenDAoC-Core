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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.AI.Brain;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.Quests;
using log4net;
using System.Collections;
using DOL.GS.Commands;

namespace DOL.GS.Commands
{
    [Cmd(
        "&rog",
        ePrivLevel.InternalTester,
        "AdminCommands.Code.Description",
        "AdminCommands.Code.Usage")]
    public class GetRogCmd : AbstractCommandHandler, ICommandHandler
    {

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length > 1 && args[1].Equals("endgame", StringComparison.OrdinalIgnoreCase))
            {
                GenerateEndgame(client, args.Length > 2 ? args[2] : null);
                return;
            }

            AtlasROGManager.GenerateMinimumUtilityROG(client.Player, client.Player.Level);

        }

        private void GenerateEndgame(GameClient client, string sourceName)
        {
            EndgameRogSource source = EndgameRogSource.EpicBossLoop;

            if (!string.IsNullOrEmpty(sourceName) && (!Enum.TryParse(sourceName, true, out source) || !Enum.IsDefined(typeof(EndgameRogSource), source)))
            {
                client.Out.SendMessage("Unknown endgame ROG source '" + sourceName + "'. Valid sources: " + string.Join(", ", Enum.GetNames(typeof(EndgameRogSource))), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            GamePlayer player = client.Player;
            EndgameRogResult result = EndgameRog.Generate(source, player.Realm, (eCharacterClass)player.CharacterClass.ID, player);

            if (result == null)
            {
                client.Out.SendMessage("Unknown endgame ROG source '" + source + "'. Valid sources: " + string.Join(", ", Enum.GetNames(typeof(EndgameRogSource))), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(result.Item);
            invitem.IsROG = true;
            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
            player.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "GamePlayer.PickupObject.YouGet", invitem.Name), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

            if (!string.IsNullOrEmpty(result.UnassignedProc))
                player.Out.SendMessage("PROC UNASSIGNED: " + result.UnassignedProc, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}