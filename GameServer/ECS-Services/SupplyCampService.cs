using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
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

		private readonly Dictionary<int, GameSupplyCamp> _camps = new();
		private readonly Dictionary<ushort, List<GameSupplyCamp>> _campsByRegion = new();
		private readonly Lock _lock = new();

		private long _lastGenerationTick;
		private const long GENERATION_TICK_INTERVAL_MS = 5 * 60 * 1000; // 5 minutes
		private const int GENERATION_BATCH_SIZE = 4;
		private SupplyGenerationState _generationState;

		// Frontier region IDs per realm
		private const int AlbionFrontierRegion = 239;
		private const int MidgardFrontierRegion = 240;
		private const int HiberniaFrontierRegion = 241;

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

		// Event: Camp captured by realm
		public void OnCampCaptured(GameSupplyCamp camp, eRealm oldRealm, eRealm newRealm, GamePlayer capturer)
		{
			log.Info($"[{SupplyCampEvent.Captured}] {camp.CampName} (ID: {camp.CampID}) captured by {capturer?.Name ?? "Unknown"}: {oldRealm} -> {newRealm}");

			BroadcastToRegion(camp, $"{camp.CampName} has been captured by {GlobalConstants.RealmToName(newRealm)}!", eChatType.CT_Important);

			// Award frontier participation
			if (capturer is BTPlayer btPlayer)
				FrontierParticipationService.PlayerCapturesSupplyCamp(btPlayer);
		}

		// Event: Camp upgraded to new tier
		public void OnCampUpgraded(GameSupplyCamp camp, byte oldTier, byte newTier)
		{
			log.Info($"[{SupplyCampEvent.Upgraded}] {camp.CampName} (ID: {camp.CampID}) upgraded: Tier {oldTier} -> Tier {newTier}");

			string tierName = newTier switch
			{
				1 => "Light Fortification",
				2 => "Medium Fortification",
				3 => "Heavy Fortification",
				_ => $"Tier {newTier}"
			};

			BroadcastToRegion(camp, $"{camp.CampName} upgraded to {tierName}!", eChatType.CT_Important, camp.Realm);
		}

		// Event: Camp guard killed
		public void OnCampGuardKilled(GameSupplyCamp camp, GameSupplyCampGuard guard, GameObject killer)
		{
			log.Info($"[{SupplyCampEvent.GuardKilled}] Guard {guard.GuardIndex} killed at {camp.CampName} (ID: {camp.CampID}) by {killer?.Name ?? "Unknown"}");

			BroadcastToRegion(camp, $"A guard at {camp.CampName} has been slain!", eChatType.CT_System, camp.Realm);
		}

		// Event: Supplies withdrawn from camp
		public void OnSupplyWithdrawn(GameSupplyCamp camp, GamePlayer player, int amount)
		{
			log.Debug($"[{SupplyCampEvent.SupplyWithdrawn}] {player.Name} withdrew {amount} supplies from {camp.CampName} (ID: {camp.CampID})");
		}

		// Event: Supplies contributed toward upgrade
		public void OnSupplyContributed(GameSupplyCamp camp, GamePlayer player, int amount, int progress, int cost)
		{
			log.Debug($"[{SupplyCampEvent.SupplyContributed}] {player.Name} contributed {amount} supplies to {camp.CampName} (ID: {camp.CampID}) - Progress: {progress}/{cost}");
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

		// Service tick for supply generation
		public override void Tick()
		{
			long currentTime = GameLoop.GameLoopTime;

			if (_generationState != null)
			{
				ProcessSupplyGenerationBatch(_generationState);
				return;
			}

			if (_lastGenerationTick + GENERATION_TICK_INTERVAL_MS <= currentTime)
			{
				_lastGenerationTick = currentTime;

				try
				{
					StartSupplyGeneration();
					if (_generationState != null)
						ProcessSupplyGenerationBatch(_generationState);
				}
				catch (Exception ex)
				{
					_generationState = null;
					log.Error($"[SUPPLY GENERATION] Error starting generation: {ex}");
				}
			}
		}

		private void StartSupplyGeneration()
		{
			List<GameSupplyCamp> camps = GetAllCamps();
			ICollection<AbstractGameKeep> keepCollection = GameServer.KeepManager.GetAllKeeps();
			List<AbstractGameKeep> keeps = new(keepCollection.Count);

			foreach (AbstractGameKeep keep in keepCollection)
				keeps.Add(keep);

			int albionCamps = 0;
			int midgardCamps = 0;
			int hiberniaCamps = 0;

			foreach (GameSupplyCamp camp in camps)
			{
				if (camp.Realm == eRealm.Albion && camp.CurrentRegionID == AlbionFrontierRegion)
					albionCamps++;
				else if (camp.Realm == eRealm.Midgard && camp.CurrentRegionID == MidgardFrontierRegion)
					midgardCamps++;
				else if (camp.Realm == eRealm.Hibernia && camp.CurrentRegionID == HiberniaFrontierRegion)
					hiberniaCamps++;
			}

			_generationState = new SupplyGenerationState(
				camps,
				keeps,
				CalculateHomeKeepBonuses(keeps),
				albionCamps,
				midgardCamps,
				hiberniaCamps);

			log.Info($"[SUPPLY GENERATION] Processing {camps.Count} supply camps and {keeps.Count} keeps in batches of {GENERATION_BATCH_SIZE}...");
		}

		private void ProcessSupplyGenerationBatch(SupplyGenerationState state)
		{
			try
			{
				if (state.CampIndex < state.Camps.Count)
				{
					int endIndex = Math.Min(state.CampIndex + GENERATION_BATCH_SIZE, state.Camps.Count);

					for (int i = state.CampIndex; i < endIndex; i++)
						state.TotalGenerated += GenerateSuppliesForCamp(state.Camps[i], state.KeepBonuses);

					state.CampIndex = endIndex;
					return;
				}

				if (!state.CampsCompleted)
				{
					state.CampsCompleted = true;
					log.Info($"[SUPPLY GENERATION] Camp generation complete: {state.TotalGenerated} supplies generated across {state.Camps.Count} camps");
				}

				if (state.KeepIndex < state.Keeps.Count)
				{
					int endIndex = Math.Min(state.KeepIndex + GENERATION_BATCH_SIZE, state.Keeps.Count);

					for (int i = state.KeepIndex; i < endIndex; i++)
						AddKeepGeneration(state.Keeps[i], state);

					state.KeepIndex = endIndex;
					return;
				}

				if (!state.ThidrankiCompleted)
				{
					state.ThidrankiCompleted = true;
					ProcessThidrankiKeepSupplyGeneration(state.KeepBonuses);
					return;
				}

				if (state.AlbionCamps > 0 || state.MidgardCamps > 0 || state.HiberniaCamps > 0)
					log.Info($"[KEEP SUPPLY GEN] Alb: {state.AlbionCamps}, Mid: {state.MidgardCamps}, Hib: {state.HiberniaCamps} camps -> supplies added to frontier keeps");

				log.Info($"[SUPPLY GENERATION] Tick complete: {state.TotalGenerated} supplies generated across {state.Camps.Count} camps");
				_generationState = null;
			}
			catch (Exception ex)
			{
				_generationState = null;
				log.Error($"[SUPPLY GENERATION] Error in generation batch: {ex}");
			}
		}

		private void AddKeepGeneration(AbstractGameKeep keep, SupplyGenerationState state)
		{
			int suppliesPerTick = 0;

			if (keep.Realm == eRealm.Albion && keep.CurrentRegion.ID == AlbionFrontierRegion)
				suppliesPerTick = state.AlbionCamps;
			else if (keep.Realm == eRealm.Midgard && keep.CurrentRegion.ID == MidgardFrontierRegion)
				suppliesPerTick = state.MidgardCamps;
			else if (keep.Realm == eRealm.Hibernia && keep.CurrentRegion.ID == HiberniaFrontierRegion)
				suppliesPerTick = state.HiberniaCamps;

			if (suppliesPerTick > 0)
				KeepSupplyStorage.AddSupplies(keep, suppliesPerTick);
		}

		private sealed class SupplyGenerationState
		{
			public readonly List<GameSupplyCamp> Camps;
			public readonly List<AbstractGameKeep> Keeps;
			public readonly Dictionary<eRealm, float> KeepBonuses;
			public readonly int AlbionCamps;
			public readonly int MidgardCamps;
			public readonly int HiberniaCamps;
			public int CampIndex;
			public int KeepIndex;
			public int TotalGenerated;
			public bool CampsCompleted;
			public bool ThidrankiCompleted;

			public SupplyGenerationState(
				List<GameSupplyCamp> camps,
				List<AbstractGameKeep> keeps,
				Dictionary<eRealm, float> keepBonuses,
				int albionCamps,
				int midgardCamps,
				int hiberniaCamps)
			{
				Camps = camps;
				Keeps = keeps;
				KeepBonuses = keepBonuses;
				AlbionCamps = albionCamps;
				MidgardCamps = midgardCamps;
				HiberniaCamps = hiberniaCamps;
			}
		}

		// Generates supplies for Thidranki keep - equivalent to 3 supply camps with home realm keep bonus
		private void ProcessThidrankiKeepSupplyGeneration(Dictionary<eRealm, float> keepBonuses)
		{
			try
			{
				var thidrankiKeep = GameServer.KeepManager.ThidrankiCK;
				if (thidrankiKeep == null)
					return;

				// Base generation rate: 3x the supply camp rate (equivalent to 3 supply camps)
				int baseAmount = ServerProperties.Properties.SUPPLY_CAMP_SUPPLIES_PER_TICK * 3;

				// Apply home realm keep bonus from cached values
				float bonus = keepBonuses.GetValueOrDefault(thidrankiKeep.Realm, 1.0f);
				int actualAmount = (int)(baseAmount * bonus);

				if (actualAmount > 0)
				{
					KeepSupplyStorage.AddSupplies(thidrankiKeep, actualAmount);
					log.Info($"[THIDRANKI SUPPLY GEN] {thidrankiKeep.Name} ({thidrankiKeep.Realm}): +{actualAmount} supplies (base: {baseAmount}, bonus: {bonus:F2}x)");
				}
			}
			catch (Exception ex)
			{
				log.Error($"[THIDRANKI SUPPLY GENERATION] Error: {ex}");
			}
		}

		// Generates supplies for a single camp
		private int GenerateSuppliesForCamp(GameSupplyCamp camp, Dictionary<eRealm, float> keepBonuses)
		{
			int baseAmount = ServerProperties.Properties.SUPPLY_CAMP_SUPPLIES_PER_TICK;
			float bonus = keepBonuses.GetValueOrDefault(camp.Realm, 1.0f);
			int actualAmount = (int)(baseAmount * bonus);

			camp.GenerateSupplies(actualAmount);

			log.Info($"[SUPPLY GEN] {camp.CampName} ({camp.Realm}): +{actualAmount} supplies (now {camp.CurrentSupplies}/{camp.SupplyCapacity})");
			return actualAmount;
		}

		// Calculates home keep bonuses for all realms (single pass through keeps)
		private Dictionary<eRealm, float> CalculateHomeKeepBonuses(IEnumerable<AbstractGameKeep> allKeeps)
		{
			var keepCounts = new Dictionary<eRealm, int>
			{
				{ eRealm.Albion, 0 },
				{ eRealm.Midgard, 0 },
				{ eRealm.Hibernia, 0 }
			};

			foreach (var keep in allKeeps)
			{
				if (keep.Realm == eRealm.Albion && keep.CurrentRegion.ID == AlbionFrontierRegion)
					keepCounts[eRealm.Albion]++;
				else if (keep.Realm == eRealm.Midgard && keep.CurrentRegion.ID == MidgardFrontierRegion)
					keepCounts[eRealm.Midgard]++;
				else if (keep.Realm == eRealm.Hibernia && keep.CurrentRegion.ID == HiberniaFrontierRegion)
					keepCounts[eRealm.Hibernia]++;
			}

			// Calculate bonuses: 1.0 base + 3% per owned home frontier keep
			return new Dictionary<eRealm, float>
			{
				{ eRealm.Albion, 1.0f + (keepCounts[eRealm.Albion] * 0.03f) },
				{ eRealm.Midgard, 1.0f + (keepCounts[eRealm.Midgard] * 0.03f) },
				{ eRealm.Hibernia, 1.0f + (keepCounts[eRealm.Hibernia] * 0.03f) },
				{ eRealm.None, 1.0f }
			};
		}
	}
}
