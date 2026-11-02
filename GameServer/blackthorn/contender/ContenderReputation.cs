using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.PacketHandler;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Owns contender combat reputation: the in-memory ladder records, their persistence and the win/loss credit.
    /// </summary>
    public static class ContenderReputation
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly Dictionary<string, CombatReputation> _combatReputations = new();
        // Reuse records loaded on login so periodic saves do not query before every update.
        private static readonly Dictionary<string, DbContenderProgression> _progressionRecords = new();

        private static readonly Lock _reputationsLock = new();

        public static CombatReputation GetOrCreateReputation(GamePlayer player)
        {
            string key = $"{player.Name}_{player.Realm}";
            lock (_reputationsLock)
            {
                if (!_combatReputations.ContainsKey(key))
                {
                    _combatReputations[key] = new CombatReputation(player.Name, player.Realm);
                }
                _combatReputations[key].LastActiveTime = GameLoop.GameLoopTime;
                return _combatReputations[key];
            }
        }

        /// <summary>
        /// Load contender progression data from database when player enters world
        /// </summary>
        public static void LoadProgression(GamePlayer player)
        {
            LoadProgression(player, null, true);
        }

        /// <summary>
        /// Same as <see cref="LoadProgression(GamePlayer)"/> with the row already read (null when there is none).
        /// </summary>
        public static void LoadProgression(GamePlayer player, DbContenderProgression dbProgression)
        {
            LoadProgression(player, dbProgression, false);
        }

        private static void LoadProgression(GamePlayer player, DbContenderProgression dbProgression, bool readFromDatabase)
        {
            try
            {
                if (readFromDatabase)
                {
                    dbProgression = GameServer.Database.SelectObject<DbContenderProgression>(
                        DB.Column("PlayerName").IsEqualTo(player.Name)
                        .And(DB.Column("Realm").IsEqualTo((int)player.Realm)));
                }

                string key = $"{player.Name}_{player.Realm}";

                dbProgression ??= new DbContenderProgression
                {
                    PlayerName = player.Name,
                    Realm = (int)player.Realm
                };

                lock (_reputationsLock)
                {
                    if (dbProgression.IsPersisted)
                    {
                        _progressionRecords[key] = dbProgression;

                        // Create reputation object from database data
                        var reputation = new CombatReputation(player.Name, player.Realm)
                        {
                            SuccessfulHunts = dbProgression.SuccessfulHunts,
                            KillStreak = dbProgression.KillStreak,
                            BestStreak = dbProgression.BestStreak,
                            TotalKills = dbProgression.TotalKills,
                            TotalDeaths = dbProgression.TotalDeaths,
                            LastActiveTime = dbProgression.LastActiveTime,
                            SelectedCallingCard = dbProgression.SelectedCallingCard
                        };

                        if (dbProgression.SkillSigma > 0)
                        {
                            reputation.SkillMu = dbProgression.SkillMu;
                            reputation.SkillSigma = dbProgression.SkillSigma;
                        }

                        _combatReputations[key] = reputation;
                        log.Info($"[CONTENDER] Loaded progression for {player.Name}: Rank {reputation.GetCurrentRank()}, {reputation.TotalKills} kills");
                    }
                    else
                    {
                        // A character can be reloaded after its progression row was removed.
                        // Do not leave the previous in-memory row attached to that key.
                        _progressionRecords.Remove(key);
                        log.Debug($"[CONTENDER] No existing progression found for {player.Name}, will create on first activity");
                    }
                }
            }
            catch (Exception e)
            {
                log.Error($"[CONTENDER] Failed to load progression for {player.Name}: {e.Message}", e);
            }
        }

        /// <summary>
        /// Save contender progression data to database when player leaves world or after significant changes
        /// </summary>
        public static void SaveProgression(GamePlayer player)
        {
            try
            {
                string key = $"{player.Name}_{player.Realm}";
                CombatReputation reputation;
                DbContenderProgression dbProgression;

                lock (_reputationsLock)
                {
                    if (!_combatReputations.TryGetValue(key, out reputation))
                    {
                        // No reputation data to save
                        _progressionRecords.Remove(key);
                        return;
                    }

                    _progressionRecords.TryGetValue(key, out dbProgression);
                }

                // Defensive fallback for callers that save without a successful load.
                if (dbProgression == null)
                {
                    dbProgression = GameServer.Database.SelectObject<DbContenderProgression>(
                        DB.Column("PlayerName").IsEqualTo(player.Name)
                        .And(DB.Column("Realm").IsEqualTo((int)player.Realm))) ?? new DbContenderProgression
                    {
                        PlayerName = player.Name,
                        Realm = (int)player.Realm
                    };

                    lock (_reputationsLock)
                    {
                        if (_progressionRecords.TryGetValue(key, out DbContenderProgression cachedProgression))
                            dbProgression = cachedProgression;
                        else
                            _progressionRecords[key] = dbProgression;
                    }
                }

                // Update all fields
                dbProgression.SuccessfulHunts = reputation.SuccessfulHunts;
                dbProgression.KillStreak = reputation.KillStreak;
                dbProgression.BestStreak = reputation.BestStreak;
                dbProgression.TotalKills = reputation.TotalKills;
                dbProgression.TotalDeaths = reputation.TotalDeaths;
                dbProgression.LastActiveTime = reputation.LastActiveTime;
                dbProgression.SelectedCallingCard = reputation.SelectedCallingCard ?? "";
                dbProgression.SkillMu = reputation.SkillMu;
                dbProgression.SkillSigma = reputation.SkillSigma;

                // Save or add to database
                if (dbProgression.IsPersisted)
                {
                    GameServer.Database.SaveObject(dbProgression);
                    log.Debug($"[CONTENDER] Updated progression for {player.Name}: Rank {reputation.GetCurrentRank()}, {reputation.TotalKills} kills");
                }
                else
                {
                    GameServer.Database.AddObject(dbProgression);
                    log.Info($"[CONTENDER] Created progression record for {player.Name}: Rank {reputation.GetCurrentRank()}, {reputation.TotalKills} kills");
                }

                if (!ContenderHuntState.PlayerIsActive(player) && !ContenderHuntState.IsPlayerQueued(player))
                {
                    lock (_reputationsLock)
                    {
                        _combatReputations.Remove(key);
                        _progressionRecords.Remove(key);
                    }
                }
            }
            catch (Exception e)
            {
                log.Error($"[CONTENDER] Failed to save progression for {player.Name}: {e.Message}", e);
            }
        }

        public static void CleanupSessionData(GamePlayer player)
        {
            ContenderCallingCards.ClearSession(player);

            if (!ContenderHuntState.PlayerIsActive(player) && !ContenderHuntState.IsPlayerQueued(player))
            {
                ContenderRewards.ClearSessionStats(player);
            }
        }

        /// <summary>
        /// Rank ladder credit for a solo kill. Only clean fights, with no outside involvement, are credited.
        /// </summary>
        public static void UpdateCombatReputation(GamePlayer contender, GamePlayer prey, bool contenderWon, bool clean)
        {
            GamePlayer winner = contenderWon ? contender : prey;
            GamePlayer loser = contenderWon ? prey : contender;

            if (clean)
            {
                CreditWin(winner, contenderWon);
                CreditLoss(loser);
            }

            var winnerRep = GetOrCreateReputation(winner);
            log.Info($"[CONTENDER] Reputation updated: {winner.Name} {(contenderWon ? "successful hunt" : "defensive victory")} (Total: {winnerRep.TotalKills}, Rank: {winnerRep.GetCurrentRank()}, Streak: {winnerRep.KillStreak}, Clean: {clean})");
        }

        /// <summary>
        /// Rank ladder credit for a winner. asContender marks the hunting side, which also banks a successful hunt.
        /// </summary>
        internal static void CreditWin(GamePlayer player, bool asContender)
        {
            var rep = GetOrCreateReputation(player);
            bool firstWin = rep.TotalKills == 0;
            var previousRank = rep.GetCurrentRank();

            if (asContender)
                rep.SuccessfulHunts++;

            rep.TotalKills++;
            rep.KillStreak++;
            rep.BestStreak = Math.Max(rep.BestStreak, rep.KillStreak);

            var cycleStats = ContenderRewards.GetOrCreateCycleStats(player);
            cycleStats.KillsThisCycle++;
            cycleStats.ValidParticipationsThisCycle++;

            var newRank = rep.GetCurrentRank();

            if (firstWin && player is BTPlayer btFirstWin)
            {
                btFirstWin.AddTitle(new DOL.GS.PlayerTitles.ContenderTitle());
                btFirstWin.Out.SendMessage(
                    $"You have unlocked the Contender title: {rep.GetRankTitle()}!",
                    eChatType.CT_ScreenCenterSmaller,
                    eChatLoc.CL_SystemWindow);
            }
            else if (newRank > previousRank && player is BTPlayer btRankUp)
            {
                btRankUp.Out.SendMessage(
                    $"You have advanced to rank {(int)newRank}: {rep.GetRankTitle()}!",
                    eChatType.CT_ScreenCenterSmaller,
                    eChatLoc.CL_SystemWindow);
                log.Info($"[CONTENDER] {player.Name} advanced to rank {(int)newRank}: {rep.GetRankTitle()}");
            }
        }

        internal static void CreditLoss(GamePlayer player)
        {
            var rep = GetOrCreateReputation(player);
            rep.TotalDeaths++;
            rep.KillStreak = 0;

            ContenderRewards.GetOrCreateCycleStats(player).ValidParticipationsThisCycle++;
        }

        public static double GetRankMultiplier(GamePlayer player)
        {
            var reputation = GetOrCreateReputation(player);
            return reputation.GetRankMultiplier();
        }

        public static string GetRankTitle(GamePlayer player)
        {
            var reputation = GetOrCreateReputation(player);
            return reputation.GetRankTitle();
        }

        /// <summary>
        /// The displayed skill number, OpenSkill's conservative ordinal of the player's mu/sigma.
        /// </summary>
        public static double GetSkillOrdinal(CombatReputation reputation)
        {
            if (reputation == null)
                return 0;

            return ContenderEngagement.SkillModel.Rating(reputation.SkillMu, reputation.SkillSigma).Ordinal;
        }

        public static IList<string> GetReputationStatus(GamePlayer player)
        {
            var result = new List<string>();

            // Permission check for non-admin players
            if (!ContenderHuntState.PlayerIsActive(player) && !ContenderHuntState.IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
            {
                result.Add("You must be participating to view combat reputation.");
                return result;
            }

            var reputation = GetOrCreateReputation(player);
            var currentRank = reputation.GetCurrentRank();
            var nextRankName = reputation.GetNextRankName();
            var killsToNext = reputation.GetKillsToNextRank();
            var progress = reputation.GetRankProgress();

            result.Add($"COMBAT REPUTATION - {reputation.GetRankTitle()}");
            result.Add($"");
            result.Add($"Rank: {(int)currentRank}/10 ({progress * 100:F1}%)");
            if (killsToNext > 0)
            {
                result.Add($"Next Rank: {nextRankName} ({killsToNext} kills needed)");
            }
            else
            {
                result.Add($"Status: Maximum Rank Achieved!");
            }
            result.Add($"");
            result.Add($"Total Kills: {reputation.TotalKills}");
            result.Add($"Total Deaths: {reputation.TotalDeaths}");
            result.Add($"K/D Ratio: {(reputation.TotalDeaths > 0 ? (double)reputation.TotalKills / reputation.TotalDeaths : reputation.TotalKills):F2}");
            result.Add($"");
            result.Add($"Successful Hunts: {reputation.SuccessfulHunts}");
            result.Add($"Kill Streak: {reputation.KillStreak}");
            result.Add($"Best Streak: {reputation.BestStreak}");
            result.Add($"");
            result.Add($"Current Calling Card:");
            result.Add($"\"{reputation.SelectedCallingCard ?? "Not set"}\"");

            return result;
        }
    }
}
