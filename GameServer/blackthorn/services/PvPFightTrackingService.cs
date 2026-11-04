using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.RealmAbilities;

namespace DOL.GS.Services
{
	public sealed class PvPFightTrackingService : GameServiceBase
	{
		private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		#region 1v1 Fight Tracking

		private class FightData
		{
			public long FightStartTime { get; set; }
			public long LastCombatActivity { get; set; }
		}

		private class RealmAbilityLog
		{
			public readonly Queue<(string AbilityName, long Timestamp)> Entries = new();
			public readonly object Lock = new();
		}

		private static readonly ConcurrentDictionary<(string, string), FightData> _activeFights = new();
		private static readonly ConcurrentDictionary<string, RealmAbilityLog> _realmAbilityUsage = new();

		#endregion

		#region Group Fight Tracking

		private class GroupFightContext
		{
			public string FightGuid { get; set; }
			public long FightStartTime { get; set; }
			public long LastCombatActivity { get; set; }
			public Dictionary<eRealm, HashSet<string>> SidesByRealm { get; set; } = new();
			public Dictionary<string, GroupFightPlayerData> Players { get; set; } = new();
			public bool IsFinalized { get; set; }
			public int ZoneID { get; set; }
			public int RegionID { get; set; }
			public readonly object Lock = new();
		}

		private class GroupFightPlayerData
		{
			public string PlayerName { get; set; }
			public eRealm Realm { get; set; }
			public int ClassID { get; set; }
			public int Level { get; set; }
			public int LevelToUse { get; set; }
			public string RealmRank { get; set; } = string.Empty;
			public string SerializedSpecs { get; set; } = string.Empty;
			public double TemplateScore { get; set; }
			public double DamageDealt { get; set; }
			public double DamageTaken { get; set; }
			public double HealingDone { get; set; }
			public int CrowdControlCount { get; set; }
			public int PeelCount { get; set; }
			public int InterruptCount { get; set; }
			public Queue<(string AbilityName, long RelativeTimestampMs)> RealmAbilitiesUsed { get; set; } = new();
			public bool IsDead { get; set; }
			public long DeathTime { get; set; }
			public long RezTime { get; set; }
			public int HealthRemaining { get; set; }
			public int MaxHealth { get; set; }
			public int PowerRemaining { get; set; }
			public int MaxPower { get; set; }
		}

		private static readonly ConcurrentDictionary<string, GroupFightContext> _activeGroupFights = new();
		private static readonly ConcurrentDictionary<string, string> _playerToGroupFight = new();
		private static bool _isGroupTrackingInitialized = false;

		private const int MAX_GROUP_FIGHT_PLAYERS = 16;

		private enum GroupFightInteractionMetric
		{
			Damage,
			CrowdControl,
			Peel,
			Interrupt
		}

		#endregion

		private const int FIGHT_TIMEOUT_MS = 35000;
		private const int CLEANUP_INTERVAL_MS = 5000;
		// Fight metrics are optional telemetry. Keep a rolling per-player history so a fight that
		// remains active for hours cannot turn an event log into an unbounded server root.
		private const int MAX_REALM_ABILITY_ENTRIES = 256;
		private const int MAX_PENDING_PERSISTENCE_BATCHES = 1024;

		private sealed class PersistenceBatch
		{
			public DbPlayerFightMetrics PlayerFight { get; init; }
			public DbGroupFight GroupFight { get; init; }
			public List<DbGroupFightParticipant> GroupParticipants { get; init; }
			public int Side1Count { get; init; }
			public int Side2Count { get; init; }
			public int DurationMs { get; init; }
			public bool AgainstOdds { get; init; }
		}

		private static readonly Channel<PersistenceBatch> _persistenceQueue = Channel.CreateBounded<PersistenceBatch>(
			new BoundedChannelOptions(MAX_PENDING_PERSISTENCE_BATCHES)
			{
				SingleReader = true,
				SingleWriter = false,
				FullMode = BoundedChannelFullMode.Wait
			});
		private static CancellationTokenSource _persistenceCancellation;
		private static Task _persistenceWorker;
		private static long _droppedPersistenceBatches;
		private static long _lastCleanupTick = 0;
		private static bool _isInitialized = false;

		public static PvPFightTrackingService Instance { get; }

		static PvPFightTrackingService()
		{
			Instance = new PvPFightTrackingService();
		}

		public static bool Init()
		{
			if (_isInitialized)
				return true;

			if (Properties.ENABLE_1V1_FIGHT_TRACKING)
				_isInitialized = true;

			if (Properties.ENABLE_GROUP_FIGHT_TRACKING)
			{
				_isGroupTrackingInitialized = true;
				_isInitialized = true;
			}

			if (_isInitialized)
			{
				_persistenceCancellation ??= new CancellationTokenSource();
				_persistenceWorker ??= Task.Run(() => PersistQueuedMetricsAsync(_persistenceCancellation.Token));
				log.Info("PvPFightTrackingService initialized");
			}
			else
				log.Info("PvPFightTrackingService is disabled via server properties");

			return true;
		}

		public override void Tick()
		{
			if (!_isInitialized)
				return;

			try
			{
				long currentTime = GameLoop.GameLoopTime;

				if (currentTime - _lastCleanupTick >= CLEANUP_INTERVAL_MS)
				{
					var earliestActiveStart = new Dictionary<string, long>();

					foreach (var kvp in _activeFights)
					{
						if (currentTime - kvp.Value.LastCombatActivity > FIGHT_TIMEOUT_MS)
						{
							_activeFights.TryRemove(kvp.Key, out _);
							continue;
						}

						TrackEarliestStart(earliestActiveStart, kvp.Key.Item1, kvp.Value.FightStartTime);
						TrackEarliestStart(earliestActiveStart, kvp.Key.Item2, kvp.Value.FightStartTime);
					}

					long defaultCutoff = currentTime - FIGHT_TIMEOUT_MS;

					foreach (var kvp in _realmAbilityUsage)
					{
						long cutoff = earliestActiveStart.TryGetValue(kvp.Key, out long activeStart)
							? Math.Min(activeStart, defaultCutoff)
							: defaultCutoff;

						bool isEmpty;

						lock (kvp.Value.Lock)
						{
							while (kvp.Value.Entries.Count > 0 && kvp.Value.Entries.Peek().Timestamp < cutoff)
								kvp.Value.Entries.Dequeue();
							isEmpty = kvp.Value.Entries.Count == 0;
						}

						if (isEmpty)
							_realmAbilityUsage.TryRemove(kvp.Key, out _);
					}

					if (_isGroupTrackingInitialized)
					{
						foreach (var kvp in _activeGroupFights)
						{
							if (!kvp.Value.IsFinalized && currentTime - kvp.Value.LastCombatActivity > FIGHT_TIMEOUT_MS)
							{
								FinalizeGroupFight(kvp.Value);
							}
						}
					}

					_lastCleanupTick = currentTime;
				}
			}
			catch (Exception ex)
			{
				log.Error("Error in PvPFightTrackingService.Tick", ex);
			}
		}

		#region 1v1 Public API

		public static void OnPlayerEnterPvPCombat(GamePlayer player, GamePlayer opponent)
		{
			if (!_isInitialized || player == null || opponent == null)
				return;

			long currentTime = GameLoop.GameLoopTime;

			_activeFights.AddOrUpdate(GetPairKey(player.Name, opponent.Name),
				key => new FightData
				{
					FightStartTime = currentTime,
					LastCombatActivity = currentTime
				},
				(key, existing) =>
				{
					existing.LastCombatActivity = currentTime;
					return existing;
				});
		}

		public static void TrackRealmAbilityUsage(GamePlayer player, string abilityKeyName)
		{
			if (!_isInitialized || player == null || string.IsNullOrEmpty(abilityKeyName))
				return;

			string playerKey = player.Name;
			long currentTime = GameLoop.GameLoopTime;

			var abilityLog = _realmAbilityUsage.GetOrAdd(playerKey, key => new RealmAbilityLog());

			lock (abilityLog.Lock)
			{
				if (abilityLog.Entries.Count >= MAX_REALM_ABILITY_ENTRIES)
					abilityLog.Entries.Dequeue();

				abilityLog.Entries.Enqueue((abilityKeyName, currentTime));
			}

			foreach (var kvp in _activeFights)
			{
				if (kvp.Key.Item1 == playerKey || kvp.Key.Item2 == playerKey)
					kvp.Value.LastCombatActivity = currentTime;
			}

			if (_isGroupTrackingInitialized
				&& _playerToGroupFight.TryGetValue(playerKey, out var fightGuid)
				&& _activeGroupFights.TryGetValue(fightGuid, out var groupContext))
			{
				lock (groupContext.Lock)
				{
					if (!groupContext.IsFinalized && groupContext.Players.TryGetValue(playerKey, out var playerData))
					{
						long relativeTime = currentTime - groupContext.FightStartTime;
						if (playerData.RealmAbilitiesUsed.Count >= MAX_REALM_ABILITY_ENTRIES)
							playerData.RealmAbilitiesUsed.Dequeue();

						playerData.RealmAbilitiesUsed.Enqueue((abilityKeyName, relativeTime));
						groupContext.LastCombatActivity = currentTime;
					}
				}
			}
		}

		public static void RecordFightCompletion(GamePlayer winner, GamePlayer loser, double winnerDamage, double loserDamage)
		{
			if (!_isInitialized || winner == null || loser == null)
				return;

			try
			{
				string winnerKey = winner.Name;
				string loserKey = loser.Name;
				var pairKey = GetPairKey(winnerKey, loserKey);

				_activeFights.TryGetValue(pairKey, out var pairFight);

				long fightStartTime = DetermineFightStartTime(loser, pairFight);
				long fightEndTime = GameLoop.GameLoopTime;
				int durationMs = (int)(fightEndTime - fightStartTime);
				long fightEndTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

				EloFightResult eloResult = null;
				if (Properties.ENABLE_ELO_RATING_SYSTEM)
				{
					eloResult = EloRatingService.Instance.ProcessFight(winner, loser);
				}

				var record = new DbPlayerFightMetrics
				{
					WinnerName = winner.Name,
					WinnerClass = winner.CharacterClass.ID,
					WinnerRealm = (int)winner.Realm,
					WinnerLevel = winner.Level,
					WinnerLevelToUse = winner.LevelToUse,
					WinnerRealmRank = FormatRealmRank(winner.RealmLevel),
					WinnerSerializedSpecs = winner.DBCharacter?.SerializedSpecs ?? string.Empty,
					WinnerHealthRemaining = winner.Health,
					WinnerMaxHealth = winner.MaxHealth,
					WinnerPowerRemaining = winner.Mana,
					WinnerMaxPower = winner.MaxMana,
					WinnerDamageDealt = winnerDamage,
					WinnerRealmAbilities = GetRealmAbilitiesString(winnerKey, fightStartTime, fightEndTime),

					LoserName = loser.Name,
					LoserClass = loser.CharacterClass.ID,
					LoserRealm = (int)loser.Realm,
					LoserLevel = loser.Level,
					LoserLevelToUse = loser.LevelToUse,
					LoserRealmRank = FormatRealmRank(loser.RealmLevel),
					LoserSerializedSpecs = loser.DBCharacter?.SerializedSpecs ?? string.Empty,
					LoserMaxHealth = loser.MaxHealth,
					LoserMaxPower = loser.MaxMana,
					LoserDamageDealt = loserDamage,
					LoserRealmAbilities = GetRealmAbilitiesString(loserKey, fightStartTime, fightEndTime),

					FightStartTimestamp = fightEndTimestamp - durationMs / 1000,
					FightEndTimestamp = fightEndTimestamp,
					FightDurationMs = durationMs,

					ZoneID = winner.CurrentZone?.ID ?? 0,
					RegionID = winner.CurrentRegion?.ID ?? 0,
					RecordedDate = DateTime.UtcNow.Date,

					WinnerEloPreFight = eloResult?.WinnerEloPreFight ?? 0,
					WinnerEloPostFight = eloResult?.WinnerEloPostFight ?? 0,
					WinnerEloChange = eloResult?.WinnerEloChange ?? 0,
					LoserEloPreFight = eloResult?.LoserEloPreFight ?? 0,
					LoserEloPostFight = eloResult?.LoserEloPostFight ?? 0,
					LoserEloChange = eloResult?.LoserEloChange ?? 0,
					ExpectedWinProbability = eloResult?.ExpectedWinProbability ?? 0.0,
					MatchupDifficultyMultiplier = 1.0,

					WinnerTemplateScore = TemplateScoreCalculator.CalculateTemplateScore(winner),
					LoserTemplateScore = TemplateScoreCalculator.CalculateTemplateScore(loser)
				};

				QueuePersistence(new PersistenceBatch { PlayerFight = record });

				_activeFights.TryRemove(pairKey, out _);
				_realmAbilityUsage.TryRemove(loserKey, out _);
			}
			catch (Exception ex)
			{
				log.Error($"[PvPFightTracking] Error recording fight: {ex.Message}", ex);
			}
		}

		#endregion

		#region Group Fight Public API

		public static void OnGroupPvPDamage(GamePlayer attacker, GamePlayer defender, double damageAmount)
		{
			if (damageAmount <= 0)
				return;

			TrackGroupFightInteraction(attacker, defender, GroupFightInteractionMetric.Damage, damageAmount);
		}

		public static void OnGroupPvPCrowdControl(GamePlayer caster, GamePlayer target)
		{
			TrackGroupFightInteraction(caster, target, GroupFightInteractionMetric.CrowdControl);
		}

		public static void OnGroupPvPPeel(GamePlayer peeler, GamePlayer target)
		{
			TrackGroupFightInteraction(peeler, target, GroupFightInteractionMetric.Peel);
		}

		public static void OnGroupPvPInterrupt(GamePlayer interrupter, GamePlayer target)
		{
			TrackGroupFightInteraction(interrupter, target, GroupFightInteractionMetric.Interrupt);
		}

		public static void OnGroupPlayerHeal(GamePlayer healer, GamePlayer target, int effectiveAmount)
		{
			if (!_isGroupTrackingInitialized || healer == null || target == null || effectiveAmount <= 0)
				return;

			try
			{
				string targetKey = target.Name;
				string healerKey = healer.Name;

				if (!_playerToGroupFight.TryGetValue(targetKey, out var fightGuid))
					return;

				if (!_activeGroupFights.TryGetValue(fightGuid, out var context))
					return;

				lock (context.Lock)
				{
					if (context.IsFinalized)
						return;

					if (!context.Players.ContainsKey(healerKey))
					{
						if (!TryAddPlayerToContext(context, healer))
							return;
					}

					if (context.Players.TryGetValue(healerKey, out var healerData))
					{
						healerData.HealingDone += effectiveAmount;
						context.LastCombatActivity = GameLoop.GameLoopTime;
					}
				}
			}
			catch (Exception ex)
			{
				log.Error($"[PvPFightTracking] Error in OnGroupPlayerHeal: {ex.Message}", ex);
			}
		}

		public static void OnGroupPlayerDeath(GamePlayer killedPlayer)
		{
			if (!_isGroupTrackingInitialized || killedPlayer == null)
				return;

			try
			{
				string playerKey = killedPlayer.Name;

				if (!_playerToGroupFight.TryGetValue(playerKey, out var fightGuid))
					return;

				if (!_activeGroupFights.TryGetValue(fightGuid, out var context))
					return;

				bool shouldFinalize = false;

				lock (context.Lock)
				{
					if (context.IsFinalized)
						return;

					if (!context.Players.TryGetValue(playerKey, out var playerData))
						return;

					playerData.IsDead = true;
					playerData.DeathTime = GameLoop.GameLoopTime - context.FightStartTime;
					playerData.HealthRemaining = 0;
					context.LastCombatActivity = GameLoop.GameLoopTime;

					shouldFinalize = IsFullSideWiped(context, playerData.Realm);
				}

				if (shouldFinalize)
					FinalizeGroupFight(context);
			}
			catch (Exception ex)
			{
				log.Error($"[PvPFightTracking] Error in OnGroupPlayerDeath: {ex.Message}", ex);
			}
		}

		public static void OnGroupPlayerRez(GamePlayer rezzedPlayer)
		{
			if (!_isGroupTrackingInitialized || rezzedPlayer == null)
				return;

			try
			{
				string playerKey = rezzedPlayer.Name;

				if (!_playerToGroupFight.TryGetValue(playerKey, out var fightGuid))
					return;

				if (!_activeGroupFights.TryGetValue(fightGuid, out var context))
					return;

				lock (context.Lock)
				{
					if (context.IsFinalized)
						return;

					if (!context.Players.TryGetValue(playerKey, out var playerData))
						return;

					playerData.IsDead = false;
					playerData.RezTime = GameLoop.GameLoopTime - context.FightStartTime;
					context.LastCombatActivity = GameLoop.GameLoopTime;
				}
			}
			catch (Exception ex)
			{
				log.Error($"[PvPFightTracking] Error in OnGroupPlayerRez: {ex.Message}", ex);
			}
		}

		#endregion

		#region Group Fight Private Methods

		private static void TrackGroupFightInteraction(GamePlayer actor, GamePlayer target, GroupFightInteractionMetric metricType, double amount = 0)
		{
			if (!_isGroupTrackingInitialized || actor == null || target == null || actor.Realm == target.Realm)
				return;

			try
			{
				string actorKey = actor.Name;
				string targetKey = target.Name;

				_playerToGroupFight.TryGetValue(actorKey, out var actorFightGuid);
				_playerToGroupFight.TryGetValue(targetKey, out var targetFightGuid);

				GroupFightContext context;

				if (actorFightGuid != null && targetFightGuid != null)
				{
					if (actorFightGuid == targetFightGuid)
					{
						if (_activeGroupFights.TryGetValue(actorFightGuid, out context))
						{
							lock (context.Lock)
							{
								if (!context.IsFinalized)
								{
									UpdateGroupFightMetric(context, actorKey, targetKey, metricType, amount);
									context.LastCombatActivity = GameLoop.GameLoopTime;
								}
							}
						}
						return;
					}

					if (_activeGroupFights.TryGetValue(actorFightGuid, out var contextA)
						&& _activeGroupFights.TryGetValue(targetFightGuid, out var contextB))
					{
						context = MergeContexts(contextA, contextB);
						lock (context.Lock)
						{
							UpdateGroupFightMetric(context, actorKey, targetKey, metricType, amount);
							context.LastCombatActivity = GameLoop.GameLoopTime;
						}
					}
					return;
				}

				if (actorFightGuid != null)
				{
					if (_activeGroupFights.TryGetValue(actorFightGuid, out context))
					{
						lock (context.Lock)
						{
							if (!context.IsFinalized && TryAddPlayerToContext(context, target))
							{
								UpdateGroupFightMetric(context, actorKey, targetKey, metricType, amount);
								context.LastCombatActivity = GameLoop.GameLoopTime;
							}
						}
					}
					return;
				}

				if (targetFightGuid != null)
				{
					if (_activeGroupFights.TryGetValue(targetFightGuid, out context))
					{
						lock (context.Lock)
						{
							if (!context.IsFinalized && TryAddPlayerToContext(context, actor))
							{
								UpdateGroupFightMetric(context, actorKey, targetKey, metricType, amount);
								context.LastCombatActivity = GameLoop.GameLoopTime;
							}
						}
					}
					return;
				}

				context = CreateGroupFightContext(actor, target);
				lock (context.Lock)
				{
					UpdateGroupFightMetric(context, actorKey, targetKey, metricType, amount);
				}
			}
			catch (Exception ex)
			{
				log.Error($"[PvPFightTracking] Error tracking group fight {metricType}: {ex.Message}", ex);
			}
		}

		private static GroupFightContext CreateGroupFightContext(GamePlayer player1, GamePlayer player2)
		{
			var context = new GroupFightContext
			{
				FightGuid = Guid.NewGuid().ToString(),
				FightStartTime = GameLoop.GameLoopTime,
				LastCombatActivity = GameLoop.GameLoopTime,
				ZoneID = player1.CurrentZone?.ID ?? 0,
				RegionID = player1.CurrentRegion?.ID ?? 0
			};

			AddPlayerDataToContext(context, player1);
			AddPlayerDataToContext(context, player2);

			_activeGroupFights[context.FightGuid] = context;
			_playerToGroupFight[player1.Name] = context.FightGuid;
			_playerToGroupFight[player2.Name] = context.FightGuid;

			return context;
		}

		private static bool TryAddPlayerToContext(GroupFightContext context, GamePlayer player)
		{
			if (context.Players.ContainsKey(player.Name))
				return true;

			if (context.Players.Count >= MAX_GROUP_FIGHT_PLAYERS)
				return false;

			AddPlayerDataToContext(context, player);
			_playerToGroupFight[player.Name] = context.FightGuid;
			return true;
		}

		private static void AddPlayerDataToContext(GroupFightContext context, GamePlayer player)
		{
			var data = new GroupFightPlayerData
			{
				PlayerName = player.Name,
				Realm = player.Realm,
				ClassID = player.CharacterClass.ID,
				Level = player.Level,
				LevelToUse = player.LevelToUse,
				RealmRank = FormatRealmRank(player.RealmLevel),
				SerializedSpecs = player.DBCharacter?.SerializedSpecs ?? string.Empty,
				TemplateScore = TemplateScoreCalculator.CalculateTemplateScore(player),
				MaxHealth = player.MaxHealth,
				HealthRemaining = player.Health,
				MaxPower = player.MaxMana,
				PowerRemaining = player.Mana
			};

			context.Players[player.Name] = data;

			if (!context.SidesByRealm.TryGetValue(player.Realm, out var side))
			{
				side = new HashSet<string>();
				context.SidesByRealm[player.Realm] = side;
			}
			side.Add(player.Name);
		}

		private static void UpdateGroupFightMetric(GroupFightContext context, string actorKey, string targetKey, GroupFightInteractionMetric metricType, double amount)
		{
			if (context.Players.TryGetValue(actorKey, out var actorData))
			{
				switch (metricType)
				{
					case GroupFightInteractionMetric.Damage:
						actorData.DamageDealt += amount;
						break;
					case GroupFightInteractionMetric.CrowdControl:
						actorData.CrowdControlCount++;
						break;
					case GroupFightInteractionMetric.Peel:
						actorData.PeelCount++;
						break;
					case GroupFightInteractionMetric.Interrupt:
						actorData.InterruptCount++;
						break;
				}
			}

			if (metricType == GroupFightInteractionMetric.Damage && context.Players.TryGetValue(targetKey, out var targetData))
				targetData.DamageTaken += amount;
		}

		private static GroupFightContext MergeContexts(GroupFightContext contextA, GroupFightContext contextB)
		{
			// Lock both in consistent order to avoid deadlocks
			var first = string.CompareOrdinal(contextA.FightGuid, contextB.FightGuid) < 0 ? contextA : contextB;
			var second = first == contextA ? contextB : contextA;

			lock (first.Lock)
			{
				lock (second.Lock)
				{
					if (first.IsFinalized || second.IsFinalized)
						return first.IsFinalized ? second : first;

					// Merge second into first
					foreach (var kvp in second.Players)
					{
						if (!first.Players.ContainsKey(kvp.Key))
						{
							first.Players[kvp.Key] = kvp.Value;

							if (!first.SidesByRealm.TryGetValue(kvp.Value.Realm, out var side))
							{
								side = new HashSet<string>();
								first.SidesByRealm[kvp.Value.Realm] = side;
							}
							side.Add(kvp.Key);
						}
					}

					first.FightStartTime = Math.Min(first.FightStartTime, second.FightStartTime);
					first.LastCombatActivity = Math.Max(first.LastCombatActivity, second.LastCombatActivity);

					// Remap all players from second to first
					foreach (var playerName in second.Players.Keys)
						_playerToGroupFight[playerName] = first.FightGuid;

					second.IsFinalized = true;
					_activeGroupFights.TryRemove(second.FightGuid, out _);

					return first;
				}
			}
		}

		private static bool IsFullSideWiped(GroupFightContext context, eRealm realm)
		{
			if (!context.SidesByRealm.TryGetValue(realm, out var side))
				return false;

			foreach (var playerName in side)
			{
				if (context.Players.TryGetValue(playerName, out var data) && !data.IsDead)
					return false;
			}

			return true;
		}

		private static void FinalizeGroupFight(GroupFightContext context)
		{
			lock (context.Lock)
			{
				if (context.IsFinalized)
					return;

				context.IsFinalized = true;
			}

			try
			{
				long fightEndTime = GameLoop.GameLoopTime;
				int durationMs = (int)(fightEndTime - context.FightStartTime);
				long fightEndTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

				var realms = context.SidesByRealm.Keys.ToList();
				int side1Realm = realms.Count > 0 ? (int)realms[0] : 0;
				int side2Realm = realms.Count > 1 ? (int)realms[1] : 0;
				int side1Count = realms.Count > 0 ? context.SidesByRealm[realms[0]].Count : 0;
				int side2Count = realms.Count > 1 ? context.SidesByRealm[realms[1]].Count : 0;

				bool hasUnequalGroups = realms.Count == 2 && side1Count != side2Count;

				// Against the Odds requires one side to be fully defeated and that the
				// surviving side started smaller. A timeout, draw, or larger-side win
				// does not award progress.
				eRealm? winningRealm = hasUnequalGroups
					? GetWinningRealm(context, realms)
					: null;
				bool isAgainstOddsVictory = winningRealm.HasValue
					&& ((winningRealm.Value == realms[0] && side1Count < side2Count)
						|| (winningRealm.Value == realms[1] && side2Count < side1Count));

				var fightRecord = new DbGroupFight
				{
					FightGuid = context.FightGuid,
					Side1Realm = side1Realm,
					Side2Realm = side2Realm,
					Side1Count = side1Count,
					Side2Count = side2Count,
					// Keep the legacy column name for existing GroupFight tables. Its
					// value now marks an Against the Odds qualifying victory.
					IsFairFight = isAgainstOddsVictory,
					FightStartTimestamp = fightEndTimestamp - durationMs / 1000,
					FightEndTimestamp = fightEndTimestamp,
					FightDurationMs = durationMs,
					ZoneID = context.ZoneID,
					RegionID = context.RegionID,
					RecordedDate = DateTime.UtcNow.Date
				};

				var participantRecords = new List<DbGroupFightParticipant>();

				foreach (var kvp in context.Players)
				{
					var pd = kvp.Value;

					participantRecords.Add(new DbGroupFightParticipant
					{
						FightGuid = context.FightGuid,
						PlayerName = pd.PlayerName,
						Realm = (int)pd.Realm,
						ClassID = pd.ClassID,
						Level = pd.Level,
						LevelToUse = pd.LevelToUse,
						RealmRank = pd.RealmRank,
						SerializedSpecs = pd.SerializedSpecs,
						DamageDealt = pd.DamageDealt,
						DamageTaken = pd.DamageTaken,
						HealingDone = pd.HealingDone,
						CrowdControlCount = pd.CrowdControlCount,
						PeelCount = pd.PeelCount,
						InterruptCount = pd.InterruptCount,
						RealmAbilities = GetRealmAbilitiesString(pd.RealmAbilitiesUsed),
						Survived = !pd.IsDead,
						DeathTimestamp = pd.DeathTime,
						RezTimestamp = pd.RezTime,
						HealthRemaining = pd.IsDead ? 0 : pd.HealthRemaining,
						MaxHealth = pd.MaxHealth,
						PowerRemaining = pd.IsDead ? 0 : pd.PowerRemaining,
						MaxPower = pd.MaxPower,
						TemplateScore = pd.TemplateScore
					});
				}

				QueuePersistence(new PersistenceBatch
				{
					GroupFight = fightRecord,
					GroupParticipants = participantRecords,
					Side1Count = side1Count,
					Side2Count = side2Count,
					DurationMs = durationMs,
					AgainstOdds = isAgainstOddsVictory
				});

				if (isAgainstOddsVictory)
				{
					foreach (GroupFightPlayerData playerData in context.Players.Values)
					{
						if (playerData.Realm == winningRealm.Value && !playerData.IsDead)
						{
							GamePlayer winner = ClientService.Instance.GetPlayerByExactName(playerData.PlayerName);
							if (winner != null)
								AchievementGuardService.Instance.TrackFairFightVictory(winner);
							else
								AchievementGuardService.Instance.TrackFairFightVictory(playerData.Realm, playerData.PlayerName);
						}
					}
				}

			}
			catch (Exception ex)
			{
				log.Error($"[PvPFightTracking] Error finalizing group fight: {ex.Message}", ex);
			}
			finally
			{
				foreach (var playerName in context.Players.Keys)
					_playerToGroupFight.TryRemove(playerName, out _);

				_activeGroupFights.TryRemove(context.FightGuid, out _);
			}
		}

		private static eRealm? GetWinningRealm(GroupFightContext context, List<eRealm> realms)
		{
			if (realms.Count != 2)
				return null;

			bool side1Wiped = IsFullSideWiped(context, realms[0]);
			bool side2Wiped = IsFullSideWiped(context, realms[1]);
			if (side1Wiped == side2Wiped)
				return null;

			return side1Wiped ? realms[1] : realms[0];
		}

		#endregion

		#region Shared Utilities

		private static bool QueuePersistence(PersistenceBatch batch)
		{
			if (_persistenceQueue.Writer.TryWrite(batch))
				return true;

			long dropped = Interlocked.Increment(ref _droppedPersistenceBatches);
			if (dropped == 1 || dropped % 100 == 0)
				log.Warn($"Dropped {dropped} PvP fight metric batches because the database queue is full.");

			return false;
		}

		private static async Task PersistQueuedMetricsAsync(CancellationToken cancellationToken)
		{
			try
			{
				await foreach (PersistenceBatch batch in _persistenceQueue.Reader.ReadAllAsync(cancellationToken))
				{
					try
					{
						if (batch.PlayerFight != null)
						{
							GameServer.Database.AddObject(batch.PlayerFight);
							log.Debug($"[PvPFightTracking] Recorded 1v1: {batch.PlayerFight.WinnerName} defeated {batch.PlayerFight.LoserName} - {batch.PlayerFight.FightDurationMs}ms");
						}
						else if (batch.GroupFight != null)
						{
							GameServer.Database.AddObject(batch.GroupFight);
							foreach (DbGroupFightParticipant participant in batch.GroupParticipants)
								GameServer.Database.AddObject(participant);

							log.Debug($"[PvPFightTracking] Recorded group fight {batch.GroupFight.FightGuid}: {batch.Side1Count}v{batch.Side2Count} - {batch.DurationMs}ms - againstOdds:{batch.AgainstOdds}");
						}
					}
					catch (Exception ex)
					{
						log.Error("[PvPFightTracking] Failed to save fight record", ex);
					}
				}
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
			}
			catch (Exception ex)
			{
				log.Error("[PvPFightTracking] Metrics persistence worker stopped", ex);
			}
		}

		public static void Shutdown()
		{
			CancellationTokenSource cancellation = Interlocked.Exchange(ref _persistenceCancellation, null);
			Task worker = Interlocked.Exchange(ref _persistenceWorker, null);
			if (cancellation == null || worker == null)
				return;

			_persistenceQueue.Writer.TryComplete();
			try
			{
				if (!worker.Wait(TimeSpan.FromSeconds(30)))
				{
					cancellation.Cancel();
					log.Warn("PvP metrics persistence worker did not stop within 30 seconds; queued metrics were discarded.");
				}
			}
			catch (Exception ex)
			{
				log.Error("[PvPFightTracking] Error stopping metrics persistence worker", ex);
			}
			finally
			{
				cancellation.Dispose();
			}
		}

		[GameServerStoppedEvent]
		public static void OnServerStopped(DOLEvent e, object sender, EventArgs args) => Shutdown();

		private static (string, string) GetPairKey(string firstName, string secondName)
		{
			return string.CompareOrdinal(firstName, secondName) <= 0 ? (firstName, secondName) : (secondName, firstName);
		}

		private static void TrackEarliestStart(Dictionary<string, long> earliestStarts, string playerName, long startTime)
		{
			if (!earliestStarts.TryGetValue(playerName, out long existing) || startTime < existing)
				earliestStarts[playerName] = startTime;
		}

		private static long DetermineFightStartTime(GamePlayer loser, FightData pairFight)
		{
			if (pairFight != null && pairFight.FightStartTime > 0)
				return pairFight.FightStartTime;

			long loserLastCombat = loser.LastCombatTickPvP;

			if (loserLastCombat > 0)
				return loserLastCombat - 10000;

			return GameLoop.GameLoopTime;
		}

		private static string GetRealmAbilitiesString(string playerName, long windowStart, long windowEnd)
		{
			if (!_realmAbilityUsage.TryGetValue(playerName, out var abilityLog))
				return string.Empty;

			List<(string AbilityName, long RelativeTimestampMs)> abilities;

			lock (abilityLog.Lock)
			{
				abilities = abilityLog.Entries
					.Where(x => x.Timestamp >= windowStart && x.Timestamp <= windowEnd)
					.Select(x => (AbilityName: x.AbilityName, RelativeTimestampMs: x.Timestamp - windowStart))
					.ToList();
			}

			return GetRealmAbilitiesString(abilities);
		}

		private static string GetRealmAbilitiesString(IEnumerable<(string AbilityName, long RelativeTimestampMs)> abilities)
		{
			if (abilities == null)
				return string.Empty;

			return string.Join(",", abilities
				.OrderBy(x => x.RelativeTimestampMs)
				.Select(x => $"{x.AbilityName}:{x.RelativeTimestampMs}"));
		}

		private static string FormatRealmRank(int realmLevel)
		{
			if (realmLevel <= 0)
				return "0L0";

			int realmRank = (realmLevel / 10) + 1;
			int subLevel = realmLevel % 10;
			return $"{realmRank}L{subLevel}";
		}

		#endregion
	}
}
