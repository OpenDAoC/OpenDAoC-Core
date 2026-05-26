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
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS.Keeps
{
	public class RelicGateMgr
	{
		// -----------------------------------------------------------------------
		// Keep chain IDs
		// -----------------------------------------------------------------------

		/// <summary>Albion Power Relic Wall chain: Caer Benowyc, Caer Berkstead, Caer Boldiam, Caer Renaris</summary>
		private static readonly int[] ALB_POWER = { 50, 51, 53, 55 };

		/// <summary>Albion Strength Relic Wall chain: Caer Benowyc, Caer Erasleigh, Caer Sursbrooke, Caer Hurbury</summary>
		private static readonly int[] ALB_STRENGTH = { 50, 52, 54, 56 };

		/// <summary>Midgard Power Relic Wall chain: Bledmeer Faste, Nottmoor Faste, Glenlock Faste, Arvakr Faste</summary>
		private static readonly int[] MID_POWER = { 75, 76, 79, 81 };

		/// <summary>Midgard Strength Relic Wall chain: Bledmeer Faste, Blendrake Faste, Hlidskialf Faste, Fensalir Faste</summary>
		private static readonly int[] MID_STRENGTH = { 75, 78, 77, 80 };

		/// <summary>Hibernia Power Relic Wall chain: Dun Crauchon, Dun Crimthain, Dun nGed, Dun Scathaig</summary>
		private static readonly int[] HIB_POWER = { 100, 101, 103, 112 };

		/// <summary>Hibernia Strength Relic Wall chain: Dun Crauchon, Dun Bolg, Dun da Behnn, Dun Ailinne</summary>
		private static readonly int[] HIB_STRENGTH = { 100, 102, 104, 113 };

		// -----------------------------------------------------------------------
		// Door IDs per chain — edit these when you have the real DB IDs.
		// DoorMgr uses RelicGateDoorIDs to instantiate them as GameRelicDoor.
		// -----------------------------------------------------------------------
		private static readonly int[] ALB_POWER_DOORS    = { 12086304,  12086305,  12086306  };
		private static readonly int[] ALB_STRENGTH_DOORS = { 11178405,  11178406,  11178404  };
		private static readonly int[] MID_POWER_DOORS    = { 112347604, 112347605, 112347606 };
		private static readonly int[] MID_STRENGTH_DOORS = { 111347604, 111347605, 111347606 };
		private static readonly int[] HIB_POWER_DOORS    = { 210347606, 210347604, 210347605 };
		private static readonly int[] HIB_STRENGTH_DOORS = { 211347606, 211347605, 211347604 };

		/// <summary>
		/// All relic gate door IDs. DoorMgr checks this on load to instantiate
		/// these doors as GameRelicDoor instead of GameKeepDoor.
		/// </summary>
		public static readonly HashSet<int> RelicGateDoorIDs;

		static RelicGateMgr()
		{
			RelicGateDoorIDs = new HashSet<int>();
			foreach (int[] chain in new[] { ALB_POWER_DOORS, ALB_STRENGTH_DOORS, MID_POWER_DOORS, MID_STRENGTH_DOORS, HIB_POWER_DOORS, HIB_STRENGTH_DOORS })
				foreach (int id in chain)
					RelicGateDoorIDs.Add(id);
		}

		// -----------------------------------------------------------------------
		// Messages
		// -----------------------------------------------------------------------
		private const string MSG_ALB_POWER_OPEN     = "The gates of Albion's Power Relic Temple have been opened!";
		private const string MSG_ALB_STRENGTH_OPEN  = "The gates of Albion's Strength Relic Temple have been opened!";
		private const string MSG_MID_POWER_OPEN     = "The gates of Midgard's Power Relic Temple have been opened!";
		private const string MSG_MID_STRENGTH_OPEN  = "The gates of Midgard's Strength Relic Temple have been opened!";
		private const string MSG_HIB_POWER_OPEN     = "The gates of Hibernia's Power Relic Temple have been opened!";
		private const string MSG_HIB_STRENGTH_OPEN  = "The gates of Hibernia's Strength Relic Temple have been opened!";

		private const string MSG_ALB_POWER_CLOSE    = "The gates of Albion's Power Relic Temple have been closed!";
		private const string MSG_ALB_STRENGTH_CLOSE = "The gates of Albion's Strength Relic Temple have been closed!";
		private const string MSG_MID_POWER_CLOSE    = "The gates of Midgard's Power Relic Temple have been closed!";
		private const string MSG_MID_STRENGTH_CLOSE = "The gates of Midgard's Strength Relic Temple have been closed!";
		private const string MSG_HIB_POWER_CLOSE    = "The gates of Hibernia's Power Relic Temple have been closed!";
		private const string MSG_HIB_STRENGTH_CLOSE = "The gates of Hibernia's Strength Relic Temple have been closed!";

		// -----------------------------------------------------------------------
		// Startup
		// -----------------------------------------------------------------------

		/// <summary>
		/// Synchronises all relic gate door states with actual keep ownership on server start.
		/// No player messages are sent — no players are online yet.
		/// </summary>
		[GameServerStartedEvent]
		public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
		{
			SyncChain(ALB_POWER,    ALB_POWER_DOORS);
			SyncChain(ALB_STRENGTH, ALB_STRENGTH_DOORS);
			SyncChain(MID_POWER,    MID_POWER_DOORS);
			SyncChain(MID_STRENGTH, MID_STRENGTH_DOORS);
			SyncChain(HIB_POWER,    HIB_POWER_DOORS);
			SyncChain(HIB_STRENGTH, HIB_STRENGTH_DOORS);
		}

		// -----------------------------------------------------------------------
		// Public API
		// -----------------------------------------------------------------------

		public static void CheckKeep(AbstractGameKeep keep)
		{
			if (keep == null)
				return;

			eRealm keepOriginalRealm = keep.OriginalRealm;

			if (keepOriginalRealm == eRealm.Albion)
			{
				CheckKeepChain(ALB_POWER, ALB_POWER_DOORS,    MSG_ALB_POWER_OPEN,    MSG_ALB_POWER_CLOSE);
				CheckKeepChain(ALB_STRENGTH, ALB_STRENGTH_DOORS, MSG_ALB_STRENGTH_OPEN, MSG_ALB_STRENGTH_CLOSE);
			}
			else if (keepOriginalRealm == eRealm.Midgard)
			{
				CheckKeepChain(MID_POWER, MID_POWER_DOORS,    MSG_MID_POWER_OPEN,    MSG_MID_POWER_CLOSE);
				CheckKeepChain(MID_STRENGTH, MID_STRENGTH_DOORS, MSG_MID_STRENGTH_OPEN, MSG_MID_STRENGTH_CLOSE);
			}
			else if (keepOriginalRealm == eRealm.Hibernia)
			{
				CheckKeepChain(HIB_POWER, HIB_POWER_DOORS,    MSG_HIB_POWER_OPEN,    MSG_HIB_POWER_CLOSE);
				CheckKeepChain(HIB_STRENGTH, HIB_STRENGTH_DOORS, MSG_HIB_STRENGTH_OPEN, MSG_HIB_STRENGTH_CLOSE);
			}
		}

		// -----------------------------------------------------------------------
		// Private helpers
		// -----------------------------------------------------------------------

		/// <summary>Sets door state to match keep ownership with no player broadcast.</summary>
		private static void SyncChain(int[] chain, int[] doorIds)
		{
			bool allEnemy = true;
			foreach (int keepid in chain)
			{
				AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepid);
				if (keep == null || keep.Realm == keep.OriginalRealm) { allEnemy = false; break; }
			}
			eDoorState target = allEnemy ? eDoorState.Open : eDoorState.Closed;
			foreach (int id in doorIds)
			{
				GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
				if (door == null) continue;
				if      (target == eDoorState.Open   && door.State != eDoorState.Open)   door.OpenDoor();
				else if (target == eDoorState.Closed && door.State != eDoorState.Closed) door.CloseDoor();
			}
		}

		private static void CheckKeepChain(int[] chain, int[] doorIds, string openMessage, string closeMessage)
		{
			bool allKeepsTakenByEnemy = true;

			foreach (int keepid in chain)
			{
				AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepid);
				if (keep == null || keep.Realm == keep.OriginalRealm)
				{
					allKeepsTakenByEnemy = false;
					break;
				}
			}

			if (allKeepsTakenByEnemy)
			{
				bool anyOpened = false;
				foreach (int id in doorIds)
				{
					GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
					if (door != null && door.State != eDoorState.Open) { door.OpenDoor(); anyOpened = true; }
				}

				if (anyOpened)
					foreach (GamePlayer player in ClientService.Instance.GetPlayers())
					{
						player.Out.SendMessage(openMessage, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
						player.Out.SendMessage(openMessage, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					}
			}
			else
			{
				bool anyClosed = false;
				foreach (int id in doorIds)
				{
					GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
					if (door != null && door.State != eDoorState.Closed) { door.CloseDoor(); anyClosed = true; }
				}

				if (anyClosed)
					foreach (GamePlayer player in ClientService.Instance.GetPlayers())
					{
						player.Out.SendMessage(closeMessage, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
						player.Out.SendMessage(closeMessage, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					}
			}
		}
	}
}
