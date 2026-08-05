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

		private readonly Dictionary<int, GameSupplyCamp> _camps = new();
		private readonly Dictionary<ushort, List<GameSupplyCamp>> _campsByRegion = new();
		private readonly Lock _lock = new();

		private long _lastGenerationTick;
		private const long DEFAULT_GENERATION_TICK_INTERVAL_MS = 5 * 60 * 1000; // 5 minutes
		private const int GENERATION_BATCH_SIZE = 4;
		private SupplyGenerationState _generationState;

		private const int PERSISTENCE_INTERVAL_MS = 5000;
		private const int MAX_PERSISTENCE_RETRY_INTERVAL_MS = 60 * 1000;
		private readonly object _persistenceLock = new();
		private readonly Dictionary<int, PendingCampPersistence> _pendingCampPersistence = new();
		private readonly Dictionary<int, CampPersistenceSnapshot> _persistedCampSnapshots = new();
		private readonly HashSet<int> _registeredCampIDs = new();
		private readonly Dictionary<int, PendingKeepStoragePersistence> _pendingKeepStoragePersistence = new();
		private readonly ManualResetEventSlim _persistenceIdle = new(true);
		private Timer _persistenceTimer;
		private int _persistenceFlushInProgress;
		private int _persistenceStopping;
		private int _persistenceRetryDelayMs = PERSISTENCE_INTERVAL_MS;
		private long _persistenceRetryNotBefore;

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
			if (!ResetPersistenceStateForLoad())
				return false;

			KeepSupplyStorage.Reset();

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

			KeepSupplyStorage.Initialize();
			StartPersistenceWorker();
			return true;
		}

		private void StartPersistenceWorker()
		{
			lock (_persistenceLock)
			{
                if (_persistenceTimer != null)
                    return;

				_persistenceStopping = 0;
				_persistenceRetryDelayMs = PERSISTENCE_INTERVAL_MS;
				_persistenceRetryNotBefore = 0;
				_persistenceTimer = new Timer(FlushPendingPersistenceTimer, null, PERSISTENCE_INTERVAL_MS, PERSISTENCE_INTERVAL_MS);
			}
		}

		private bool ResetPersistenceStateForLoad()
		{
			Shutdown();
			bool hasUnsavedState;

			lock (_persistenceLock)
			{
				hasUnsavedState = _pendingCampPersistence.Count > 0 || _pendingKeepStoragePersistence.Count > 0;
				if (hasUnsavedState)
				{
					log.Error("[SUPPLY PERSISTENCE] Cannot reload supply service while dirty state remains unsaved");
					_persistenceStopping = 0;
				}
				else
				{
					_pendingCampPersistence.Clear();
					_persistedCampSnapshots.Clear();
					_registeredCampIDs.Clear();
					_pendingKeepStoragePersistence.Clear();
					_persistenceRetryDelayMs = PERSISTENCE_INTERVAL_MS;
					_persistenceRetryNotBefore = 0;
					_persistenceStopping = 0;
				}
			}

			if (hasUnsavedState)
			{
				StartPersistenceWorker();
				return false;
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
            lock (_persistenceLock)
            {
                if (_persistenceStopping == 1)
                    return;

                _persistenceStopping = 1;
            }

            Timer timer = Interlocked.Exchange(ref _persistenceTimer, null);
            timer?.Change(Timeout.Infinite, Timeout.Infinite);
			timer?.Dispose();

			_persistenceIdle.Wait();
			FlushPendingPersistence();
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

			SetCampPersistenceBaseline(camp);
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

			lock (_persistenceLock)
			{
				_registeredCampIDs.Remove(camp.CampID);
				if (!_pendingCampPersistence.ContainsKey(camp.CampID))
					_persistedCampSnapshots.Remove(camp.CampID);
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

		internal void QueueCampPersistence(GameSupplyCamp camp)
		{
			if (camp == null)
				return;

			CampPersistenceSnapshot snapshot = CreateCampSnapshot(camp);

			lock (_persistenceLock)
			{
				if (_pendingCampPersistence.TryGetValue(snapshot.CampID, out PendingCampPersistence pendingCamp))
				{
					pendingCamp.Snapshot = snapshot;
				}
				else
				{
					if (!_persistedCampSnapshots.TryGetValue(snapshot.CampID, out CampPersistenceSnapshot baseline))
						baseline = snapshot;

					_pendingCampPersistence[snapshot.CampID] = new PendingCampPersistence(baseline, snapshot);
				}
			}
		}

		internal void QueueKeepStoragePersistence(int keepID, int currentSupplies, int persistedSupplies, bool isNew)
		{
			KeepStoragePersistenceSnapshot snapshot = new(keepID, currentSupplies, persistedSupplies, isNew);

			lock (_persistenceLock)
			{
				_pendingKeepStoragePersistence[keepID] = new PendingKeepStoragePersistence(snapshot);
			}
		}

		private void SetCampPersistenceBaseline(GameSupplyCamp camp)
		{
			CampPersistenceSnapshot snapshot = CreateCampSnapshot(camp);

			lock (_persistenceLock)
			{
				_persistedCampSnapshots[snapshot.CampID] = snapshot;
				_registeredCampIDs.Add(snapshot.CampID);
			}
		}

		private static CampPersistenceSnapshot CreateCampSnapshot(GameSupplyCamp camp)
		{
			return new CampPersistenceSnapshot(
				camp.CampID,
				camp.CampName,
				camp.CurrentRegionID,
				camp.X,
				camp.Y,
				camp.Z,
				camp.Heading,
				camp.Model,
				camp.Realm,
				camp.OriginalRealm,
				SerializeSlots(camp.GuardSlots),
				camp.TotalGuardsUnlocked,
				camp.SupplyCapacity,
				camp.SupplyGenerationRate,
				camp.CurrentSupplies,
				camp.CaptureRadius,
				camp.LastCaptureTime);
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

			if (_lastGenerationTick + GetGenerationTickIntervalMs() <= currentTime)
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

			Dictionary<(eRealm, ushort), int> campCounts = new();

			foreach (GameSupplyCamp camp in camps)
			{
				if (camp.Realm == eRealm.None || !IsFrontierRegion(camp.CurrentRegionID))
					continue;

				(eRealm, ushort) key = (camp.Realm, camp.CurrentRegionID);
				campCounts.TryGetValue(key, out int count);
				campCounts[key] = count + 1;
			}

			_generationState = new SupplyGenerationState(
				camps,
				keeps,
				CalculateHomeKeepBonuses(keeps),
				campCounts);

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

				if (state.CampCounts.Count > 0)
				{
					List<string> campCountsByRealm = new(state.CampCounts.Count);

					foreach (KeyValuePair<(eRealm, ushort), int> entry in state.CampCounts)
						campCountsByRealm.Add($"{entry.Key.Item1} in region {entry.Key.Item2}: {entry.Value}");

					log.Info($"[KEEP SUPPLY GEN] {string.Join(", ", campCountsByRealm)} camps -> supplies added to keeps in the same region");
				}

				log.Info($"[SUPPLY GENERATION] Tick complete: {state.TotalGenerated} supplies generated across {state.Camps.Count} camps");
				_generationState = null;
			}
			catch (Exception ex)
			{
				_generationState = null;
				log.Error($"[SUPPLY GENERATION] Error in generation batch: {ex}");
			}
		}

        private void FlushPendingPersistenceTimer(object state)
        {
            lock (_persistenceLock)
            {
                if (_persistenceStopping != 0 || _persistenceFlushInProgress != 0 ||
                    _persistenceRetryNotBefore > Environment.TickCount64)
                    return;

                _persistenceFlushInProgress = 1;
                _persistenceIdle.Reset();
            }

            bool success = false;
            try
            {
                success = FlushPendingPersistence();
            }
            catch (Exception ex)
            {
                log.Error("[SUPPLY PERSISTENCE] Unexpected persistence worker error", ex);
            }
            finally
            {
                lock (_persistenceLock)
                {
                    if (success)
                    {
                        _persistenceRetryDelayMs = PERSISTENCE_INTERVAL_MS;
                        _persistenceRetryNotBefore = 0;
                    }
                    else
                    {
                        _persistenceRetryNotBefore = Environment.TickCount64 + _persistenceRetryDelayMs;
                        _persistenceRetryDelayMs = Math.Min(
                            _persistenceRetryDelayMs * 2,
                            MAX_PERSISTENCE_RETRY_INTERVAL_MS);
                    }

                    _persistenceFlushInProgress = 0;
                    _persistenceIdle.Set();
                }
            }
        }

		private bool FlushPendingPersistence()
		{
			List<PendingCampPersistence> camps;
			List<PendingKeepStoragePersistence> keepStorages;

			lock (_persistenceLock)
			{
				camps = new List<PendingCampPersistence>(_pendingCampPersistence.Values);
				keepStorages = new List<PendingKeepStoragePersistence>(_pendingKeepStoragePersistence.Values);
				_pendingCampPersistence.Clear();
				_pendingKeepStoragePersistence.Clear();
			}

			if (camps.Count == 0 && keepStorages.Count == 0)
				return true;

			bool success = true;
			if (camps.Count > 0)
				success &= PersistCampBatch(camps);

			if (keepStorages.Count > 0)
				success &= PersistKeepStorageBatch(keepStorages);

			return success;
		}

		private bool PersistCampBatch(List<PendingCampPersistence> pendingCamps)
		{
			List<DbSupplyCamp> dbCamps = new(pendingCamps.Count);
			foreach (PendingCampPersistence pendingCamp in pendingCamps)
				dbCamps.Add(CreateCampUpdate(pendingCamp.Baseline, pendingCamp.Snapshot));

			try
			{
				if (!GameServer.Database.SaveObject(dbCamps))
				{
					log.Warn($"[SUPPLY PERSISTENCE] Camp batch save failed for {dbCamps.Count} camps");
					foreach (PendingCampPersistence pendingCamp in pendingCamps)
						RequeueCampPersistenceIfUnchanged(pendingCamp);
					return false;
				}

				foreach (PendingCampPersistence pendingCamp in pendingCamps)
					MarkCampPersisted(pendingCamp);

				if (log.IsDebugEnabled)
					log.DebugFormat("[SUPPLY PERSISTENCE] Saved {0} supply camps in one batch", dbCamps.Count);

				return true;
			}
			catch (Exception ex)
			{
				log.Error($"[SUPPLY PERSISTENCE] Failed to save camp batch of {dbCamps.Count}", ex);
				foreach (PendingCampPersistence pendingCamp in pendingCamps)
					RequeueCampPersistenceIfUnchanged(pendingCamp);
				return false;
			}
		}

		private bool PersistKeepStorageBatch(List<PendingKeepStoragePersistence> pendingStorages)
		{
			List<PendingKeepStoragePersistence> newStorages = new();
			List<PendingKeepStoragePersistence> existingStorages = new();

			foreach (PendingKeepStoragePersistence pendingStorage in pendingStorages)
			{
				if (pendingStorage.Snapshot.IsNew)
					newStorages.Add(pendingStorage);
				else
					existingStorages.Add(pendingStorage);
			}

			bool success = true;

			if (newStorages.Count > 0)
			{
				List<DbKeepSupplyStorage> dbStorages = new(newStorages.Count);
				foreach (PendingKeepStoragePersistence pendingStorage in newStorages)
					dbStorages.Add(CreateKeepStorageInsert(pendingStorage.Snapshot));

				try
				{
					if (!GameServer.Database.AddObject(dbStorages))
					{
						log.Warn($"[SUPPLY PERSISTENCE] Keep storage batch insert failed for {dbStorages.Count} rows");
						foreach (PendingKeepStoragePersistence pendingStorage in newStorages)
							RequeueKeepStoragePersistenceIfUnchanged(pendingStorage);
						success = false;
					}
					else
					{
						foreach (PendingKeepStoragePersistence pendingStorage in newStorages)
							MarkKeepStoragePersisted(pendingStorage.Snapshot);
					}
				}
				catch (Exception ex)
				{
					log.Error($"[SUPPLY PERSISTENCE] Failed to insert keep storage batch of {dbStorages.Count}", ex);
					foreach (PendingKeepStoragePersistence pendingStorage in newStorages)
						RequeueKeepStoragePersistenceIfUnchanged(pendingStorage);
					success = false;
				}
			}

			if (existingStorages.Count == 0)
				return success;

			List<DbKeepSupplyStorage> existingDbStorages = new(existingStorages.Count);
			foreach (PendingKeepStoragePersistence pendingStorage in existingStorages)
				existingDbStorages.Add(CreateKeepStorageUpdate(pendingStorage.Snapshot));

			try
			{
				if (!GameServer.Database.SaveObject(existingDbStorages))
				{
					log.Warn($"[SUPPLY PERSISTENCE] Keep storage batch save failed for {existingDbStorages.Count} rows");
					foreach (PendingKeepStoragePersistence pendingStorage in existingStorages)
						RequeueKeepStoragePersistenceIfUnchanged(pendingStorage);
					return false;
				}

				foreach (PendingKeepStoragePersistence pendingStorage in existingStorages)
					MarkKeepStoragePersisted(pendingStorage.Snapshot);
			}
			catch (Exception ex)
			{
				log.Error($"[SUPPLY PERSISTENCE] Failed to save keep storage batch of {existingDbStorages.Count}", ex);
				foreach (PendingKeepStoragePersistence pendingStorage in existingStorages)
					RequeueKeepStoragePersistenceIfUnchanged(pendingStorage);
				return false;
			}

			return success;
		}

		private void RequeueCampPersistenceIfUnchanged(PendingCampPersistence pendingCamp)
		{
			lock (_persistenceLock)
			{
				if (!_pendingCampPersistence.ContainsKey(pendingCamp.Snapshot.CampID))
					_pendingCampPersistence[pendingCamp.Snapshot.CampID] = pendingCamp;
			}
		}

		private void RequeueKeepStoragePersistenceIfUnchanged(PendingKeepStoragePersistence pendingStorage)
		{
			lock (_persistenceLock)
			{
				if (!_pendingKeepStoragePersistence.ContainsKey(pendingStorage.Snapshot.KeepID))
					_pendingKeepStoragePersistence[pendingStorage.Snapshot.KeepID] = pendingStorage;
			}
		}

		private void MarkCampPersisted(PendingCampPersistence pendingCamp)
		{
			lock (_persistenceLock)
			{
				if (_registeredCampIDs.Contains(pendingCamp.Snapshot.CampID))
					_persistedCampSnapshots[pendingCamp.Snapshot.CampID] = pendingCamp.Snapshot;
				else
					_persistedCampSnapshots.Remove(pendingCamp.Snapshot.CampID);

				if (_pendingCampPersistence.TryGetValue(pendingCamp.Snapshot.CampID, out PendingCampPersistence newerPendingCamp))
					newerPendingCamp.Baseline = pendingCamp.Snapshot;
			}
		}

		private void MarkKeepStoragePersisted(KeepStoragePersistenceSnapshot snapshot)
		{
			KeepSupplyStorage.MarkPersisted(snapshot.KeepID, snapshot.CurrentSupplies);

			lock (_persistenceLock)
			{
				if (_pendingKeepStoragePersistence.TryGetValue(snapshot.KeepID, out PendingKeepStoragePersistence pendingStorage))
				{
					pendingStorage.Snapshot.IsNew = false;
					pendingStorage.Snapshot.PersistedSupplies = snapshot.CurrentSupplies;
				}
			}
		}

		private static DbSupplyCamp CreateCampUpdate(CampPersistenceSnapshot baseline, CampPersistenceSnapshot snapshot)
		{
			DbSupplyCamp dbCamp = new() { CampID = baseline.CampID };
			dbCamp.Name = baseline.Name;
			dbCamp.Region = baseline.Region;
			dbCamp.X = baseline.X;
			dbCamp.Y = baseline.Y;
			dbCamp.Z = baseline.Z;
			dbCamp.Heading = baseline.Heading;
			dbCamp.Model = baseline.Model;
			dbCamp.Realm = (byte)baseline.Realm;
			dbCamp.OriginalRealm = (byte)baseline.OriginalRealm;
			dbCamp.GuardSlots = baseline.GuardSlots;
			dbCamp.TotalGuardsUnlocked = baseline.TotalGuardsUnlocked;
			dbCamp.SupplyCapacity = baseline.SupplyCapacity;
			dbCamp.SupplyGenerationRate = baseline.SupplyGenerationRate;
			dbCamp.CurrentSupplies = baseline.CurrentSupplies;
			dbCamp.CaptureRadius = baseline.CaptureRadius;
			dbCamp.LastCaptureTime = baseline.LastCaptureTime;
			dbCamp.TakeSnapshot();

			if (baseline.Name != snapshot.Name)
				dbCamp.Name = snapshot.Name;
			if (baseline.Region != snapshot.Region)
				dbCamp.Region = snapshot.Region;
			if (baseline.X != snapshot.X)
				dbCamp.X = snapshot.X;
			if (baseline.Y != snapshot.Y)
				dbCamp.Y = snapshot.Y;
			if (baseline.Z != snapshot.Z)
				dbCamp.Z = snapshot.Z;
			if (baseline.Heading != snapshot.Heading)
				dbCamp.Heading = snapshot.Heading;
			if (baseline.Model != snapshot.Model)
				dbCamp.Model = snapshot.Model;
			if (baseline.Realm != snapshot.Realm)
				dbCamp.Realm = (byte)snapshot.Realm;
			if (baseline.OriginalRealm != snapshot.OriginalRealm)
				dbCamp.OriginalRealm = (byte)snapshot.OriginalRealm;
			if (baseline.GuardSlots != snapshot.GuardSlots)
				dbCamp.GuardSlots = snapshot.GuardSlots;
			if (baseline.TotalGuardsUnlocked != snapshot.TotalGuardsUnlocked)
				dbCamp.TotalGuardsUnlocked = snapshot.TotalGuardsUnlocked;
			if (baseline.SupplyCapacity != snapshot.SupplyCapacity)
				dbCamp.SupplyCapacity = snapshot.SupplyCapacity;
			if (baseline.SupplyGenerationRate != snapshot.SupplyGenerationRate)
				dbCamp.SupplyGenerationRate = snapshot.SupplyGenerationRate;
			if (baseline.CurrentSupplies != snapshot.CurrentSupplies)
				dbCamp.CurrentSupplies = snapshot.CurrentSupplies;
			if (baseline.CaptureRadius != snapshot.CaptureRadius)
				dbCamp.CaptureRadius = snapshot.CaptureRadius;
			if (baseline.LastCaptureTime != snapshot.LastCaptureTime)
				dbCamp.LastCaptureTime = snapshot.LastCaptureTime;

			dbCamp.IsPersisted = true;

			return dbCamp;
		}

		private static DbKeepSupplyStorage CreateKeepStorageInsert(KeepStoragePersistenceSnapshot snapshot)
		{
			return new DbKeepSupplyStorage
			{
				KeepID = snapshot.KeepID,
				CurrentSupplies = snapshot.CurrentSupplies
			};
		}

		private static DbKeepSupplyStorage CreateKeepStorageUpdate(KeepStoragePersistenceSnapshot snapshot)
		{
			DbKeepSupplyStorage dbStorage = new() { KeepID = snapshot.KeepID };
			dbStorage.CurrentSupplies = snapshot.PersistedSupplies;
			dbStorage.TakeSnapshot();
			if (snapshot.PersistedSupplies != snapshot.CurrentSupplies)
				dbStorage.CurrentSupplies = snapshot.CurrentSupplies;
			dbStorage.IsPersisted = true;
			return dbStorage;
		}

		private static string SerializeSlots(byte[] slots)
		{
			return slots == null || slots.Length == 0 ? "0,0,0" : string.Join(",", slots);
		}

		private void AddKeepGeneration(AbstractGameKeep keep, SupplyGenerationState state)
		{
			if (keep.Realm == eRealm.None || !IsFrontierRegion(keep.CurrentRegion.ID))
				return;

			if (!state.CampCounts.TryGetValue((keep.Realm, keep.CurrentRegion.ID), out int campCount) || campCount <= 0)
				return;

			float bonus = state.KeepBonuses.GetValueOrDefault(keep.Realm, 1.0f);
			int suppliesPerTick = (int)(campCount * bonus);

			if (suppliesPerTick > 0)
				KeepSupplyStorage.AddSupplies(keep, suppliesPerTick);
		}

		private static bool IsFrontierRegion(ushort regionId)
		{
			return regionId == AlbionFrontierRegion || regionId == MidgardFrontierRegion || regionId == HiberniaFrontierRegion;
		}

		private static long GetGenerationTickIntervalMs()
		{
			int minutes = ServerProperties.Properties.SUPPLY_CAMP_GENERATION_INTERVAL;
			return minutes > 0 ? minutes * 60L * 1000L : DEFAULT_GENERATION_TICK_INTERVAL_MS;
		}

		private sealed class SupplyGenerationState
		{
			public readonly List<GameSupplyCamp> Camps;
			public readonly List<AbstractGameKeep> Keeps;
			public readonly Dictionary<eRealm, float> KeepBonuses;
			public readonly Dictionary<(eRealm, ushort), int> CampCounts;
			public int CampIndex;
			public int KeepIndex;
			public int TotalGenerated;
			public bool CampsCompleted;
			public bool ThidrankiCompleted;

			public SupplyGenerationState(
				List<GameSupplyCamp> camps,
				List<AbstractGameKeep> keeps,
				Dictionary<eRealm, float> keepBonuses,
				Dictionary<(eRealm, ushort), int> campCounts)
			{
				Camps = camps;
				Keeps = keeps;
				KeepBonuses = keepBonuses;
				CampCounts = campCounts;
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
					if (log.IsDebugEnabled)
						log.DebugFormat("[THIDRANKI SUPPLY GEN] {0} ({1}): +{2} supplies (base: {3}, bonus: {4:F2}x)", thidrankiKeep.Name, thidrankiKeep.Realm, actualAmount, baseAmount, bonus);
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
			int baseAmount = camp.SupplyGenerationRate > 0 ? camp.SupplyGenerationRate : ServerProperties.Properties.SUPPLY_CAMP_SUPPLIES_PER_TICK;
			float bonus = keepBonuses.GetValueOrDefault(camp.Realm, 1.0f);
			int actualAmount = (int)(baseAmount * bonus);

			camp.GenerateSupplies(actualAmount);

			if (log.IsDebugEnabled)
				log.DebugFormat("[SUPPLY GEN] {0} ({1}): +{2} supplies (now {3}/{4})", camp.CampName, camp.Realm, actualAmount, camp.CurrentSupplies, camp.SupplyCapacity);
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

        private sealed class PendingCampPersistence
        {
            public CampPersistenceSnapshot Baseline;
            public CampPersistenceSnapshot Snapshot;

            public PendingCampPersistence(CampPersistenceSnapshot baseline, CampPersistenceSnapshot snapshot)
            {
                Baseline = baseline;
                Snapshot = snapshot;
            }
        }

        private sealed class PendingKeepStoragePersistence
        {
            public readonly KeepStoragePersistenceSnapshot Snapshot;

            public PendingKeepStoragePersistence(KeepStoragePersistenceSnapshot snapshot)
            {
                Snapshot = snapshot;
            }
        }

		private readonly struct CampPersistenceSnapshot
		{
			public readonly int CampID;
			public readonly string Name;
			public readonly ushort Region;
			public readonly int X;
			public readonly int Y;
			public readonly int Z;
			public readonly ushort Heading;
			public readonly ushort Model;
			public readonly eRealm Realm;
			public readonly eRealm OriginalRealm;
			public readonly string GuardSlots;
			public readonly int TotalGuardsUnlocked;
			public readonly int SupplyCapacity;
			public readonly int SupplyGenerationRate;
			public readonly int CurrentSupplies;
			public readonly int CaptureRadius;
			public readonly DateTime LastCaptureTime;

			public CampPersistenceSnapshot(
				int campID,
				string name,
				ushort region,
				int x,
				int y,
				int z,
				ushort heading,
				ushort model,
				eRealm realm,
				eRealm originalRealm,
				string guardSlots,
				int totalGuardsUnlocked,
				int supplyCapacity,
				int supplyGenerationRate,
				int currentSupplies,
				int captureRadius,
				DateTime lastCaptureTime)
			{
				CampID = campID;
				Name = name;
				Region = region;
				X = x;
				Y = y;
				Z = z;
				Heading = heading;
				Model = model;
				Realm = realm;
				OriginalRealm = originalRealm;
				GuardSlots = guardSlots;
				TotalGuardsUnlocked = totalGuardsUnlocked;
				SupplyCapacity = supplyCapacity;
				SupplyGenerationRate = supplyGenerationRate;
				CurrentSupplies = currentSupplies;
				CaptureRadius = captureRadius;
				LastCaptureTime = lastCaptureTime;
			}
		}

        private sealed class KeepStoragePersistenceSnapshot
        {
            public readonly int KeepID;
            public readonly int CurrentSupplies;
            public int PersistedSupplies;
            public bool IsNew;

            public KeepStoragePersistenceSnapshot(int keepID, int currentSupplies, int persistedSupplies, bool isNew)
            {
                KeepID = keepID;
                CurrentSupplies = currentSupplies;
                PersistedSupplies = persistedSupplies;
                IsNew = isNew;
            }
		}
	}
}
