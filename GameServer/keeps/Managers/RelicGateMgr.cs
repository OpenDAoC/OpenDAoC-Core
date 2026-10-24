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
using System.Threading;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS.Keeps
{
	public class RelicGateMgr
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly Lock GateStateLock = new();

		private static readonly AbstractGameKeep.eKeepType[] POWER_SHARED_KEEP_TYPES =
		{
			AbstractGameKeep.eKeepType.Crauchon_Bledmeer_Benowyc,
			AbstractGameKeep.eKeepType.Crimthain_Nottmoor_Berkstead,
			AbstractGameKeep.eKeepType.nGed_Glenlock_Boldiam,
		};

		private static readonly AbstractGameKeep.eKeepType[] STRENGTH_SHARED_KEEP_TYPES =
		{
			AbstractGameKeep.eKeepType.Crauchon_Bledmeer_Benowyc,
			AbstractGameKeep.eKeepType.Bolg_Hlidskialf_Erasleigh,
			AbstractGameKeep.eKeepType.DaBehnn_Blendrake_Sursbrooke,
		};

		private const AbstractGameKeep.eKeepType POWER_FINAL_KEEP_TYPE = AbstractGameKeep.eKeepType.Ailinne_Arvakr_Hurbury;
		private const AbstractGameKeep.eKeepType STRENGTH_FINAL_KEEP_TYPE = AbstractGameKeep.eKeepType.Scathaig_Fensalir_Renaris;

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
				{
					if (!RelicGateDoorIDs.Add(id) && log.IsErrorEnabled)
						log.Error($"Relic gate door ID {id} is assigned to more than one gate chain.");
				}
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
			SyncChain(eRealm.Albion, eRelicType.Magic, ALB_POWER_DOORS);
			SyncChain(eRealm.Albion, eRelicType.Strength, ALB_STRENGTH_DOORS);
			SyncChain(eRealm.Midgard, eRelicType.Magic, MID_POWER_DOORS);
			SyncChain(eRealm.Midgard, eRelicType.Strength, MID_STRENGTH_DOORS);
			SyncChain(eRealm.Hibernia, eRelicType.Magic, HIB_POWER_DOORS);
			SyncChain(eRealm.Hibernia, eRelicType.Strength, HIB_STRENGTH_DOORS);
		}

		// -----------------------------------------------------------------------
		// Public API
		// -----------------------------------------------------------------------

		public static void CheckKeep(AbstractGameKeep keep)
		{
			if (keep == null)
				return;

			lock (GateStateLock)
			{
				ICollection<AbstractGameKeep> frontierKeeps = GameServer.KeepManager.GetFrontierKeeps();
				eRealm keepOriginalRealm = keep.OriginalRealm;

				if (keepOriginalRealm == eRealm.Albion)
				{
					CheckKeepChain(eRealm.Albion, eRelicType.Magic, ALB_POWER_DOORS, MSG_ALB_POWER_OPEN, MSG_ALB_POWER_CLOSE, frontierKeeps);
					CheckKeepChain(eRealm.Albion, eRelicType.Strength, ALB_STRENGTH_DOORS, MSG_ALB_STRENGTH_OPEN, MSG_ALB_STRENGTH_CLOSE, frontierKeeps);
				}
				else if (keepOriginalRealm == eRealm.Midgard)
				{
					CheckKeepChain(eRealm.Midgard, eRelicType.Magic, MID_POWER_DOORS, MSG_MID_POWER_OPEN, MSG_MID_POWER_CLOSE, frontierKeeps);
					CheckKeepChain(eRealm.Midgard, eRelicType.Strength, MID_STRENGTH_DOORS, MSG_MID_STRENGTH_OPEN, MSG_MID_STRENGTH_CLOSE, frontierKeeps);
				}
				else if (keepOriginalRealm == eRealm.Hibernia)
				{
					CheckKeepChain(eRealm.Hibernia, eRelicType.Magic, HIB_POWER_DOORS, MSG_HIB_POWER_OPEN, MSG_HIB_POWER_CLOSE, frontierKeeps);
					CheckKeepChain(eRealm.Hibernia, eRelicType.Strength, HIB_STRENGTH_DOORS, MSG_HIB_STRENGTH_OPEN, MSG_HIB_STRENGTH_CLOSE, frontierKeeps);
				}
			}
		}

		public static AbstractGameKeep ResolveKeep(eRealm realm, AbstractGameKeep.eKeepType keepType)
		{
			return ResolveKeep(GameServer.KeepManager.GetFrontierKeeps(), realm, keepType);
		}

		public static void OnTempleLordDied(RelicTempleLord lord)
		{
			if (lord?.TemplePad == null)
				return;

			lock (GateStateLock)
			{
				if (TryGetTempleGateConfig(lord.TemplePad.StaticRealm, lord.TemplePad.PadType, out int[] doorIds, out string openMessage, out _))
					OpenDoors(doorIds, openMessage);
			}
		}

		public static void OnTempleLordRespawned(RelicTempleLord lord)
		{
			if (lord?.TemplePad == null)
				return;

			lock (GateStateLock)
			{
				if (!TryGetTempleGateConfig(lord.TemplePad.StaticRealm, lord.TemplePad.PadType, out int[] doorIds, out _, out string closeMessage))
					return;

				if (IsTempleLordDead(lord.TemplePad.StaticRealm, lord.TemplePad.PadType))
					return;

				if (!AreAllKeepsTakenByEnemy(lord.TemplePad.StaticRealm, lord.TemplePad.PadType))
					CloseDoors(doorIds, closeMessage);
			}
		}

		/// <summary>
		/// Gets the warmap relic-temple flame mask from the actual gate states.
		/// This deliberately does not recompute ownership: a dead temple lord
		/// can leave the gate open even when the keep chain would normally close it.
		/// </summary>
		public static ushort GetTempleFlameMask()
		{
			lock (GateStateLock)
			{
				ushort mask = 0;
				if (AreAllDoorsOpen(ALB_STRENGTH_DOORS)) mask |= 1 << 1; // Castle Excalibur
				if (AreAllDoorsOpen(ALB_POWER_DOORS))    mask |= 1 << 3; // Castle Myrddin
				if (AreAllDoorsOpen(MID_STRENGTH_DOORS))    mask |= 1 << 5; // Mjollner Faste
				if (AreAllDoorsOpen(MID_POWER_DOORS))    mask |= 1 << 7; // Grallarhorn Faste
				if (AreAllDoorsOpen(HIB_STRENGTH_DOORS)) mask |= 1 << 9; // Dun Lamfhota
				if (AreAllDoorsOpen(HIB_POWER_DOORS))    mask |= 1 << 11; // Dun Dagda
				return mask;
			}
		}

		// -----------------------------------------------------------------------
		// Private helpers
		// -----------------------------------------------------------------------

		private static bool AreAllDoorsOpen(int[] doorIds)
		{
			foreach (int id in doorIds)
			{
				GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
				if (door == null || door.State != eDoorState.Open)
					return false;
			}

			return true;
		}

		private static bool AreAllKeepsTakenByEnemy(eRealm realm, eRelicType relicType)
		{
			return AreAllKeepsTakenByEnemy(GameServer.KeepManager.GetFrontierKeeps(), realm, relicType);
		}

		private static bool AreAllKeepsTakenByEnemy(ICollection<AbstractGameKeep> frontierKeeps, eRealm realm, eRelicType relicType)
		{
			AbstractGameKeep.eKeepType[] sharedKeepTypes = relicType == eRelicType.Magic ? POWER_SHARED_KEEP_TYPES : STRENGTH_SHARED_KEEP_TYPES;
			foreach (AbstractGameKeep.eKeepType keepType in sharedKeepTypes)
			{
				if (!IsEnemyKeep(frontierKeeps, realm, keepType))
					return false;
			}

			AbstractGameKeep.eKeepType finalKeepType = relicType == eRelicType.Magic
				? POWER_FINAL_KEEP_TYPE
				: STRENGTH_FINAL_KEEP_TYPE;

			return IsEnemyKeep(frontierKeeps, realm, finalKeepType);
		}

		private static bool IsEnemyKeep(ICollection<AbstractGameKeep> frontierKeeps, eRealm realm, AbstractGameKeep.eKeepType keepType)
		{
			return IsEnemyKeep(ResolveKeep(frontierKeeps, realm, keepType));
		}

		private static bool IsEnemyKeep(AbstractGameKeep keep)
		{
			return keep != null && keep.Realm != eRealm.None && keep.Realm != keep.OriginalRealm;
		}

		public static AbstractGameKeep ResolveKeep(ICollection<AbstractGameKeep> frontierKeeps, eRealm realm, AbstractGameKeep.eKeepType keepType)
		{
			AbstractGameKeep resolvedKeep = null;

			foreach (AbstractGameKeep keep in frontierKeeps)
			{
				if (keep is not GameKeep || keep.OriginalRealm != realm || keep.KeepType != keepType)
					continue;

				if (resolvedKeep != null)
				{
					if (log.IsWarnEnabled)
						log.Warn($"Multiple frontier keeps match realm {realm} and keep type {keepType}: " +
							$"{resolvedKeep.Name} ({resolvedKeep.KeepID}) and {keep.Name} ({keep.KeepID})");
					return null;
				}

				resolvedKeep = keep;
			}

			if (resolvedKeep == null && log.IsWarnEnabled)
				log.Warn($"No frontier keep found for realm {realm} and keep type {keepType}");

			return resolvedKeep;
		}

		/// <summary>Sets door state to match keep ownership with no player broadcast.</summary>
		private static void SyncChain(eRealm templeRealm, eRelicType relicType, int[] doorIds)
		{
			lock (GateStateLock)
			{
				if (IsTempleLordDead(templeRealm, relicType))
				{
					foreach (int id in doorIds)
					{
						GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
						if (door != null && door.State != eDoorState.Open)
							door.OpenDoor();
					}
					return;
				}

				bool allEnemy = AreAllKeepsTakenByEnemy(templeRealm, relicType);
				eDoorState target = allEnemy ? eDoorState.Open : eDoorState.Closed;
				foreach (int id in doorIds)
				{
					GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
					if (door == null) continue;
					if      (target == eDoorState.Open   && door.State != eDoorState.Open)   door.OpenDoor();
					else if (target == eDoorState.Closed && door.State != eDoorState.Closed) door.CloseDoor();
				}
			}
		}

		private static void CheckKeepChain(eRealm templeRealm, eRelicType relicType, int[] doorIds, string openMessage, string closeMessage, ICollection<AbstractGameKeep> frontierKeeps)
		{
			if (IsTempleLordDead(templeRealm, relicType))
			{
				OpenDoors(doorIds, openMessage);
				return;
			}

			bool allKeepsTakenByEnemy = AreAllKeepsTakenByEnemy(frontierKeeps, templeRealm, relicType);

			if (allKeepsTakenByEnemy)
			{
				OpenDoors(doorIds, openMessage);
			}
			else
			{
				CloseDoors(doorIds, closeMessage);
			}
		}

		private static bool IsTempleLordDead(eRealm realm, eRelicType relicType)
		{
			GameRelicPad templePad = RelicMgr.GetTemplePad(realm, relicType);
			RelicTempleLord templeLord = templePad?.TempleLord;

			return templeLord != null && (!templeLord.IsAlive || templeLord.ObjectState != GameObject.eObjectState.Active);
		}

		private static bool TryGetTempleGateConfig(eRealm realm, eRelicType relicType, out int[] doorIds, out string openMessage, out string closeMessage)
		{
			doorIds = null;
			openMessage = null;
			closeMessage = null;

			switch (realm)
			{
				case eRealm.Albion:
					if (relicType == eRelicType.Magic)
					{
						doorIds = ALB_POWER_DOORS;
						openMessage = MSG_ALB_POWER_OPEN;
						closeMessage = MSG_ALB_POWER_CLOSE;
						return true;
					}

					if (relicType == eRelicType.Strength)
					{
						doorIds = ALB_STRENGTH_DOORS;
						openMessage = MSG_ALB_STRENGTH_OPEN;
						closeMessage = MSG_ALB_STRENGTH_CLOSE;
						return true;
					}
					break;
				case eRealm.Midgard:
					if (relicType == eRelicType.Magic)
					{
						doorIds = MID_POWER_DOORS;
						openMessage = MSG_MID_POWER_OPEN;
						closeMessage = MSG_MID_POWER_CLOSE;
						return true;
					}

					if (relicType == eRelicType.Strength)
					{
						doorIds = MID_STRENGTH_DOORS;
						openMessage = MSG_MID_STRENGTH_OPEN;
						closeMessage = MSG_MID_STRENGTH_CLOSE;
						return true;
					}
					break;
				case eRealm.Hibernia:
					if (relicType == eRelicType.Magic)
					{
						doorIds = HIB_POWER_DOORS;
						openMessage = MSG_HIB_POWER_OPEN;
						closeMessage = MSG_HIB_POWER_CLOSE;
						return true;
					}

					if (relicType == eRelicType.Strength)
					{
						doorIds = HIB_STRENGTH_DOORS;
						openMessage = MSG_HIB_STRENGTH_OPEN;
						closeMessage = MSG_HIB_STRENGTH_CLOSE;
						return true;
					}
					break;
			}

			return false;
		}

		private static void OpenDoors(int[] doorIds, string message)
		{
			bool anyOpened = false;

			foreach (int id in doorIds)
			{
				GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
				if (door != null && door.State != eDoorState.Open)
				{
					door.OpenDoor();
					anyOpened = true;
				}
			}

			if (anyOpened)
				BroadcastDoorMessage(message);
		}

		private static void CloseDoors(int[] doorIds, string message)
		{
			bool anyClosed = false;

			foreach (int id in doorIds)
			{
				GameRelicDoor door = DoorMgr.GetDoorByID(id) as GameRelicDoor;
				if (door != null && door.State != eDoorState.Closed)
				{
					door.CloseDoor();
					anyClosed = true;
				}
			}

			if (anyClosed)
				BroadcastDoorMessage(message);
		}

		private static void BroadcastDoorMessage(string message)
		{
			foreach (GamePlayer player in ClientService.Instance.GetPlayers())
			{
				player.Out.SendMessage(message, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}
		}
	}
}
