using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.Logging;

namespace DOL.GS
{
	/// <summary>
	/// DoorMgr is manager of all door regular door and keep door
	/// </summary>
	public sealed class DoorMgr
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		private static readonly Lock DbDoorLock = new();

		private static readonly ConcurrentDictionary<int, GameDoorBase> m_doors = new();
		private static readonly Dictionary<int, DbDoor> m_dbDoors = new();
		private static bool m_dbDoorsLoaded;

		public const string WANT_TO_ADD_DOORS = "WantToAddDoors";
		public const string WANT_TO_FIX_KEEP_DOORS = "WantToFixKeepDoors";

		/// <summary>
		/// this function load all door from DB
		/// </summary>
		public static bool Init()
		{
			// Init can also be called after startup (for example by /reload doors or
			// after a GM creates a door), so refresh the cold database snapshot here.
			List<DbDoor> dbdoors = GameServer.Database.SelectAllObjects<DbDoor>();
			lock (DbDoorLock)
			{
				foreach (DbDoor dbDoor in dbdoors)
				{
					if (!m_dbDoors.TryGetValue(dbDoor.InternalID, out DbDoor cachedDoor) || cachedDoor.IsDeleted)
						m_dbDoors[dbDoor.InternalID] = dbDoor;
				}

				m_dbDoorsLoaded = true;
			}

			foreach (DbDoor door in dbdoors)
			{
				if (!LoadDoor(door))
				{
					log.Error("Unable to load door id " + door.ObjectId + ", correct your database");
					// continue loading, no need to stop server for one bad door!
				}
			}
			return true;
		}

		/// <summary>
		/// Gets the database row for a door, creating an unpersisted row when necessary.
		/// The database is read once and subsequent lookups use the in-memory index.
		/// </summary>
		public static DbDoor GetOrCreateDbDoor(int internalID)
		{
			EnsureDbDoorsLoaded();

			lock (DbDoorLock)
			{
				if (m_dbDoors.TryGetValue(internalID, out DbDoor dbDoor) && !dbDoor.IsDeleted)
					return dbDoor;

				m_dbDoors.Remove(internalID);

				dbDoor = new DbDoor
				{
					InternalID = internalID
				};
				m_dbDoors.Add(internalID, dbDoor);
				return dbDoor;
			}
		}

		public static void RemoveDbDoor(int internalID)
		{
			lock (DbDoorLock)
				m_dbDoors.Remove(internalID);
		}

		private static void EnsureDbDoorsLoaded()
		{
			lock (DbDoorLock)
			{
				if (m_dbDoorsLoaded)
					return;

				foreach (DbDoor dbDoor in GameServer.Database.SelectAllObjects<DbDoor>())
				{
					if (m_dbDoors.TryAdd(dbDoor.InternalID, dbDoor))
						continue;

					if (log.IsWarnEnabled)
						log.Warn($"Duplicate DbDoor InternalID {dbDoor.InternalID}; keeping the first database row.");
				}

				m_dbDoorsLoaded = true;
			}
		}

		public static int SaveKeepDoors()
		{
			int count = 0;

			try
			{
				foreach (KeyValuePair<int, GameDoorBase> entry in m_doors)
				{
					GameDoorBase door = entry.Value;
					if (door.DbDoor != null &&
						door is GameKeepDoor keepDoor &&
						keepDoor.IsAttackableDoor)
					{
						keepDoor.SaveIntoDatabase();
						count++;
					}
				}
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error("Error saving keep doors.", e);
			}

			return count;
		}

		public static bool LoadDoor(DbDoor door)
		{
			if (GetDoorByID(door.InternalID) != null)
				return true;

			GameDoorBase mydoor = null;
			ushort zone = (ushort)(door.InternalID / 1000000);

			Zone currentZone = WorldMgr.GetZone(zone);
			if (currentZone == null) return false;

			// Check if this is a relic gate door — must be instantiated as GameRelicDoor.
			if (RelicGateMgr.RelicGateDoorIDs.Contains(door.InternalID))
			{
				mydoor = new GameRelicDoor();
				mydoor.LoadFromDatabase(door);
			}

			//check if the door is a keep door
			if (mydoor == null)
			{
				foreach (AbstractArea area in currentZone.GetAreasOfSpot(door.X, door.Y, door.Z))
				{
					if (area is KeepArea)
					{
						mydoor = new GameKeepDoor();
						mydoor.LoadFromDatabase(door);
						break;
					}
				}
			}

			//if the door is not a keep door, create a standard door
			if (mydoor == null)
			{
				mydoor = new GameDoor();
				mydoor.LoadFromDatabase(door);
			}

			//add to the list of doors
			if (mydoor != null)
			{
				RegisterDoor(mydoor);
			}

			return true;
		}

		public static void RegisterDoor(GameDoorBase door)
		{
			int doorID = door.DoorId;
			if (!m_doors.TryAdd(doorID, door))
			{
				if (m_doors.TryGetValue(doorID, out GameDoorBase existingDoor) && door != existingDoor && log.IsWarnEnabled)
					log.Warn($"A different door with ID {doorID} is already registered; keeping the existing door.");

				return;
			}

			// Track doors that can't be opened via interaction, so they can be treated as obstacles.
			if (!door.CanBeOpenedViaInteraction && !PathfindingProvider.Instance.RegisterDoor(door) && log.IsErrorEnabled)
			{
				log.Error($"Failed to register door in pathfinding provider, possible navmesh/object location mismatch " +
					$"(Id: {doorID}) " +
					$"(Name: {door.Name}) " +
					$"(Loc: {door.X},{door.Y},{door.Z}) " +
					$"(ZoneId: {door.CurrentZone?.ID}) " +
					$"(RegionId: {door.CurrentRegionID})");
			}
		}

		public static void UnregisterDoor(int doorID)
		{
			m_doors.TryRemove(doorID, out _);
		}

		/// <summary>
		/// This function get the door object by door index
		/// </summary>
		/// <returns>return the door with the index</returns>
		public static GameDoorBase GetDoorByID(int id)
		{
			return m_doors.TryGetValue(id, out GameDoorBase value) ? value : null;
		}
	}
}
