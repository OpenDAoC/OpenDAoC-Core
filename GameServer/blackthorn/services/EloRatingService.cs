using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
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

		private const int MIN_MATCHUP_SAMPLE_SIZE = 20;     // Minimum fights to trust matchup data
		private const double MATCHUP_MULTIPLIER_MIN = 0.8;
		private const double MATCHUP_MULTIPLIER_MAX = 1.5;

		private const long MATCHUP_SAVE_INTERVAL_MS = 300000; // 5 minutes
		private static long _lastMatchupSaveTick = 0;

		public static EloRatingService Instance { get; private set; }

		private static readonly ConcurrentDictionary<string, PlayerEloData> _playerEloCache = new();
		private static readonly ConcurrentDictionary<string, ClassMatchupData> _classMatchupCache = new();

		static EloRatingService()
		{
			Instance = new EloRatingService();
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
					_classMatchupCache[cacheKey] = new ClassMatchupData
					{
						ClassAId = matchup.ClassAId,
						ClassBId = matchup.ClassBId,
						ClassAScore = matchup.ClassAScore,
						ClassBScore = matchup.ClassBScore,
						TotalMatches = matchup.TotalMatches,
						IsDirty = false
					};
				}

				log.Info($"EloRatingService initialized: Loaded {_classMatchupCache.Count} class matchups");
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error loading class matchups: {ex.Message}", ex);
			}

			return true;
		}

		public override void Tick()
		{
			if (!Properties.ENABLE_ELO_RATING_SYSTEM)
				return;

			long now = GameLoop.GameLoopTime;
			if (now - _lastMatchupSaveTick < MATCHUP_SAVE_INTERVAL_MS)
				return;

			try
			{
				foreach (var kvp in _classMatchupCache.Where(m => m.Value.IsDirty))
				{
					var matchup = kvp.Value;

					var dbMatchup = DOLDB<DbClassMatchupStats>.SelectObject(
						DB.Column("ClassAId").IsEqualTo(matchup.ClassAId)
						  .And(DB.Column("ClassBId").IsEqualTo(matchup.ClassBId))
					);

					if (dbMatchup == null)
					{
						dbMatchup = new DbClassMatchupStats
						{
							ClassAId = matchup.ClassAId,
							ClassBId = matchup.ClassBId,
							ClassAScore = matchup.ClassAScore,
							ClassBScore = matchup.ClassBScore,
							TotalMatches = matchup.TotalMatches,
							LastUpdated = DateTime.UtcNow
						};
						GameServer.Database.AddObject(dbMatchup);
					}
					else
					{
						dbMatchup.ClassAScore = matchup.ClassAScore;
						dbMatchup.ClassBScore = matchup.ClassBScore;
						dbMatchup.TotalMatches = matchup.TotalMatches;
						dbMatchup.LastUpdated = DateTime.UtcNow;
						GameServer.Database.SaveObject(dbMatchup);
					}

					matchup.IsDirty = false;
				}
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error saving class matchups: {ex.Message}", ex);
			}

			_lastMatchupSaveTick = now;
		}

		public void LoadPlayerElo(GamePlayer player)
		{
            
			if (player == null)
				return;

			if (_playerEloCache.ContainsKey(player.Name))
				return;

			try
			{
				var eloParam = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(
					DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)
					  .And(DB.Column("KeyName").IsEqualTo("PvP_ELO_Rating"))
				);

				var matchesParam = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(
					DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)
					  .And(DB.Column("KeyName").IsEqualTo("PvP_ELO_Matches"))
				);

				var peakParam = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(
					DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId)
					  .And(DB.Column("KeyName").IsEqualTo("PvP_ELO_PeakRating"))
				);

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

			if (!_playerEloCache.TryGetValue(player.Name, out var eloData) || !eloData.IsDirty)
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
				if (!_playerEloCache.TryGetValue(winner.Name, out var winnerElo))
				{
					winnerElo = new PlayerEloData { CurrentElo = DEFAULT_ELO, MatchesPlayed = 0, PeakElo = DEFAULT_ELO };
					_playerEloCache[winner.Name] = winnerElo;
				}

				if (!_playerEloCache.TryGetValue(loser.Name, out var loserElo))
				{
					loserElo = new PlayerEloData { CurrentElo = DEFAULT_ELO, MatchesPlayed = 0, PeakElo = DEFAULT_ELO };
					_playerEloCache[loser.Name] = loserElo;
				}

				int winnerEloPreFight = winnerElo.CurrentElo;
				int loserEloPreFight = loserElo.CurrentElo;

				double expectedWinProbability = CalculateExpectedScore(winnerEloPreFight, loserEloPreFight);

				int winnerBaseK = GetBaseKFactor(winnerElo.MatchesPlayed);
				int loserBaseK = GetBaseKFactor(loserElo.MatchesPlayed);

				// Calculate separate multipliers for winner and loser (opposite sides of matchup)
				double winnerMultiplier = GetMatchupDifficultyMultiplier(
					winner.CharacterClass.ID,
					loser.CharacterClass.ID,
					true
				);

				double loserMultiplier = GetMatchupDifficultyMultiplier(
					winner.CharacterClass.ID,
					loser.CharacterClass.ID,
					false
				);

				double winnerK = winnerBaseK * winnerMultiplier;
				double loserK = loserBaseK * loserMultiplier;

				int winnerEloChange = CalculateEloChange(winnerK, 1.0, expectedWinProbability);
				int loserEloChange = CalculateEloChange(loserK, 0.0, 1.0 - expectedWinProbability);

				winnerElo.CurrentElo = Math.Max(MIN_ELO, winnerElo.CurrentElo + winnerEloChange);
				loserElo.CurrentElo = Math.Max(MIN_ELO, loserElo.CurrentElo + loserEloChange);

				winnerElo.MatchesPlayed++;
				loserElo.MatchesPlayed++;

				if (winnerElo.CurrentElo > winnerElo.PeakElo)
					winnerElo.PeakElo = winnerElo.CurrentElo;

				winnerElo.IsDirty = true;
				loserElo.IsDirty = true;
				winnerElo.LastUpdated = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
				loserElo.LastUpdated = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

				// Calculate fairness weight based on level/RR disparities
				double fightWeight = CalculateFightFairnessWeight(winner, loser);
				UpdateClassMatchupStats(winner.CharacterClass.ID, loser.CharacterClass.ID, fightWeight);

				return new EloFightResult
				{
					WinnerEloPreFight = winnerEloPreFight,
					WinnerEloPostFight = winnerElo.CurrentElo,
					WinnerEloChange = winnerEloChange,
					LoserEloPreFight = loserEloPreFight,
					LoserEloPostFight = loserElo.CurrentElo,
					LoserEloChange = loserEloChange,
					ExpectedWinProbability = expectedWinProbability,
					MatchupDifficultyMultiplier = winnerMultiplier
				};
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error processing fight between {winner.Name} and {loser.Name}: {ex.Message}", ex);
				return null;
			}
		}

		private double CalculateExpectedScore(int ratingA, int ratingB)
		{
			return 1.0 / (1.0 + Math.Pow(10, (ratingB - ratingA) / 400.0));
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

		private int CalculateEloChange(double kFactor, double actualScore, double expectedScore)
		{
			return (int)Math.Round(kFactor * (actualScore - expectedScore));
		}

		// Underdog classes get higher K, favorites get lower K
		private double GetMatchupDifficultyMultiplier(int winnerClassId, int loserClassId, bool isWinner)
		{
			// Normalize: classA is always lower ID
			int classA = Math.Min(winnerClassId, loserClassId);
			int classB = Math.Max(winnerClassId, loserClassId);
			string cacheKey = $"{classA}_{classB}";

			if (!_classMatchupCache.TryGetValue(cacheKey, out var matchupData))
			{
				matchupData = new ClassMatchupData
				{
					ClassAId = classA,
					ClassBId = classB,
					ClassAScore = 0.0,
					ClassBScore = 0.0,
					TotalMatches = 0.0,
					IsDirty = false
				};
				_classMatchupCache[cacheKey] = matchupData;
			}

			if (matchupData.TotalMatches < MIN_MATCHUP_SAMPLE_SIZE)
				return 1.0;

			double classAWinRate = (double)matchupData.ClassAScore / matchupData.TotalMatches;

			bool playerIsClassA = (isWinner ? winnerClassId : loserClassId) == classA;
			double playerClassWinRate = playerIsClassA ? classAWinRate : (1.0 - classAWinRate);

			double multiplier;
			if (playerClassWinRate < 0.4)
				multiplier = 1.0 + ((0.5 - playerClassWinRate) * 1.0); // Underdog
			else if (playerClassWinRate > 0.6)
				multiplier = 1.0 - ((playerClassWinRate - 0.5) * 0.4); // Favorite
			else
				multiplier = 1.0; // Balanced

			return Math.Clamp(multiplier, MATCHUP_MULTIPLIER_MIN, MATCHUP_MULTIPLIER_MAX);
		}

		private double CalculateFightFairnessWeight(GamePlayer winner, GamePlayer loser)
		{
			double weight = 1.0;

			// Level difference exponential penalty
			int levelDiff = Math.Abs(winner.Level - loser.Level);
			if (levelDiff > 0)
			{
				double levelWeight = Math.Exp(-levelDiff * 0.1);
				weight *= levelWeight;
			}

			// Realm Rank difference exponential penalty
			int rrDiff = Math.Abs(winner.RealmLevel - loser.RealmLevel);
			if (rrDiff > 0)
			{
				double rrWeight = Math.Exp(-rrDiff * 0.05);
				weight *= rrWeight;
			}

			return Math.Max(0.05, weight);
		}

		private void UpdateClassMatchupStats(int winnerClassId, int loserClassId, double fightWeight)
		{
			try
			{
				int classA = Math.Min(winnerClassId, loserClassId);
				int classB = Math.Max(winnerClassId, loserClassId);
				string cacheKey = $"{classA}_{classB}";

				if (!_classMatchupCache.TryGetValue(cacheKey, out var matchupData))
				{
					matchupData = new ClassMatchupData
					{
						ClassAId = classA,
						ClassBId = classB,
						ClassAScore = 0.0,
						ClassBScore = 0.0,
						TotalMatches = 0.0,
						IsDirty = false
					};
					_classMatchupCache[cacheKey] = matchupData;
				}

				// Weighted update: fair fights contribute full weight, unfair fights contribute less
				bool winnerIsClassA = (winnerClassId == classA);
				if (winnerIsClassA)
					matchupData.ClassAScore += fightWeight;
				else
					matchupData.ClassBScore += fightWeight;

				matchupData.TotalMatches += fightWeight;
				matchupData.IsDirty = true;
			}
			catch (Exception ex)
			{
				log.Error($"EloRatingService: Error updating class matchup stats: {ex.Message}", ex);
			}
		}

		private class PlayerEloData
		{
			public int CurrentElo { get; set; } = DEFAULT_ELO;
			public int MatchesPlayed { get; set; } = 0;
			public int PeakElo { get; set; } = DEFAULT_ELO;
			public long LastUpdated { get; set; }
			public bool IsDirty { get; set; } = false;
		}

		private class ClassMatchupData
		{
			public int ClassAId { get; set; }
			public int ClassBId { get; set; }
			public double ClassAScore { get; set; }
			public double ClassBScore { get; set; }
			public double TotalMatches { get; set; }
			public bool IsDirty { get; set; } = false;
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
		public double MatchupDifficultyMultiplier { get; set; }
	}
}
