using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    public sealed class KeepSiegeService : GameServiceBase
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly Dictionary<int, KeepSiegePool> _keepPools = new();
        private static readonly Lock _poolLock = new();

        // _keepPools.Count, readable without the lock: hits and heals skip the pool lock when no siege is running.
        private static volatile int _poolCount;

        // Per-hit tracking asks which keep under siege is near the victim. That is a walk over every keep plus the
        // region's camps and posts, so each victim's answer is kept for a second.
        private const int NearbySiegeKeepCacheMs = 1000;
        private static readonly ConditionalWeakTable<GamePlayer, NearbySiegeKeep> _nearbySiegeKeeps = new();

        private sealed class NearbySiegeKeep
        {
            public long ExpiresAt;
            public ushort RegionId;
            public AbstractGameKeep Keep;
        }

        private static long _lastServiceTick = 0;
        private const int SERVICE_TICK_INTERVAL_MS = 1000;

        public static KeepSiegeService Instance { get; }

        static KeepSiegeService()
        {
            Instance = new();

            // Subscribe to keep capture events
            GameEventMgr.AddHandler(KeepEvent.KeepTaken, new DOLEventHandler(Instance.OnKeepCaptured));
            GameEventMgr.AddHandler(KeepEvent.KeepDefended, new DOLEventHandler(Instance.OnKeepDefended));
            log.Info("[KEEP SIEGE] Service initialized and subscribed to keep capture and defence events");
        }

        public override void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (_lastServiceTick + SERVICE_TICK_INTERVAL_MS > currentTime)
                return;

            _lastServiceTick = currentTime;

            SiegeControlAreaNotifications.Tick();

            List<KeepSiegePool> poolsToProcess;
            lock (_poolLock)
            {
                poolsToProcess = new List<KeepSiegePool>(_keepPools.Values);
            }

            foreach (var pool in poolsToProcess)
            {
                try
                {
                    ProcessSiegePool(pool, currentTime);
                }
                catch (Exception e)
                {
                    log.Error($"[KEEP SIEGE] Error processing siege pool for keep {pool.KeepID}: {e}");
                }
            }
        }

        private void ProcessSiegePool(KeepSiegePool pool, long currentTime)
        {
            if (!pool.IsActive)
                return;

            // Process defender tick (every 5 minutes)
            long tickIntervalMs = Properties.KEEP_SIEGE_DEFENDER_TICK_INTERVAL_MINUTES * 60 * 1000;
            if ((DateTime.UtcNow - pool.LastDefenderTickTime).TotalMilliseconds >= tickIntervalMs)
            {
                ProcessDefenderTick(pool);
                pool.LastDefenderTickTime = DateTime.UtcNow;
            }

            // Process inactivity decay
            ProcessInactivityDecay(pool);

            // Cleanup if pool is empty and inactive
            if (pool.CurrentPool <= 0 && (DateTime.UtcNow - pool.LastKillTime).TotalMinutes > 30)
            {
                lock (_poolLock)
                {
                    _keepPools.Remove(pool.KeepID);
                    _poolCount = _keepPools.Count;
                    log.Info($"[KEEP SIEGE] Cleaned up inactive pool for keep {pool.KeepID}");
                }
            }
        }

        private void ProcessDefenderTick(KeepSiegePool pool)
        {
            // Get the keep to find defenders
            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(pool.KeepID);
            if (keep == null)
            {
                pool.DefenderActivityThisTick.Clear();
                return;
            }

            bool isBattleground = IsBattlegroundKeep(keep);

            // Find all defenders in range
            var defenders = GetDefendersInRange(keep);

            // Skip if no defenders or no pool
            if (defenders.Count == 0 || pool.CurrentPool <= 0)
            {
                pool.DefenderActivityThisTick.Clear();
                return;
            }

            // Calculate kill activity multiplier (0.3x to 2.0x based on kills in last 5 minutes)
            int killsLast5Min = pool.GetKillsInLastMinutes(5);
            double killMultiplier = Math.Clamp(0.3 + (killsLast5Min * 0.15), 0.3, 2.0);

            // Calculate base reward for this tick - scales with pool and recent activity
            // Award 5% of current pool per tick, modulated by kill activity, divided among defenders
            int baseReward = (int)(pool.CurrentPool * 0.05 * killMultiplier) / defenders.Count;

            // Award each defender based on activity and RR
            foreach (var defender in defenders)
            {
                DefenderActivity activity = pool.DefenderActivityThisTick.GetValueOrDefault(defender.ObjectId, new DefenderActivity());

                double activityScore = activity.CalculateScore();
                double rrScalar = CalculateRealmRankScalar(defender);

                int finalReward = (int)(baseReward * activityScore * rrScalar);

                // Cap at 500 RP per tick per defender
                int tickCap = isBattleground ? (int)(500 * GetBgRewardScale(defender)) : 500;
                finalReward = Math.Min(finalReward, tickCap);

                if (finalReward > 0)
                {
                    defender.GainRealmPoints(finalReward, false);
                    defender.Out.SendMessage(
                        $"Keep defense: {finalReward} RP (Pool: {pool.CurrentPool}, Kills: {killsLast5Min}, Activity: {activityScore:F2}x, RR: {rrScalar:F2}x)",
                        eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                }
            }

            // Reset activity tracking for next tick
            pool.DefenderActivityThisTick.Clear();

            pool.CurrentPool = Math.Max(0, pool.CurrentPool - pool.CurrentPool * Properties.KEEP_SIEGE_TICK_POOL_DRAIN_PERCENT / 100);

            log.Debug($"[KEEP SIEGE] Defender tick for keep {pool.KeepID}: {defenders.Count} defenders, {baseReward} base RP, pool: {pool.CurrentPool}, kills: {killsLast5Min}, multiplier: {killMultiplier:F2}x");
        }

        private List<GamePlayer> GetDefendersInRange(AbstractGameKeep keep)
        {
            var defenders = new List<GamePlayer>();

            GameSupplyCamp linkedCamp = SupplyCampService.Instance.GetCampLinkedToKeep(keep.KeepID);
            List<GameScoutingPost> linkedPosts = ScoutingPostService.Instance.GetPostsLinkedToKeep(keep.KeepID);

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player.Realm != keep.Realm)
                    continue;

                if (player.CurrentRegionID != keep.Region)
                    continue;

                int distance = player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z));
                if (distance <= Properties.KEEP_SIEGE_RADIUS)
                {
                    defenders.Add(player);
                    continue;
                }

                if (IsNearLinkedCampOrPost(player, linkedCamp, linkedPosts))
                    defenders.Add(player);
            }

            return defenders;
        }

        private static bool IsNearLinkedCampOrPost(GamePlayer player, GameSupplyCamp camp, List<GameScoutingPost> posts)
        {
            if (camp != null && player.CurrentRegionID == camp.CurrentRegionID && player.GetDistanceTo(camp) <= Properties.CAMP_SIEGE_RADIUS)
                return true;

            foreach (GameScoutingPost post in posts)
            {
                if (player.CurrentRegionID == post.CurrentRegionID && player.GetDistanceTo(post) <= Properties.CAMP_SIEGE_RADIUS)
                    return true;
            }

            return false;
        }

        private void ProcessInactivityDecay(KeepSiegePool pool)
        {
            TimeSpan timeSinceLastKill = DateTime.UtcNow - pool.LastKillTime;
            int graceMinutes = Properties.KEEP_SIEGE_INACTIVITY_GRACE_MINUTES;
            int decayMinutes = Properties.KEEP_SIEGE_INACTIVITY_DECAY_MINUTES;

            // Still within grace period
            if (timeSinceLastKill.TotalMinutes <= graceMinutes)
                return;

            // Calculate decay
            double minutesIntoDecay = timeSinceLastKill.TotalMinutes - graceMinutes;

            if (minutesIntoDecay >= decayMinutes)
            {
                // Fully decayed
                pool.CurrentPool = 0;
                return;
            }

            // Linear decay: reduce from peak to 0 over decay window
            double decayProgress = minutesIntoDecay / decayMinutes;
            long targetPool = (long)(pool.PeakPool * (1.0 - decayProgress));
            pool.CurrentPool = Math.Max(0, Math.Min(pool.CurrentPool, targetPool));
        }

        public static void OnPlayerKilled(GamePlayer killer, GamePlayer victim, int baseRP)
        {
            if (killer == null || victim == null || baseRP <= 0)
                return;

            if (killer.Realm == victim.Realm)
                return;

            if (victim.CurrentRegionID == 249) // Darkness Falls
                return;

            // Find nearby keep within siege radius
            AbstractGameKeep nearbyKeep = GameServer.KeepManager.GetClosestKeepToSpot(
                victim.CurrentRegionID,
                victim.X,
                victim.Y,
                victim.Z,
                Properties.KEEP_SIEGE_RADIUS
            );

            // Fights near a linked camp or scouting post feed that keep's existing pool, but never start one
            bool fromLinkedCampOrPost = false;

            if (nearbyKeep == null)
            {
                nearbyKeep = GetKeepFromNearbyCampOrPost(victim);

                if (nearbyKeep == null)
                    return;

                fromLinkedCampOrPost = true;
            }

            // Get or create siege pool for this keep
            KeepSiegePool pool;
            lock (_poolLock)
            {
                if (!_keepPools.TryGetValue(nearbyKeep.KeepID, out pool))
                {
                    if (fromLinkedCampOrPost)
                        return;

                    pool = new KeepSiegePool(nearbyKeep.KeepID, nearbyKeep.Realm);
                    _keepPools[nearbyKeep.KeepID] = pool;
                    _poolCount = _keepPools.Count;
                    log.Info($"[KEEP SIEGE] Started siege pool for {nearbyKeep.Name} (ID: {nearbyKeep.KeepID})");
                }
            }

            // Track participants FIRST (needed for pool cap calculation)
            TrackParticipant(pool, killer, victim, nearbyKeep.Realm);

            // Track kill timestamp for activity modulation
            if (!pool.CountedVictimDeaths.TryGetValue(victim.ObjectId, out long countedDeathTime) || countedDeathTime != victim.DeathTime)
            {
                pool.CountedVictimDeaths[victim.ObjectId] = victim.DeathTime;
                pool.RecentKillTimestamps.Add(DateTime.UtcNow);
            }

            // Calculate pool contribution (25% of base RP)
            int poolContribution = (baseRP * Properties.KEEP_SIEGE_POOL_CONTRIBUTION_PERCENT) / 100;

            // Add to pool with cap enforcement
            long poolBefore = pool.CurrentPool;
            pool.CurrentPool += poolContribution;
            pool.LastKillTime = DateTime.UtcNow;

            // Track peak for decay calculations
            if (pool.CurrentPool > pool.PeakPool)
                pool.PeakPool = pool.CurrentPool;

            // Enforce pool cap (now that participants are tracked)
            long poolCap = pool.GetPoolCap();
            if (pool.CurrentPool > poolCap)
                pool.CurrentPool = poolCap;

            // Notify killer and log contribution (if pool actually increased)
            if (pool.CurrentPool > poolBefore)
            {
                killer.Out.SendMessage(
                    $"Your kill adds {poolContribution} RP to the siege of {nearbyKeep.Name}! (Pool: {pool.CurrentPool} RP)",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);

                log.Debug($"[KEEP SIEGE] {killer.Name} kill added {poolContribution} RP to {nearbyKeep.Name} pool (now {pool.CurrentPool}/{poolCap})");
            }
        }

        private static AbstractGameKeep GetKeepFromNearbyCampOrPost(GamePlayer victim, bool requireUnderSiege = false)
        {
            foreach (GameSupplyCamp camp in SupplyCampService.Instance.GetCampsByRegion(victim.CurrentRegionID))
            {
                if (camp.LinkedKeepID == 0)
                    continue;

                if (victim.GetDistanceTo(camp) > Properties.CAMP_SIEGE_RADIUS)
                    continue;

                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(camp.LinkedKeepID);
                if (keep != null && (requireUnderSiege ? keep.IsUnderSiege : HasActivePool(camp.LinkedKeepID)))
                    return keep;
            }

            foreach (GameScoutingPost post in ScoutingPostService.Instance.GetPostsByRegion(victim.CurrentRegionID))
            {
                if (post.LinkedKeepID == 0)
                    continue;

                if (victim.GetDistanceTo(post) > Properties.CAMP_SIEGE_RADIUS)
                    continue;

                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(post.LinkedKeepID);
                if (keep != null && (requireUnderSiege ? keep.IsUnderSiege : HasActivePool(post.LinkedKeepID)))
                    return keep;
            }

            return null;
        }

        private static bool HasActivePool(int keepID)
        {
            lock (_poolLock)
            {
                return _keepPools.TryGetValue(keepID, out KeepSiegePool pool) && pool.IsActive;
            }
        }

        public static void OnLinkedCampCaptured(int linkedKeepID, GamePlayer capturer, List<GamePlayer> participants)
        {
            if (linkedKeepID == 0)
                return;

            SiegeAwardService.RecordCampOrPostCapture(linkedKeepID, participants);

            lock (_poolLock)
            {
                if (!_keepPools.TryGetValue(linkedKeepID, out KeepSiegePool pool) || !pool.IsActive)
                    return;

                foreach (GamePlayer participant in participants)
                {
                    if (participant.Realm != pool.DefendingRealm)
                    {
                        if (!pool.AttackersByRealm.ContainsKey(participant.Realm))
                            pool.AttackersByRealm[participant.Realm] = new HashSet<string>();

                        pool.AttackersByRealm[participant.Realm].Add(participant.ObjectId);
                    }
                    else
                        pool.DefenderParticipants.Add(participant.ObjectId);
                }
            }
        }

        private static void TrackParticipant(KeepSiegePool pool, GamePlayer killer, GamePlayer victim, eRealm keepRealm)
        {
            // Track attackers (anyone not of keep's realm who gets a kill)
            if (killer.Realm != keepRealm)
            {
                if (!pool.AttackersByRealm.ContainsKey(killer.Realm))
                    pool.AttackersByRealm[killer.Realm] = new HashSet<string>();

                pool.AttackersByRealm[killer.Realm].Add(killer.ObjectId);
            }

            // Track defenders (keep's realm members who participate)
            if (killer.Realm == keepRealm)
                pool.DefenderParticipants.Add(killer.ObjectId);

            // Also track victim if they were a defender (died while defending)
            if (victim.Realm == keepRealm)
                pool.DefenderParticipants.Add(victim.ObjectId);
        }

        private void OnKeepCaptured(DOLEvent e, object sender, EventArgs args)
        {
            if (!(args is KeepEventArgs keepArgs) || !(sender is GamePlayer killer))
                return;

            AbstractGameKeep keep = keepArgs.Keep;
            if (keep == null)
                return;

            KeepReforgeService.HandleKeepCaptured(keep, killer.Realm);

            KeepSiegePool pool;
            lock (_poolLock)
            {
                if (!_keepPools.TryGetValue(keep.KeepID, out pool))
                    return; // No siege pool for this keep

                // Mark pool as captured
                pool.CapturingRealm = killer.Realm;
                pool.IsActive = false;
            }

            if (pool.CurrentPool <= 0)
            {
                log.Info($"[KEEP SIEGE] Keep {keep.Name} captured but pool is empty - no rewards");
                return;
            }

            // Calculate duration multiplier
            TimeSpan siegeDuration = DateTime.UtcNow - pool.SiegeStartTime;
            double durationMultiplier = CalculateDurationMultiplier(siegeDuration.TotalMinutes);

            // Award capture rewards
            AwardCaptureRewards(pool, killer.Realm, durationMultiplier, IsBattlegroundKeep(keep));

            // Cleanup pool
            lock (_poolLock)
            {
                _keepPools.Remove(keep.KeepID);
                _poolCount = _keepPools.Count;
            }

            log.Info($"[KEEP SIEGE] Keep {keep.Name} captured by {killer.Realm}, pool: {pool.CurrentPool} RP, duration: {siegeDuration.TotalMinutes:F1} min, multiplier: {durationMultiplier:F2}x");
        }

        /// <summary>
        /// A siege broke off with the keep still held. Everyone who contributed to the defence earns
        /// realm standing for it; the standing service enforces its own daily limit, so this only has
        /// to answer whether the player helped at all.
        /// </summary>
        private void OnKeepDefended(DOLEvent e, object sender, EventArgs args)
        {
            if (args is not KeepEventArgs keepArgs)
                return;

            AbstractGameKeep keep = keepArgs.Keep;

            // Towers change hands too often to be worth standing, and battlegrounds sit outside the
            // realm war the standing measures.
            if (keep is not GameKeep || IsBattlegroundKeep(keep))
                return;

            string[] contributors;
            eRealm defendingRealm;

            lock (_poolLock)
            {
                if (!_keepPools.TryGetValue(keep.KeepID, out KeepSiegePool pool))
                    return;

                contributors = pool.TakeDefenderContributors();
                defendingRealm = pool.DefendingRealm;
            }

            if (contributors.Length == 0)
                return;

            int awarded = 0;

            foreach (string accountName in contributors)
            {
                if (RealmStandingService.AwardSource(accountName, defendingRealm, EStandingSource.KeepDefense))
                    awarded++;
            }

            log.Info($"[KEEP SIEGE] {keep.Name} held against its siege: {awarded} of {contributors.Length} defending accounts earned realm standing");
        }

        private double CalculateDurationMultiplier(double siegeMinutes)
        {
            if (siegeMinutes <= 10)
                return 1.0;
            else if (siegeMinutes <= 20)
                return 1.0 + ((siegeMinutes - 10) / 10 * 0.25); // 1.0 -> 1.25
            else if (siegeMinutes <= 30)
                return 1.25 + ((siegeMinutes - 20) / 10 * 0.25); // 1.25 -> 1.5
            else
                return Properties.KEEP_SIEGE_DURATION_MULTIPLIER_CAP; // Capped at 1.5
        }

        private void AwardCaptureRewards(KeepSiegePool pool, eRealm capturingRealm, double durationMultiplier, bool isBattleground)
        {
            long totalRewardPool = (long)(pool.CurrentPool * durationMultiplier);

            // Split pool by realm
            long primaryRealmShare = (totalRewardPool * Properties.KEEP_SIEGE_CAPTURE_PERCENT_PRIMARY) / 100;
            long secondaryRealmsShare = (totalRewardPool * Properties.KEEP_SIEGE_CAPTURE_PERCENT_SECONDARY) / 100;

            // Calculate BP reward based on participant count (scales with siege size)
            int totalParticipants = pool.GetTotalParticipants();
            int baseBPReward = 100 + (totalParticipants * 5); // 50 base + 5 per participant
            int cappedBPReward = Math.Min(baseBPReward, 1000); // Cap at 1000 BPs

            // Award capturing realm
            if (pool.AttackersByRealm.TryGetValue(capturingRealm, out var capturingAttackers))
            {
                AwardRealmShare(capturingRealm, capturingAttackers, primaryRealmShare, durationMultiplier, cappedBPReward, "captured", isBattleground);
            }

            // Award other attacking realms (reduced BP for non-capturing realms)
            foreach (var kvp in pool.AttackersByRealm)
            {
                if (kvp.Key == capturingRealm)
                    continue;

                int otherRealmCount = pool.AttackersByRealm.Count - 1;
                if (otherRealmCount > 0)
                {
                    long otherRealmShare = secondaryRealmsShare / otherRealmCount;
                    int secondaryBPReward = cappedBPReward / 2; // Half BPs for non-capturing realms
                    AwardRealmShare(kvp.Key, kvp.Value, otherRealmShare, durationMultiplier, secondaryBPReward, "participated", isBattleground);
                }
            }
        }

        private void AwardRealmShare(eRealm realm, HashSet<string> participantIds, long realmShare, double durationMultiplier, int bpReward, string reason, bool isBattleground)
        {
            // Get all online participants
            var participants = new List<GamePlayer>();
            foreach (string objectId in participantIds)
            {
                var player = ClientService.Instance.GetPlayers().FirstOrDefault(p => p.ObjectId == objectId);
                if (player != null && player.Realm == realm)
                    participants.Add(player);
            }

            if (participants.Count == 0)
                return;

            // Calculate RR-weighted distribution
            var playerShares = new Dictionary<GamePlayer, int>();
            int totalShares = 0;

            foreach (var player in participants)
            {
                double rrScalar = CalculateRealmRankScalar(player);
                int shares = (int)(1000 * rrScalar);
                playerShares[player] = shares;
                totalShares += shares;
            }

            // Distribute rewards proportionally with 2k cap
            var excessPool = 0L;
            var uncappedPlayers = new List<GamePlayer>();

            foreach (var player in participants)
            {
                int baseReward = (int)(realmShare * playerShares[player] / totalShares);
                int playerCap = isBattleground ? Math.Min((int)(Properties.KEEP_SIEGE_MAX_REWARD_PER_PLAYER * GetBgRewardScale(player)), 250) : Properties.KEEP_SIEGE_MAX_REWARD_PER_PLAYER;
                int cappedReward = Math.Min(baseReward, playerCap);

                if (baseReward > cappedReward)
                {
                    excessPool += (baseReward - cappedReward);
                }
                else
                {
                    uncappedPlayers.Add(player);
                }

                playerShares[player] = cappedReward;
            }

            // Redistribute excess to uncapped players
            if (excessPool > 0 && uncappedPlayers.Count > 0)
            {
                int excessPerPlayer = (int)(excessPool / uncappedPlayers.Count);
                foreach (var player in uncappedPlayers)
                {
                    int playerCap = isBattleground ? Math.Min((int)(Properties.KEEP_SIEGE_MAX_REWARD_PER_PLAYER * GetBgRewardScale(player)), 250) : Properties.KEEP_SIEGE_MAX_REWARD_PER_PLAYER;
                    playerShares[player] = Math.Min(playerShares[player] + excessPerPlayer, playerCap);
                }
            }

            // Award final rewards (RP and BP)
            foreach (var kvp in playerShares)
            {
                if (kvp.Value > 0)
                {
                    int playerBpReward = isBattleground ? (Properties.ALLOW_BPS_IN_BGS ? (int)(bpReward * GetBgRewardScale(kvp.Key)) : 0) : bpReward;

                    kvp.Key.GainRealmPoints(kvp.Value, false);
                    if (playerBpReward > 0)
                        kvp.Key.GainBountyPoints(playerBpReward, false);

                    double rrScalar = CalculateRealmRankScalar(kvp.Key);
                    string bpText = playerBpReward > 0 ? $", {playerBpReward} BP" : "";
                    kvp.Key.Out.SendMessage(
                        $"Siege victory ({reason}): {kvp.Value} RP{bpText} (Duration: {durationMultiplier:F2}x, RR: {rrScalar:F2}x)",
                        eChatType.CT_ScreenCenterSmaller,
                        eChatLoc.CL_SystemWindow);
                }
            }

            log.Info($"[KEEP SIEGE] Awarded {realm} {participants.Count} players, total: {realmShare} RP, {bpReward} BP each ({reason})");
        }

        // Activity tracking hooks - called from various game events

        private static bool IsDefendingAt(GamePlayer player, KeepSiegePool pool)
        {
            if (player == null || pool == null)
                return false;

            if (player.Realm != pool.DefendingRealm)
                return false;

            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(pool.KeepID);

            if (keep == null)
                return false;

            if (player.CurrentRegionID != keep.Region)
                return false;

            return player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) <= Properties.KEEP_SIEGE_RADIUS;
        }

        private static bool IsSiegeRelevantTarget(GameObject target)
        {
            if (target is GamePlayer)
                return true;

            if (target is GameKeepGuard)
                return true;

            return target is GameNPC npc && npc.Brain is IControlledBrain controlledBrain && controlledBrain.GetPlayerOwner() != null;
        }

        public static void TrackPlayerKill(GamePlayer killer, GamePlayer victim)
        {
            if (killer == null || victim == null)
                return;

            SiegeAwardService.RecordKill(killer);

            // Find keep pools where this player is a defender
            lock (_poolLock)
            {
                foreach (var pool in _keepPools.Values)
                {
                    if (IsDefendingAt(killer, pool))
                    {
                        var activity = GetOrCreateContributorActivity(pool, killer);
                        activity.Kills++;
                    }
                }
            }
        }

        public static void TrackPlayerAssist(GamePlayer assister, GamePlayer victim)
        {
            if (assister == null || victim == null)
                return;

            SiegeAwardService.RecordAssist(assister);

            lock (_poolLock)
            {
                foreach (var pool in _keepPools.Values)
                {
                    if (IsDefendingAt(assister, pool))
                    {
                        var activity = GetOrCreateContributorActivity(pool, assister);
                        activity.Assists++;
                    }
                }
            }
        }

        public static void TrackDamageDealt(GamePlayer attacker, GameObject target, int damage)
        {
            if (attacker == null || damage <= 0)
                return;

            if (target is GameLiving livingTarget && livingTarget.Realm != attacker.Realm)
                SiegeAwardService.RecordDamage(attacker, damage);

            if (!IsSiegeRelevantTarget(target))
                return;

            if (target is GamePlayer victim && attacker.Realm != eRealm.None && victim.Realm != eRealm.None
                && attacker.Realm != victim.Realm && attacker.CurrentRegionID == victim.CurrentRegionID
                && victim.CurrentRegionID != 249)
            {
                // Use the victim's location, just as kill credit does. Damage starts tracking,
                // but only kills fund the pool and enrol kill participants.
                AbstractGameKeep keep = GetNearbySiegeKeep(victim);

                if (keep != null)
                {
                    lock (_poolLock)
                    {
                        if (!_keepPools.ContainsKey(keep.KeepID))
                        {
                            _keepPools[keep.KeepID] = new KeepSiegePool(keep.KeepID, keep.Realm);
                            _poolCount = _keepPools.Count;
                            log.Info($"[KEEP SIEGE] Started siege pool for {keep.Name} (ID: {keep.KeepID}) from player combat");
                        }
                    }
                }
            }

            if (_poolCount == 0)
                return;

            lock (_poolLock)
            {
                foreach (var pool in _keepPools.Values)
                {
                    if (IsDefendingAt(attacker, pool))
                    {
                        var activity = GetOrCreateContributorActivity(pool, attacker);
                        activity.TotalDamage += damage;
                    }
                }
            }
        }

        private static AbstractGameKeep GetNearbySiegeKeep(GamePlayer victim)
        {
            long now = GameLoop.GameLoopTime;
            NearbySiegeKeep cached = _nearbySiegeKeeps.GetOrCreateValue(victim);

            lock (cached)
            {
                if (cached.ExpiresAt > now && cached.RegionId == victim.CurrentRegionID)
                    return cached.Keep;
            }

            AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(
                victim.CurrentRegionID, victim.X, victim.Y, victim.Z, Properties.KEEP_SIEGE_RADIUS);

            if (keep == null || !keep.IsUnderSiege)
                keep = GetKeepFromNearbyCampOrPost(victim, requireUnderSiege: true);

            lock (cached)
            {
                cached.ExpiresAt = now + NearbySiegeKeepCacheMs;
                cached.RegionId = victim.CurrentRegionID;
                cached.Keep = keep;
            }

            return keep;
        }

        public static void TrackHealingDone(GamePlayer healer, GameObject target, int healing)
        {
            if (healer == null || healing <= 0)
                return;

            SiegeAwardService.RecordHealing(healer, healing);

            if (!IsSiegeRelevantTarget(target) || _poolCount == 0)
                return;

            lock (_poolLock)
            {
                foreach (var pool in _keepPools.Values)
                {
                    if (IsDefendingAt(healer, pool))
                    {
                        var activity = GetOrCreateContributorActivity(pool, healer);
                        activity.TotalHealing += healing;
                    }
                }
            }
        }

        public static void TrackPlayerDeath(GamePlayer deadPlayer)
        {
            if (deadPlayer == null)
                return;

            SiegeAwardService.RecordDeath(deadPlayer);

            lock (_poolLock)
            {
                foreach (var pool in _keepPools.Values)
                {
                    if (IsDefendingAt(deadPlayer, pool))
                    {
                        var activity = GetOrCreateDefenderActivity(pool, deadPlayer.ObjectId);
                        activity.Deaths++;
                    }
                }
            }
        }

        public static void TrackSiegeDamage(GamePlayer player, int damage)
        {
            if (player == null || damage <= 0)
                return;

            SiegeAwardService.RecordSiegeWork(player, damage);

            lock (_poolLock)
            {
                foreach (var pool in _keepPools.Values)
                {
                    if (IsDefendingAt(player, pool))
                    {
                        var activity = GetOrCreateContributorActivity(pool, player);
                        activity.SiegeDamage += damage;
                    }
                }
            }
        }

        /// <summary>
        /// The activity of a defender who has just done something that counts as contribution, which
        /// also enrols them in the pool's contributor roll. Dying does not go through here: the roll
        /// decides who is paid realm standing for holding the keep, and a death is not a contribution.
        /// </summary>
        private static DefenderActivity GetOrCreateContributorActivity(KeepSiegePool pool, GamePlayer player)
        {
            pool.RecordContributor(player.Client?.Account?.Name);
            return GetOrCreateDefenderActivity(pool, player.ObjectId);
        }

        private static DefenderActivity GetOrCreateDefenderActivity(KeepSiegePool pool, string objectId)
        {
            if (!pool.DefenderActivityThisTick.TryGetValue(objectId, out var activity))
            {
                activity = new DefenderActivity();
                pool.DefenderActivityThisTick[objectId] = activity;
            }
            return activity;
        }

        // Public methods for GM commands
        public static KeepSiegePool GetPoolByKeepID(int keepID)
        {
            lock (_poolLock)
            {
                _keepPools.TryGetValue(keepID, out var pool);
                return pool;
            }
        }

        public static void AddToPool(int keepID, eRealm defendingRealm, int amount, GamePlayer participant)
        {
            lock (_poolLock)
            {
                if (!_keepPools.TryGetValue(keepID, out var pool))
                {
                    pool = new KeepSiegePool(keepID, defendingRealm);
                    _keepPools[keepID] = pool;
                    _poolCount = _keepPools.Count;

                    // Add participant for cap calculation
                    if (participant.Realm != defendingRealm)
                    {
                        if (!pool.AttackersByRealm.ContainsKey(participant.Realm))
                            pool.AttackersByRealm[participant.Realm] = new HashSet<string>();
                        pool.AttackersByRealm[participant.Realm].Add(participant.ObjectId);
                    }
                    else
                    {
                        pool.DefenderParticipants.Add(participant.ObjectId);
                    }
                }

                pool.CurrentPool += amount;
                pool.LastKillTime = DateTime.UtcNow;

                if (pool.CurrentPool > pool.PeakPool)
                    pool.PeakPool = pool.CurrentPool;

                long cap = pool.GetPoolCap();
                if (pool.CurrentPool > cap)
                    pool.CurrentPool = cap;
            }
        }

        public static void ForceTick(int keepID)
        {
            var pool = GetPoolByKeepID(keepID);
            if (pool != null)
                Instance.ProcessDefenderTick(pool);
        }

        public static void ClearPool(int keepID)
        {
            lock (_poolLock)
            {
                _keepPools.Remove(keepID);
                _poolCount = _keepPools.Count;
            }
        }

        public static List<KeepSiegePool> GetAllActivePools()
        {
            lock (_poolLock)
            {
                return _keepPools.Values.ToList();
            }
        }

        // RR 1-5: 100%, RR 5-7: 100%→30% linear, RR 7+: 30%
        public static double CalculateRealmRankScalar(GamePlayer player)
        {
            int realmLevel = player.RealmLevel;

            if (realmLevel <= Properties.KEEP_SIEGE_RR_SCALING_START)
                return 1.0;
            else if (realmLevel >= Properties.KEEP_SIEGE_RR_SCALING_END)
                return Properties.KEEP_SIEGE_RR_SCALING_MIN;
            else
            {
                int range = Properties.KEEP_SIEGE_RR_SCALING_END - Properties.KEEP_SIEGE_RR_SCALING_START;
                int position = realmLevel - Properties.KEEP_SIEGE_RR_SCALING_START;
                double scaleDiff = 1.0 - Properties.KEEP_SIEGE_RR_SCALING_MIN;
                return 1.0 - (position * scaleDiff / range);
            }
        }

        public static bool IsBattlegroundKeep(AbstractGameKeep keep)
        {
            return keep != null && GameServer.KeepManager.GetBattleground(keep.Region) != null;
        }

        private static double GetBgRewardScale(GamePlayer player)
        {
            int modifiedLevel = player.LevelToUse - 20;
            return Math.Min(1.0, Math.Max(1, modifiedLevel * modifiedLevel) / 900.0);
        }
    }

    public class KeepSiegePool
    {
        public int KeepID { get; set; }
        public eRealm DefendingRealm { get; set; }
        public long CurrentPool { get; set; }
        public long PeakPool { get; set; }
        public DateTime SiegeStartTime { get; set; }
        public DateTime LastKillTime { get; set; }
        public DateTime LastDefenderTickTime { get; set; }

        public Dictionary<eRealm, HashSet<string>> AttackersByRealm { get; set; }
        public HashSet<string> DefenderParticipants { get; set; }

        public Dictionary<string, DefenderActivity> DefenderActivityThisTick { get; set; }

        /// <summary>
        /// Every account that has contributed to the defence at any point in this siege, kept by
        /// account name because the per tick activity is wiped every reward tick and a player may
        /// well have swapped characters before the siege resolves.
        /// </summary>
        public HashSet<string> DefenderContributors { get; set; }
        public List<DateTime> RecentKillTimestamps { get; set; }  // Rolling window for kill activity tracking
        public Dictionary<string, long> CountedVictimDeaths { get; set; }

        public bool IsActive { get; set; }
        public eRealm? CapturingRealm { get; set; }

        public KeepSiegePool(int keepID, eRealm defendingRealm)
        {
            KeepID = keepID;
            DefendingRealm = defendingRealm;
            CurrentPool = 0;
            PeakPool = 0;
            SiegeStartTime = DateTime.UtcNow;
            LastKillTime = DateTime.UtcNow;
            LastDefenderTickTime = DateTime.UtcNow;
            AttackersByRealm = new Dictionary<eRealm, HashSet<string>>();
            DefenderParticipants = new HashSet<string>();
            DefenderActivityThisTick = new Dictionary<string, DefenderActivity>();
            DefenderContributors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            RecentKillTimestamps = new List<DateTime>();
            CountedVictimDeaths = new Dictionary<string, long>();
            IsActive = true;
            CapturingRealm = null;
        }

        public void RecordContributor(string accountName)
        {
            if (!string.IsNullOrEmpty(accountName))
                DefenderContributors.Add(accountName);
        }

        /// <summary>
        /// The contributor roll, emptied as it is read so a siege that flares up again cannot pay
        /// the same defence out twice.
        /// </summary>
        public string[] TakeDefenderContributors()
        {
            if (DefenderContributors.Count == 0)
                return Array.Empty<string>();

            string[] contributors = new string[DefenderContributors.Count];
            DefenderContributors.CopyTo(contributors);
            DefenderContributors.Clear();
            return contributors;
        }

        public int GetTotalParticipants()
        {
            int attackers = AttackersByRealm.Values.Sum(set => set.Count);
            int defenders = DefenderParticipants.Count;
            return attackers + defenders;
        }

        public long GetPoolCap()
        {
            return GetTotalParticipants() * Properties.KEEP_SIEGE_POOL_CAP_PER_PARTICIPANT;
        }

        public int GetKillsInLastMinutes(int minutes)
        {
            DateTime cutoff = DateTime.UtcNow.AddMinutes(-minutes);

            // Prune old timestamps while counting
            RecentKillTimestamps.RemoveAll(timestamp => timestamp < cutoff);

            return RecentKillTimestamps.Count;
        }
    }

    public class DefenderActivity
    {
        public int Kills { get; set; }
        public int Assists { get; set; }
        public long TotalDamage { get; set; }
        public long TotalHealing { get; set; }
        public long SiegeDamage { get; set; }
        public int Deaths { get; set; }

        public DefenderActivity()
        {
            Kills = 0;
            Assists = 0;
            TotalDamage = 0;
            TotalHealing = 0;
            SiegeDamage = 0;
            Deaths = 0;
        }

        public bool HasNoActivity()
        {
            return TotalDamage == 0 && TotalHealing == 0 && Kills == 0 && Assists == 0 && SiegeDamage == 0;
        }

        public bool HasAnyActivity()
        {
            return !HasNoActivity();
        }

        public bool HasMeaningfulActivity()
        {
            return TotalDamage >= 2000 ||
                   TotalHealing >= 1000 ||
                   Kills >= 1 ||
                   Assists >= 1 ||
                   SiegeDamage >= 1000;
        }

        // Activity score calculation: 0.0 (inactive) to 1.6 (elite)
        public double CalculateScore()
        {
            if (HasNoActivity())
                return 0.0;

            double score = 0.0;

            // Bonuses
            score += Math.Min(Kills * 0.20, 0.40);           // Max 0.4 at 2+ kills
            score += Math.Min(Assists * 0.15, 0.30);         // Max 0.3 at 2+ assists
            score += Math.Min(TotalDamage / 4000.0, 0.40);   // Max 0.4 at 16k+ damage
            score += Math.Min(TotalHealing / 2500.0, 0.30);  // Max 0.3 at 7.5k+ healing
            score += Math.Min(SiegeDamage / 2000.0, 0.20);   // Max 0.2 at 4k+ siege damage

            // Penalties
            score -= Math.Min(Deaths * 0.10, 0.20);          // Max -0.2 at 2+ deaths

            // Floor: 15% for any activity
            if (HasAnyActivity())
                score = Math.Max(score, 0.15);

            // Floor: 30% for meaningful contribution + death (but not griefer)
            if (HasMeaningfulActivity() && Deaths >= 0)
                score = Math.Max(score, 0.30);

            return Math.Clamp(score, 0.0, 1.6);
        }
    }
}
