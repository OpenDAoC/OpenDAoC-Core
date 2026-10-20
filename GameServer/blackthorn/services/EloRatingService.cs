using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;

namespace DOL.GS.Services
{
	public sealed class EloRatingService : GameServiceBase
	{
		private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		private const int DEFAULT_ELO = 1500;
		private const int MIN_ELO = 100;                    // Prevent negative ratings
		private const int BASE_K_NEW_PLAYER = 40;           // < 30 matches
		private const int BASE_K_INTERMEDIATE = 25;         // 30-100 matches
		private const int BASE_K_ESTABLISHED = 16;          // > 100 matches
		private const int MATCHES_THRESHOLD_NEW = 30;
		private const int MATCHES_THRESHOLD_INTERMEDIATE = 100;

		private const int RR_ELO_PER_RANK = 20;             // Rating equivalent of one realm rank
		private const int LEVEL_ELO_PER_LEVEL = 15;         // Rating equivalent of one character level
		private const double MATCHUP_MIN_WIN_RATE = 0.05;
		private const double MATCHUP_MAX_WIN_RATE = 0.95;
		private const double MATCHUP_CONFIDENCE_SAMPLES = 40.0;  // Weighted matches at which the matchup offset reaches half strength
		private const double MATCHUP_MAX_ELO_OFFSET = 200.0;

		private static readonly TimeSpan REPEAT_PAIR_WINDOW = TimeSpan.FromMinutes(30);

		public static EloRatingService Instance { get; private set; }

		private static readonly ConcurrentDictionary<string, PlayerEloData> _playerEloCache = new();
		private static readonly ConcurrentDictionary<string, DbClassMatchupStats> _classMatchupCache = new();
		private static readonly ConcurrentDictionary<string, RepeatPairData> _repeatPairCache = new();
		private static long _lastRepeatPairCleanupTicks = DateTime.UtcNow.Ticks;

		static EloRatingService()
		{
			Instance = new EloRatingService();
			GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
		}

		private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
		{
			if (!Properties.ENABLE_ELO_RATING_SYSTEM || sender is not GamePlayer player)
				return;

			Instance.SavePlayerElo(player);
			Instance.UnloadPlayerElo(player);
		}

		public static bool Init()
		{
			if (!Properties.ENABLE_ELO_RATING_SYSTEM)
			{
				log.Info("EloRatingService is disabled via server properties");
				return true;
			}

			log.Info("EloRatingService initializing...");

			try
			{
				var allMatchups = DOLDB<DbClassMatchupStats>.SelectAllObjects();
				foreach (var matchup in allMatchups)
				{
					string cacheKey = $"{matchup.ClassAId}_{matchup.ClassBId}";
					_classMatchupCache[cacheKey] = matchup;
				}

				log.Info($"EloRatingService initialized: Loaded {_classMatchupCache.Count} class matchups");
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error loading class matchups: {ex.Message}", ex);
			}

			return true;
		}

		// Tick() removed - no longer needed since we save during periodic server saves

		public void LoadPlayerElo(GamePlayer player)
		{
			LoadPlayerElo(player, static (player, key) => DOLDB<DbCoreCharacterXCustomParam>.SelectObject(
				DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)
				  .And(DB.Column("KeyName").IsEqualTo(key))));
		}

		/// <summary>
		/// Loads the rating from the character's custom params, which the caller has just read from the
		/// database (the login load refreshes them), instead of querying each key again.
		/// </summary>
		public void LoadPlayerElo(GamePlayer player, DbCoreCharacterXCustomParam[] characterParams)
		{
			LoadPlayerElo(player, (_, key) => FindParam(characterParams, key));
		}

		internal static DbCoreCharacterXCustomParam FindParam(DbCoreCharacterXCustomParam[] characterParams, string key)
		{
			if (characterParams == null)
				return null;

			// Key lookups in the database ignore case, so this does too.
			foreach (DbCoreCharacterXCustomParam param in characterParams)
			{
				if (param != null && string.Equals(param.KeyName, key, StringComparison.OrdinalIgnoreCase))
					return param;
			}

			return null;
		}

		private void LoadPlayerElo(GamePlayer player, Func<GamePlayer, string, DbCoreCharacterXCustomParam> findParam)
		{
			if (player == null)
				return;

			if (_playerEloCache.ContainsKey(player.Name))
				return;

			try
			{
				var eloParam = findParam(player, "PvP_ELO_Rating");
				var matchesParam = findParam(player, "PvP_ELO_Matches");
				var peakParam = findParam(player, "PvP_ELO_PeakRating");

				_playerEloCache[player.Name] = new PlayerEloData
				{
					CurrentElo = eloParam != null ? int.Parse(eloParam.Value) : DEFAULT_ELO,
					MatchesPlayed = matchesParam != null ? int.Parse(matchesParam.Value) : 0,
					PeakElo = peakParam != null ? int.Parse(peakParam.Value) : DEFAULT_ELO,
					LastUpdated = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
					IsDirty = false
				};

				log.Debug($"ELO: Loaded data for {player.Name}: {_playerEloCache[player.Name].CurrentElo} ELO, {_playerEloCache[player.Name].MatchesPlayed} matches");
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error loading ELO for {player.Name}: {ex.Message}", ex);

				_playerEloCache[player.Name] = new PlayerEloData
				{
					CurrentElo = DEFAULT_ELO,
					MatchesPlayed = 0,
					PeakElo = DEFAULT_ELO,
					IsDirty = false
				};
			}
		}

		public void SavePlayerElo(GamePlayer player)
		{
			if (player == null)
				return;

			if (!_playerEloCache.TryGetValue(player.Name, out var eloData))
				return;

			lock (eloData)
			{
				if (!eloData.IsDirty)
					return;

				try
				{
					var eloParam = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(
						DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)
						  .And(DB.Column("KeyName").IsEqualTo("PvP_ELO_Rating"))
					);

					if (eloParam == null)
					{
						eloParam = new DbCoreCharacterXCustomParam
						{
							DOLCharactersObjectId = player.ObjectId,
							KeyName = "PvP_ELO_Rating",
							Value = eloData.CurrentElo.ToString()
						};
						GameServer.Database.AddObject(eloParam);
					}
					else
					{
						eloParam.Value = eloData.CurrentElo.ToString();
						eloParam.Dirty = true;
						GameServer.Database.SaveObject(eloParam);
					}

					var matchesParam = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(
						DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)
						  .And(DB.Column("KeyName").IsEqualTo("PvP_ELO_Matches"))
					);

					if (matchesParam == null)
					{
						matchesParam = new DbCoreCharacterXCustomParam
						{
							DOLCharactersObjectId = player.ObjectId,
							KeyName = "PvP_ELO_Matches",
							Value = eloData.MatchesPlayed.ToString()
						};
						GameServer.Database.AddObject(matchesParam);
					}
					else
					{
						matchesParam.Value = eloData.MatchesPlayed.ToString();
						matchesParam.Dirty = true;
						GameServer.Database.SaveObject(matchesParam);
					}

					var peakParam = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(
						DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)
						  .And(DB.Column("KeyName").IsEqualTo("PvP_ELO_PeakRating"))
					);

					if (peakParam == null)
					{
						peakParam = new DbCoreCharacterXCustomParam
						{
							DOLCharactersObjectId = player.ObjectId,
							KeyName = "PvP_ELO_PeakRating",
							Value = eloData.PeakElo.ToString()
						};
						GameServer.Database.AddObject(peakParam);
					}
					else
					{
						peakParam.Value = eloData.PeakElo.ToString();
						peakParam.Dirty = true;
						GameServer.Database.SaveObject(peakParam);
					}

					eloData.IsDirty = false;
					log.Debug($"ELO: Saved data for {player.Name}: {eloData.CurrentElo} ELO");
				}
				catch (Exception ex)
				{
					log.Error($"EloRatingService: Error saving ELO for {player.Name}: {ex.Message}", ex);
				}
			}
		}

		public void UnloadPlayerElo(GamePlayer player)
		{
			if (player == null)
				return;

			_playerEloCache.TryRemove(player.Name, out _);
		}
        
        
		public EloFightResult ProcessFight(GamePlayer winner, GamePlayer loser)
		{
			if (winner == null || loser == null)
				return null;

			try
			{
				var winnerElo = _playerEloCache.GetOrAdd(winner.Name, _ => new PlayerEloData
				{
					CurrentElo = DEFAULT_ELO,
					MatchesPlayed = 0,
					PeakElo = DEFAULT_ELO
				});

				var loserElo = _playerEloCache.GetOrAdd(loser.Name, _ => new PlayerEloData
				{
					CurrentElo = DEFAULT_ELO,
					MatchesPlayed = 0,
					PeakElo = DEFAULT_ELO
				});

				double repeatMultiplier = GetRepeatPairMultiplier(winner.Name, loser.Name);
				bool countsAsRatedMatch = repeatMultiplier > 0.0;

				double matchupOffset = GetClassMatchupEloOffset(winner.CharacterClass.ID, loser.CharacterClass.ID);

				int winnerEloPreFight;
				int loserEloPreFight;
				double expectedWinProbability;
				int delta;

				// Deterministic lock ordering so two concurrent fights involving the same pair can't deadlock.
				bool winnerLocksFirst = string.CompareOrdinal(winner.Name, loser.Name) <= 0;
				object firstLock = winnerLocksFirst ? winnerElo : loserElo;
				object secondLock = winnerLocksFirst ? loserElo : (object) winnerElo;

				lock (firstLock)
				{
					lock (secondLock)
					{
						winnerEloPreFight = winnerElo.CurrentElo;
						loserEloPreFight = loserElo.CurrentElo;

						double effectiveWinner = GetEffectiveRating(winner, winnerEloPreFight) + matchupOffset;
						double effectiveLoser = GetEffectiveRating(loser, loserEloPreFight);
						expectedWinProbability = 1.0 / (1.0 + Math.Pow(10, (effectiveLoser - effectiveWinner) / 400.0));

						double effectiveK = (GetBaseKFactor(winnerElo.MatchesPlayed) + GetBaseKFactor(loserElo.MatchesPlayed)) / 2.0;
						delta = (int) Math.Round(effectiveK * (1.0 - expectedWinProbability) * repeatMultiplier);
						delta = Math.Max(0, Math.Min(delta, loserEloPreFight - MIN_ELO));

						if (delta > 0)
						{
							winnerElo.CurrentElo = winnerEloPreFight + delta;
							loserElo.CurrentElo = loserEloPreFight - delta;

							if (winnerElo.CurrentElo > winnerElo.PeakElo)
								winnerElo.PeakElo = winnerElo.CurrentElo;
						}

						if (countsAsRatedMatch)
						{
							winnerElo.MatchesPlayed++;
							loserElo.MatchesPlayed++;
						}

						if (delta > 0 || countsAsRatedMatch)
						{
							long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
							winnerElo.IsDirty = true;
							loserElo.IsDirty = true;
							winnerElo.LastUpdated = now;
							loserElo.LastUpdated = now;
						}
					}
				}

				if (countsAsRatedMatch)
				{
					// Calculate fairness weight based on level/RR disparities
					double fightWeight = CalculateFightFairnessWeight(winner, loser);
					UpdateClassMatchupStats(winner.CharacterClass.ID, loser.CharacterClass.ID, fightWeight);
				}

				return new EloFightResult
				{
					WinnerEloPreFight = winnerEloPreFight,
					WinnerEloPostFight = winnerEloPreFight + delta,
					WinnerEloChange = delta,
					LoserEloPreFight = loserEloPreFight,
					LoserEloPostFight = loserEloPreFight - delta,
					LoserEloChange = -delta,
					ExpectedWinProbability = expectedWinProbability
				};
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error processing fight between {winner.Name} and {loser.Name}: {ex.Message}", ex);
				return null;
			}
		}

		/// <summary>
		/// Rating a player is judged on: their ELO plus the rating equivalent of their realm rank and level.
		/// </summary>
		private static double GetEffectiveRating(GamePlayer player, int currentElo)
		{
			int realmRank = player.RealmLevel / 10 + 1;
			return currentElo + RR_ELO_PER_RANK * (realmRank - 1) + LEVEL_ELO_PER_LEVEL * (double) player.LevelToUse;
		}

		/// <summary>
		/// Converts the recorded win rate of the winner's class against the loser's class into a rating offset,
		/// shrunk towards zero while the sample is small. A favoured class is expected to win, so it gains less.
		/// </summary>
		private static double GetClassMatchupEloOffset(int winnerClassId, int loserClassId)
		{
			if (winnerClassId == loserClassId)
				return 0.0;

			int classA = Math.Min(winnerClassId, loserClassId);
			int classB = Math.Max(winnerClassId, loserClassId);

			if (!_classMatchupCache.TryGetValue($"{classA}_{classB}", out var matchupData))
				return 0.0;

			double totalMatches;
			double classAScore;

			lock (matchupData)
			{
				totalMatches = matchupData.TotalMatches;
				classAScore = matchupData.ClassAScore;
			}

			if (totalMatches <= 0.0)
				return 0.0;

			double winRate = classAScore / totalMatches;

			if (winnerClassId != classA)
				winRate = 1.0 - winRate;

			winRate = Math.Clamp(winRate, MATCHUP_MIN_WIN_RATE, MATCHUP_MAX_WIN_RATE);

			double rawOffset = 400.0 * Math.Log10(winRate / (1.0 - winRate));
			double offset = rawOffset * (totalMatches / (totalMatches + MATCHUP_CONFIDENCE_SAMPLES));
			return Math.Clamp(offset, -MATCHUP_MAX_ELO_OFFSET, MATCHUP_MAX_ELO_OFFSET);
		}

		/// <summary>
		/// Diminishing returns for the same two players fighting repeatedly inside a sliding window.
		/// </summary>
		private static double GetRepeatPairMultiplier(string winnerName, string loserName)
		{
			CleanupRepeatPairs();

			string key = string.CompareOrdinal(winnerName, loserName) <= 0
				? $"{winnerName}|{loserName}"
				: $"{loserName}|{winnerName}";

			var pairData = _repeatPairCache.GetOrAdd(key, _ => new RepeatPairData());
			DateTime now = DateTime.UtcNow;
			int occurrence;

			lock (pairData)
			{
				if (now - pairData.WindowStart >= REPEAT_PAIR_WINDOW)
				{
					pairData.WindowStart = now;
					pairData.Count = 0;
				}

				pairData.Count++;
				occurrence = pairData.Count;
			}

			return occurrence switch
			{
				1 => 1.0,
				2 => 0.5,
				3 => 0.25,
				_ => 0.0
			};
		}

		private static void CleanupRepeatPairs()
		{
			long lastCleanup = Interlocked.Read(ref _lastRepeatPairCleanupTicks);
			DateTime now = DateTime.UtcNow;

			if (now.Ticks - lastCleanup < REPEAT_PAIR_WINDOW.Ticks)
				return;

			if (Interlocked.CompareExchange(ref _lastRepeatPairCleanupTicks, now.Ticks, lastCleanup) != lastCleanup)
				return;

			foreach (var pair in _repeatPairCache)
			{
				bool expired;

				lock (pair.Value)
					expired = now - pair.Value.WindowStart >= REPEAT_PAIR_WINDOW;

				if (expired)
					_repeatPairCache.TryRemove(pair.Key, out _);
			}
		}

		private int GetBaseKFactor(int matchesPlayed)
		{
			if (matchesPlayed < MATCHES_THRESHOLD_NEW)
				return BASE_K_NEW_PLAYER;
			else if (matchesPlayed < MATCHES_THRESHOLD_INTERMEDIATE)
				return BASE_K_INTERMEDIATE;
			else
				return BASE_K_ESTABLISHED;
		}

		private double CalculateFightFairnessWeight(GamePlayer winner, GamePlayer loser)
		{
			double weight = 1.0;

			// Level difference exponential penalty
			int levelDiff = Math.Abs(winner.LevelToUse - loser.LevelToUse);
			if (levelDiff > 0)
			{
				double levelWeight = Math.Exp(-levelDiff * 0.1);
				weight *= levelWeight;
			}

			// Realm Rank difference exponential penalty
			int rrDiff = Math.Abs(winner.RealmLevel / 10 - loser.RealmLevel / 10);
			if (rrDiff > 0)
			{
				double rrWeight = Math.Exp(-rrDiff * 0.15);
				weight *= rrWeight;
			}

			return Math.Max(0.05, weight);
		}

		private void UpdateClassMatchupStats(int winnerClassId, int loserClassId, double fightWeight)
		{
			// Mirror matches carry no balance information and would credit ClassA with every win.
			if (winnerClassId == loserClassId)
				return;

			try
			{
				int classA = Math.Min(winnerClassId, loserClassId);
				int classB = Math.Max(winnerClassId, loserClassId);
				string cacheKey = $"{classA}_{classB}";

				var matchupData = _classMatchupCache.GetOrAdd(cacheKey, _ => new DbClassMatchupStats
				{
					ClassAId = classA,
					ClassBId = classB,
					ClassAScore = 0.0,
					ClassBScore = 0.0,
					TotalMatches = 0.0,
					LastUpdated = DateTime.UtcNow
				});

				lock (matchupData)
				{
					// Weighted update: fair fights contribute full weight, unfair fights contribute less
					bool winnerIsClassA = (winnerClassId == classA);
					if (winnerIsClassA)
						matchupData.ClassAScore += fightWeight;
					else
						matchupData.ClassBScore += fightWeight;

					matchupData.TotalMatches += fightWeight;
					matchupData.LastUpdated = DateTime.UtcNow;
					matchupData.Dirty = true;
				}
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error updating class matchup stats: {ex.Message}", ex);
			}
		}

		/// <summary>
		/// Saves dirty class matchup statistics to the database
		/// Called during periodic server saves
		/// </summary>
		/// <returns>Number of matchup records saved</returns>
		public static int SaveClassMatchups()
		{
			if (!Properties.ENABLE_ELO_RATING_SYSTEM)
				return 0;

			int count = 0;

			try
			{
				foreach (var matchup in _classMatchupCache.Values)
				{
					lock (matchup)
					{
						if (!matchup.Dirty)
							continue;

						// New objects have MatchupStatsID == 0 (auto-increment primary key)
						if (matchup.MatchupStatsID == 0)
							GameServer.Database.AddObject(matchup);
						else
							GameServer.Database.SaveObject(matchup);
					}

					count++;
				}

				if (count > 0 && log.IsDebugEnabled)
					log.Debug($"EloRatingService: Saved {count} class matchup records");
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error saving class matchups: {ex.Message}", ex);
			}

			return count;
		}

		private class PlayerEloData
		{
			public int CurrentElo { get; set; } = DEFAULT_ELO;
			public int MatchesPlayed { get; set; } = 0;
			public int PeakElo { get; set; } = DEFAULT_ELO;
			public long LastUpdated { get; set; }
			public bool IsDirty { get; set; } = false;
		}

		private class RepeatPairData
		{
			public int Count { get; set; }
			public DateTime WindowStart { get; set; } = DateTime.UtcNow;
		}
	}

	public class EloFightResult
	{
		public int WinnerEloPreFight { get; set; }
		public int WinnerEloPostFight { get; set; }
		public int WinnerEloChange { get; set; }
		public int LoserEloPreFight { get; set; }
		public int LoserEloPostFight { get; set; }
		public int LoserEloChange { get; set; }
		public double ExpectedWinProbability { get; set; }
	}
}
