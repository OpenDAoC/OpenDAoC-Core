using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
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

		private const double ATTACKER_SIEGE_DAMAGE_MULTIPLIER = 2.0;
		private const double DEFENDER_SIEGE_DAMAGE_MULTIPLIER = 0.5;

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
			}

			return true;
		}

		[GameServerStoppedEvent]
		public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
		{
			Instance.Shutdown();
		}

		public void Shutdown()
		{
			lock (_lock)
			{
				_camps.Clear();
				_campsByRegion.Clear();
			}
		}

		// Registers camp in service (thread-safe)
		public void RegisterCamp(GameSupplyCamp camp)
		{
			lock (_lock)
			{
				if (_camps.TryGetValue(camp.CampID, out GameSupplyCamp existingCamp))
				{
					if (ReferenceEquals(existingCamp, camp))
						return;

					if (_campsByRegion.TryGetValue(existingCamp.CurrentRegionID, out List<GameSupplyCamp> existingRegionCamps))
					{
						existingRegionCamps.Remove(existingCamp);
						if (existingRegionCamps.Count == 0)
							_campsByRegion.Remove(existingCamp.CurrentRegionID);
					}
				}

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
					if (regionCamps.Count == 0)
						_campsByRegion.Remove(camp.CurrentRegionID);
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

		// Gets the camp linked to a keep, or null if none is linked
		public GameSupplyCamp GetCampLinkedToKeep(int keepID)
		{
			lock (_lock)
			{
				foreach (GameSupplyCamp camp in _camps.Values)
				{
					if (camp.LinkedKeepID == keepID)
						return camp;
				}

				return null;
			}
		}

		// Gets the siege damage multiplier a keep's linked camp grants to an attacking realm
		public double GetSiegeDamageMultiplier(AbstractGameKeep keep, eRealm attackerRealm)
		{
			if (keep == null)
				return 1.0;

			GameSupplyCamp camp = GetCampLinkedToKeep(keep.KeepID);

			if (camp == null || camp.Realm == eRealm.None)
				return 1.0;

			if (camp.Realm == attackerRealm)
				return ATTACKER_SIEGE_DAMAGE_MULTIPLIER;

			if (camp.Realm == keep.Realm)
				return DEFENDER_SIEGE_DAMAGE_MULTIPLIER;

			return 1.0;
		}

		// Gets all camps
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
			GameSupplyCamp nearest = null;
			long nearestDistanceSquared = long.MaxValue;

			for (int i = 0; i < camps.Count; i++)
			{
				GameSupplyCamp camp = camps[i];
				if (realm != eRealm.None && camp.Realm != realm)
					continue;

				long deltaX = (long)camp.X - x;
				long deltaY = (long)camp.Y - y;
				long distanceSquared = (deltaX * deltaX) + (deltaY * deltaY);

				if (distanceSquared < nearestDistanceSquared)
				{
					nearestDistanceSquared = distanceSquared;
					nearest = camp;
				}
			}

			return nearest;
		}

		// Event: Camp captured by realm
		public void OnCampCaptured(GameSupplyCamp camp, eRealm oldRealm, eRealm newRealm, GamePlayer capturer)
		{
			log.Info($"[{SupplyCampEvent.Captured}] {camp.CampName} (ID: {camp.CampID}) captured by {capturer?.Name ?? "Unknown"}: {oldRealm} -> {newRealm}");

			BroadcastToRegion(camp, $"{camp.CampName} has been captured by {GlobalConstants.RealmToName(newRealm)}!", eChatType.CT_Important);

			// Award frontier participation
			if (capturer is BTPlayer btPlayer)
				FrontierParticipationService.PlayerCapturesSupplyCamp(btPlayer);
		}

		// Event: Camp guard killed
		public void OnCampGuardKilled(GameSupplyCamp camp, GameSupplyCampGuard guard, GameObject killer)
		{
			log.Info($"[{SupplyCampEvent.GuardKilled}] Guard {guard.GuardIndex} killed at {camp.CampName} (ID: {camp.CampID}) by {killer?.Name ?? "Unknown"}");

			BroadcastToRegion(camp, $"A guard at {camp.CampName} has been slain!", eChatType.CT_System, camp.Realm);
		}

		// Event: Camp siege merchant killed
		public void OnCampMerchantKilled(GameSupplyCamp camp, GameObject killer)
		{
			log.Info($"[{SupplyCampEvent.MerchantKilled}] Siege merchant killed at {camp.CampName} (ID: {camp.CampID}) by {killer?.Name ?? "Unknown"}");

			BroadcastToRegion(camp, $"The siege merchant at {camp.CampName} has been slain!", eChatType.CT_System, camp.Realm);
		}

		// Broadcasts message to all players in camp's region
		private void BroadcastToRegion(GameSupplyCamp camp, string message, eChatType chatType, eRealm? realmFilter = null)
		{
			var region = WorldMgr.GetRegion(camp.CurrentRegionID);
			if (region == null)
				return;

			foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(region))
			{
				if (player == null || !player.IsAlive)
					continue;

				if (realmFilter.HasValue && player.Realm != realmFilter.Value)
					continue;

				player.Out.SendMessage(message, chatType, eChatLoc.CL_SystemWindow);
			}
		}
	}
}
