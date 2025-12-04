using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS
{
	/// <summary>
	/// Service managing all supply camps in the game world
	/// </summary>
	public sealed class SupplyCampService : GameServiceBase
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public static SupplyCampService Instance { get; }

		static SupplyCampService()
		{
			Instance = new SupplyCampService();
		}

		private readonly Dictionary<int, GameSupplyCamp> _camps = new();
		private readonly Dictionary<ushort, List<GameSupplyCamp>> _campsByRegion = new();
		private readonly Lock _lock = new();

		private SupplyCampService()
		{
		}

		// Loads all camps from database and adds to world
		public bool Load()
		{
			lock (_lock)
			{
				_camps.Clear();
				_campsByRegion.Clear();

				var dbCamps = GameServer.Database.SelectAllObjects<DbSupplyCamp>();

				foreach (var dbCamp in dbCamps)
				{
					try
					{
						var camp = new GameSupplyCamp();
						camp.LoadFromDatabase(dbCamp);
						camp.AddToWorld();

						RegisterCamp(camp);
					}
					catch (Exception ex)
					{
						log.Error($"Error loading supply camp {dbCamp.CampID}: {ex}");
					}
				}

				log.Info($"Loaded {_camps.Count} supply camps");
				return true;
			}
		}

		// Registers camp in service (thread-safe)
		public void RegisterCamp(GameSupplyCamp camp)
		{
			lock (_lock)
			{
				_camps[camp.CampID] = camp;

				if (!_campsByRegion.ContainsKey(camp.CurrentRegionID))
					_campsByRegion[camp.CurrentRegionID] = new List<GameSupplyCamp>();

				_campsByRegion[camp.CurrentRegionID].Add(camp);
			}
		}

		// Unregisters camp from service (thread-safe)
		public void UnregisterCamp(GameSupplyCamp camp)
		{
			lock (_lock)
			{
				_camps.Remove(camp.CampID);

				if (_campsByRegion.TryGetValue(camp.CurrentRegionID, out var regionCamps))
				{
					regionCamps.Remove(camp);
				}
			}
		}

		// Gets camp by ID
		public GameSupplyCamp GetCamp(int campID)
		{
			lock (_lock)
			{
				_camps.TryGetValue(campID, out var camp);
				return camp;
			}
		}

		// Gets all camps in a region
		public List<GameSupplyCamp> GetCampsByRegion(ushort region)
		{
			lock (_lock)
			{
				if (_campsByRegion.TryGetValue(region, out var camps))
					return new List<GameSupplyCamp>(camps);

				return new List<GameSupplyCamp>();
			}
		}

		// Gets all camps (for generation service)
		public List<GameSupplyCamp> GetAllCamps()
		{
			lock (_lock)
			{
				return new List<GameSupplyCamp>(_camps.Values);
			}
		}

		// Gets nearest camp to coordinates, optionally filtered by realm
		public GameSupplyCamp GetNearestCamp(int x, int y, ushort region, eRealm realm = eRealm.None)
		{
			var camps = GetCampsByRegion(region);

			if (realm != eRealm.None)
				camps = camps.Where(c => c.Realm == realm).ToList();

			if (camps.Count == 0)
				return null;

			return camps.OrderBy(c =>
				Math.Sqrt(Math.Pow(c.X - x, 2) + Math.Pow(c.Y - y, 2))
			).FirstOrDefault();
		}
	}
}