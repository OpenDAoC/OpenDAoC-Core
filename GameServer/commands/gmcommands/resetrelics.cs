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
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&resetrelics",
		ePrivLevel.GM,
		"Resets all relics to their original realm locations and reinitializes the relic system",
		"/resetrelics - Returns all relics to their home realm pads and fully reloads them")]
	public class ResetRelicsCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			DisplayMessage(client, "Resetting all relics to their home realms...");

			// Get all relic records from database
			var dbRelics = GameServer.Database.SelectAllObjects<DbRelic>();

			if (dbRelics == null || dbRelics.Count == 0)
			{
				DisplayMessage(client, "No relics found in database.");
				return;
			}

			int resetCount = 0;

			// First, find all relic pads so we know where to return relics to
			ArrayList allPads = new ArrayList();
			foreach (Region region in WorldMgr.GetAllRegions())
			{
				foreach (GameObject obj in region.Objects)
				{
					if (obj is GameRelicPad pad)
					{
						allPads.Add(pad);
					}
				}
			}

			DisplayMessage(client, $"Found {allPads.Count} relic pads in the world.");

			// Update each relic in the database to reset to its home pad location
			foreach (DbRelic dbRelic in dbRelics)
			{
				// Find the home pad for this relic
				GameRelicPad homePad = null;
				foreach (GameRelicPad pad in allPads)
				{
					if (pad.Realm == (eRealm)dbRelic.OriginalRealm &&
					    pad.PadType == (eRelicType)dbRelic.relicType)
					{
						// Prefer empty pads, but take any matching pad
						if (homePad == null || pad.MountedRelics.Count == 0)
						{
							homePad = pad;
							if (pad.MountedRelics.Count == 0)
								break; // Found an empty one, use this
						}
					}
				}

				if (homePad != null)
				{
					// Update the database record to the home pad's location
					dbRelic.X = homePad.X;
					dbRelic.Y = homePad.Y;
					dbRelic.Z = homePad.Z;
					dbRelic.Region = homePad.CurrentRegionID;
					dbRelic.Heading = homePad.Heading;
					dbRelic.Realm = (int)homePad.Realm;
					dbRelic.LastRealm = (int)homePad.Realm;

					GameServer.Database.SaveObject(dbRelic);
					resetCount++;

					DisplayMessage(client, $"Reset {dbRelic.relicType} relic (ID: {dbRelic.RelicID}) to {homePad.Realm} pad");
				}
				else
				{
					DisplayMessage(client, $"WARNING: Could not find home pad for relic ID {dbRelic.RelicID} (Realm: {dbRelic.OriginalRealm}, Type: {dbRelic.relicType})");
				}
			}

			DisplayMessage(client, "========================================");
			DisplayMessage(client, $"Database updated: {resetCount} relics reset.");
			DisplayMessage(client, "Reinitializing relic system...");
			DisplayMessage(client, "========================================");

			// Now reinitialize the entire relic system to reload from database
			RelicMgr.Init();

			DisplayMessage(client, "Relic system reinitialized!");
			DisplayMessage(client, "All relics have been returned to their home realms.");

			// Broadcast to all players
			string broadcastMessage = "All relics have been reset to their home realms by a Game Master.";
			foreach (GamePlayer player in ClientService.Instance.GetPlayers())
			{
				if (player != null)
				{
					player.Out.SendMessage(broadcastMessage, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
				}
			}
		}
	}
}