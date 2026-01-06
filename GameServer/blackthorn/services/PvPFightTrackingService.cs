using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.ServerProperties;
using DOL.GS.RealmAbilities;

namespace DOL.GS.Services
{
	public sealed class PvPFightTrackingService : GameServiceBase
	{
		private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		private class FightData
		{
			public long FightStartTime { get; set; }
			public List<(string AbilityName, long RelativeTimestampMs)> RealmAbilitiesUsed { get; set; } = new List<(string, long)>();
			public long LastCombatActivity { get; set; }
		}

		private static readonly ConcurrentDictionary<string, FightData> _activeFights = new ConcurrentDictionary<string, FightData>();
		private const int FIGHT_TIMEOUT_MS = 35000;
		private const int CLEANUP_INTERVAL_MS = 5000;
		private static long _lastCleanupTick = 0;
		private static bool _isInitialized = false;

		public static PvPFightTrackingService Instance { get; }

		static PvPFightTrackingService()
		{
			Instance = new PvPFightTrackingService();
		}

		public static bool Init()
		{
			if (!Properties.ENABLE_1V1_FIGHT_TRACKING)
			{
				log.Info("PvPFightTrackingService is disabled via server properties");
				return true;
			}

			if (_isInitialized)
				return true;

			_isInitialized = true;
			log.Info("PvPFightTrackingService initialized");
			return true;
		}

		public override void Tick()
		{
			if (!_isInitialized)
				return;

			try
			{
				long currentTime = GameLoop.GameLoopTime;

				// Cleanup stale fights every 5 seconds instead of every tick
				if (currentTime - _lastCleanupTick >= CLEANUP_INTERVAL_MS)
				{
					foreach (var kvp in _activeFights)
					{
						if (currentTime - kvp.Value.LastCombatActivity > FIGHT_TIMEOUT_MS)
						{
							_activeFights.TryRemove(kvp.Key, out _);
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

		public static void OnPlayerEnterPvPCombat(GamePlayer player)
		{
			if (!_isInitialized || player == null)
				return;

			string playerKey = player.Name;

			_activeFights.AddOrUpdate(playerKey,
				key => new FightData
				{
					FightStartTime = GameLoop.GameLoopTime,
					LastCombatActivity = GameLoop.GameLoopTime
				},
				(key, existing) =>
				{
					existing.LastCombatActivity = GameLoop.GameLoopTime;
					return existing; // Keep original start time
				});
		}

		public static void TrackRealmAbilityUsage(GamePlayer player, string abilityKeyName)
		{
			if (!_isInitialized || player == null || string.IsNullOrEmpty(abilityKeyName))
				return;

			string playerKey = player.Name;

			if (_activeFights.TryGetValue(playerKey, out var fightData))
			{
				long currentTime = GameLoop.GameLoopTime;
				long relativeTime = currentTime - fightData.FightStartTime;
				fightData.RealmAbilitiesUsed.Add((abilityKeyName, relativeTime));
				fightData.LastCombatActivity = currentTime;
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

				_activeFights.TryGetValue(winnerKey, out var winnerFight);
				_activeFights.TryGetValue(loserKey, out var loserFight);

				long fightStartTime = DetermineFightStartTime(winner, loser, winnerFight, loserFight);
				long fightEndTime = GameLoop.GameLoopTime;
				int durationMs = (int)(fightEndTime - fightStartTime);

				// Process ELO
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
					WinnerRealmAbilities = GetRealmAbilitiesString(winnerFight),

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
					LoserRealmAbilities = GetRealmAbilitiesString(loserFight),

					FightStartTimestamp = DateTimeOffset.FromUnixTimeMilliseconds(fightStartTime).ToUnixTimeSeconds(),
					FightEndTimestamp = DateTimeOffset.FromUnixTimeMilliseconds(fightEndTime).ToUnixTimeSeconds(),
					FightDurationMs = durationMs,

					ZoneID = winner.CurrentZone?.ID ?? 0,
					RegionID = winner.CurrentRegion?.ID ?? 0,
					RecordedDate = DateTime.UtcNow.Date,

					// ELO data
					WinnerEloPreFight = eloResult?.WinnerEloPreFight ?? 0,
					WinnerEloPostFight = eloResult?.WinnerEloPostFight ?? 0,
					WinnerEloChange = eloResult?.WinnerEloChange ?? 0,
					LoserEloPreFight = eloResult?.LoserEloPreFight ?? 0,
					LoserEloPostFight = eloResult?.LoserEloPostFight ?? 0,
					LoserEloChange = eloResult?.LoserEloChange ?? 0,
					ExpectedWinProbability = eloResult?.ExpectedWinProbability ?? 0.0,
					MatchupDifficultyMultiplier = eloResult?.MatchupDifficultyMultiplier ?? 1.0,

					// Template scores
					WinnerTemplateScore = TemplateScoreCalculator.CalculateTemplateScore(winner),
					LoserTemplateScore = TemplateScoreCalculator.CalculateTemplateScore(loser)
				};

				// Async save to avoid blocking game loop
				Task.Run(() =>
				{
					try
					{
						GameServer.Database.AddObject(record);
						log.Debug($"[PvPFightTracking] Recorded 1v1: {winner.Name} ({winner.CharacterClass.Name}) defeated {loser.Name} ({loser.CharacterClass.Name}) - {durationMs}ms");
					}
					catch (Exception ex)
					{
						log.Error($"[PvPFightTracking] Failed to save fight record: {ex.Message}", ex);
					}
				});

				// Cleanup
				_activeFights.TryRemove(winnerKey, out _);
				_activeFights.TryRemove(loserKey, out _);
			}
			catch (Exception ex)
			{
				log.Error($"[PvPFightTracking] Error recording fight: {ex.Message}", ex);
			}
		}

		private static long DetermineFightStartTime(GamePlayer winner, GamePlayer loser, FightData winnerFight, FightData loserFight)
		{
			long earliest = GameLoop.GameLoopTime;

			if (winnerFight != null && winnerFight.FightStartTime > 0)
				earliest = Math.Min(earliest, winnerFight.FightStartTime);

			if (loserFight != null && loserFight.FightStartTime > 0)
				earliest = Math.Min(earliest, loserFight.FightStartTime);

			// Fallback: estimate from last combat tick
			if (earliest == GameLoop.GameLoopTime)
			{
				long loserLastCombat = loser.LastCombatTickPvP;
				if (loserLastCombat > 0)
					earliest = loserLastCombat - 10000;
			}

			return earliest;
		}

		private static string GetRealmAbilitiesString(FightData fight)
		{
			if (fight == null || fight.RealmAbilitiesUsed.Count == 0)
				return string.Empty;

			return string.Join(",", fight.RealmAbilitiesUsed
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
	}
}
