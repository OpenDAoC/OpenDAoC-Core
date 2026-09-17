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

using Blackthorn.GS.QuestDirector;
using DOL.GS.Quests;

namespace DOL.GS.Commands
{
	// Command handler for the various /commands used in quests
	[CmdAttribute(
		"&search",
		ePrivLevel.Player,
		"Search the current area.",
		"/search")]
	public class QuestSearchCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "search"))
				return;

			GamePlayer player = client.Player;

			if (player == null)
				return;

			bool searched = player.CommandActiveQuests(AbstractQuest.eQuestCommand.SEARCH);

			// Also check for DataQuests started via searching
			if (searched == false)
			{
				foreach (AbstractArea area in player.CurrentAreas)
				{
					if (area is not QuestSearchArea questSearchArea || questSearchArea.DataQuest == null || questSearchArea.Step != 0)
						continue;

					if (questSearchArea.DataQuest.Command(player, AbstractQuest.eQuestCommand.SEARCH_START, area))
						searched = true;
				}
			}

			// Quest Director objectives are not part of the legacy active quest list.
			// Report the command explicitly so quests such as Lisreen's Plight can
			// advance when the player's current step expects /search.
			if (QuestDirectorNpcBehaviorService.Progress(player, new QuestDirectorObjectiveSignal("use-command", "search")))
				searched = true;

			if (searched == false)
			{
				player.Out.SendMessage("You can't do that here!", DOL.GS.PacketHandler.eChatType.CT_Important, DOL.GS.PacketHandler.eChatLoc.CL_SystemWindow);
			}
		}
	}
}
