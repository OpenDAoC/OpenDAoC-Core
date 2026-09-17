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
    /// Owns predator combat reputation: the in-memory ladder records, their persistence and the win/loss credit.
    /// </summary>
    public static class PredatorReputation
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly Dictionary<string, CombatReputation> _combatReputations = new();
        // Reuse records loaded on login so periodic saves do not query before every update.
        private static readonly Dictionary<string, DbPredatorProgression> _progressionRecords = new();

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
        /// Load predator progression data from database when player enters world
        /// </summary>
        public static void LoadProgression(GamePlayer player)
        {
            try
            {
                var dbProgression = GameServer.Database.SelectObject<DbPredatorProgression>(
                    DB.Column("PlayerName").IsEqualTo(player.Name)
                    .And(DB.Column("Realm").IsEqualTo((int)player.Realm)));
                string key = $"{player.Name}_{player.Realm}";

                dbProgression ??= new DbPredatorProgression
                {
                    PlayerName = player.Name,
                    Realm = (int)player.Realm
                };

                lock (_reputationsLock)
                {
                    _progressionRecords[key] = dbProgression;

                    if (dbProgression.IsPersisted)
                    {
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
                        log.Info($"[PREDATOR] Loaded progression for {player.Name}: Rank {reputation.GetCurrentRank()}, {reputation.TotalKills} kills");
                    }
                    else
                    {
                        log.Debug($"[PREDATOR] No existing progression found for {player.Name}, will create on first activity");
                    }
                }
            }
            catch (Exception e)
            {
                log.Error($"[PREDATOR] Failed to load progression for {player.Name}: {e.Message}", e);
            }
        }

        /// <summary>
        /// Save predator progression data to database when player leaves world or after significant changes
        /// </summary>
        public static void SaveProgression(GamePlayer player)
        {
            try
            {
                string key = $"{player.Name}_{player.Realm}";
                CombatReputation reputation;
                DbPredatorProgression dbProgression;

                lock (_reputationsLock)
                {
                    if (!_combatReputations.TryGetValue(key, out reputation))
                    {
                        // No reputation data to save
                        return;
                    }

                    _progressionRecords.TryGetValue(key, out dbProgression);
                }

                // Defensive fallback for callers that save without a successful load.
                if (dbProgression == null)
                {
                    dbProgression = GameServer.Database.SelectObject<DbPredatorProgression>(
                        DB.Column("PlayerName").IsEqualTo(player.Name)
                        .And(DB.Column("Realm").IsEqualTo((int)player.Realm))) ?? new DbPredatorProgression
                    {
                        PlayerName = player.Name,
                        Realm = (int)player.Realm
                    };

                    lock (_reputationsLock)
                    {
                        if (_progressionRecords.TryGetValue(key, out DbPredatorProgression cachedProgression))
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
                    log.Debug($"[PREDATOR] Updated progression for {player.Name}: Rank {reputation.GetCurrentRank()}, {reputation.TotalKills} kills");
                }
                else
                {
                    GameServer.Database.AddObject(dbProgression);
                    log.Info($"[PREDATOR] Created progression record for {player.Name}: Rank {reputation.GetCurrentRank()}, {reputation.TotalKills} kills");
                }

                if (!PredatorHuntState.PlayerIsActive(player) && !PredatorHuntState.IsPlayerQueued(player))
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
                log.Error($"[PREDATOR] Failed to save progression for {player.Name}: {e.Message}", e);
            }
        }

        public static void CleanupSessionData(GamePlayer player)
        {
            PredatorCallingCards.ClearSession(player);

            if (!PredatorHuntState.PlayerIsActive(player) && !PredatorHuntState.IsPlayerQueued(player))
            {
                PredatorRewards.ClearSessionStats(player);
            }
        }

        /// <summary>
        /// Validate that this was a legitimate 1v1 fight between predator and prey
        /// Allows pets and NPCs, but rejects if other players were involved
        /// </summary>
        private static bool IsValid1v1Fight(GamePlayer predator, GamePlayer prey)
        {
            var involvedPlayers = new HashSet<string>();

            // Use combat session participants (already filters out NPCs/pets)
            foreach (var participant in prey.GetCombatSessionParticipants())
            {
                involvedPlayers.Add(participant.Name);
            }

            foreach (var participant in predator.GetCombatSessionParticipants())
            {
                involvedPlayers.Add(participant.Name);
            }

            // Valid 1v1 means exactly 2 players involved: predator and prey
            return involvedPlayers.Count == 2 &&
                   involvedPlayers.Contains(predator.Name) &&
                   involvedPlayers.Contains(prey.Name);
        }

        public static void UpdateCombatReputation(GamePlayer predator, GamePlayer prey, bool predatorWon)
        {
            var predatorRep = GetOrCreateReputation(predator);
            var preyRep = GetOrCreateReputation(prey);

            // Validate this was a true 1v1 fight (no other players involved)
            // Pets and NPCs are allowed and won't invalidate the fight
            bool isValid1v1 = IsValid1v1Fight(predator, prey);

            GamePlayer winner = predatorWon ? predator : prey;
            GamePlayer loser = predatorWon ? prey : predator;

            if (isValid1v1)
            {
                var rated = PredatorEngagement.SkillModel.Rate([PredatorEngagement.BuildTeam(new[] { winner }), PredatorEngagement.BuildTeam(new[] { loser })]).ToList();

                if (rated.Count >= 2)
                {
                    PredatorEngagement.WriteBackRatings(new[] { winner }, rated[0].Players);
                    PredatorEngagement.WriteBackRatings(new[] { loser }, rated[1].Players);
                }
            }

            if (predatorWon)
            {
                if (isValid1v1)
                {
                    CreditWin(predator, true);
                    CreditLoss(prey);
                }
                else
                {
                    // ABUSE DETECTION: Predator won but it wasn't a fair 1v1
                    // Track this as potential ganking/abuse by the predator
                    predatorRep.SuccessfulHunts++;
                    preyRep.KillStreak = 0;
                    PredatorAbuseTracker.TrackSuspiciousKill(predator, prey);
                }

                log.Info($"[PREDATOR] Reputation updated: {predator.Name} successful hunt (Total: {predatorRep.TotalKills}, Rank: {predatorRep.GetCurrentRank()}, Streak: {predatorRep.KillStreak}, Valid1v1: {isValid1v1})");
            }
            else
            {
                if (isValid1v1)
                {
                    CreditWin(prey, false);
                    CreditLoss(predator);
                }
                else
                {
                    // ABUSE DETECTION: Prey won but it wasn't a fair 1v1
                    // Track this as potential ganking/abuse by the prey
                    predatorRep.KillStreak = 0;
                    PredatorAbuseTracker.TrackSuspiciousKill(prey, predator);
                }

                log.Info($"[PREDATOR] Reputation updated: {prey.Name} defensive victory (Total: {preyRep.TotalKills}, Rank: {preyRep.GetCurrentRank()}, Streak: {preyRep.KillStreak}, Valid1v1: {isValid1v1})");
            }
        }

        /// <summary>
        /// Rank ladder credit for a winner. asPredator marks the hunting side, which also banks a successful hunt.
        /// </summary>
        internal static void CreditWin(GamePlayer player, bool asPredator)
        {
            var rep = GetOrCreateReputation(player);
            bool firstWin = rep.TotalKills == 0;
            var previousRank = rep.GetCurrentRank();

            if (asPredator)
                rep.SuccessfulHunts++;

            rep.TotalKills++;
            rep.KillStreak++;
            rep.BestStreak = Math.Max(rep.BestStreak, rep.KillStreak);

            var cycleStats = PredatorRewards.GetOrCreateCycleStats(player);
            cycleStats.KillsThisCycle++;
            cycleStats.ValidParticipationsThisCycle++;

            var newRank = rep.GetCurrentRank();

            if (firstWin && player is BTPlayer btFirstWin)
            {
                btFirstWin.AddTitle(new DOL.GS.PlayerTitles.PredatorTitle());
                btFirstWin.Out.SendMessage(
                    $"You have unlocked the Predator title: {rep.GetRankTitle()}!",
                    eChatType.CT_ScreenCenterSmaller,
                    eChatLoc.CL_SystemWindow);
            }
            else if (newRank > previousRank && player is BTPlayer btRankUp)
            {
                btRankUp.Out.SendMessage(
                    $"You have advanced to rank {(int)newRank}: {rep.GetRankTitle()}!",
                    eChatType.CT_ScreenCenterSmaller,
                    eChatLoc.CL_SystemWindow);
                log.Info($"[PREDATOR] {player.Name} advanced to rank {(int)newRank}: {rep.GetRankTitle()}");
            }
        }

        internal static void CreditLoss(GamePlayer player)
        {
            var rep = GetOrCreateReputation(player);
            rep.TotalDeaths++;
            rep.KillStreak = 0;

            PredatorRewards.GetOrCreateCycleStats(player).ValidParticipationsThisCycle++;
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

            return PredatorEngagement.SkillModel.Rating(reputation.SkillMu, reputation.SkillSigma).Ordinal;
        }

        public static IList<string> GetReputationStatus(GamePlayer player)
        {
            var result = new List<string>();

            // Permission check for non-admin players
            if (!PredatorHuntState.PlayerIsActive(player) && !PredatorHuntState.IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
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
