using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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

        private static long _lastServiceTick = 0;
        private const int SERVICE_TICK_INTERVAL_MS = 1000;

        public static KeepSiegeService Instance { get; }

        static KeepSiegeService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (_lastServiceTick + SERVICE_TICK_INTERVAL_MS > currentTime)
                return;

            _lastServiceTick = currentTime;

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
                    log.Info($"[KEEP SIEGE] Cleaned up inactive pool for keep {pool.KeepID}");
                }
            }
        }

        private void ProcessDefenderTick(KeepSiegePool pool)
        {
            if (pool.KillsThisTick == 0)
                return;

            // Get the keep to find defenders
            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(pool.KeepID);
            if (keep == null)
                return;

            // Find all defenders in range
            var defenders = GetDefendersInRange(keep);
            if (defenders.Count == 0)
            {
                pool.KillsThisTick = 0;
                pool.DefenderActivityThisTick.Clear();
                return;
            }

            // Calculate base reward for this tick
            int baseReward = (pool.KillsThisTick * Properties.KEEP_SIEGE_DEFENDER_BASE_RP_PER_KILL) / defenders.Count;

            // Award each defender based on activity and RR
            foreach (var defender in defenders)
            {
                DefenderActivity activity = pool.DefenderActivityThisTick.GetValueOrDefault(defender.ObjectId, new DefenderActivity());

                double activityScore = activity.CalculateScore();
                double rrScalar = CalculateRealmRankScalar(defender);

                int finalReward = (int)(baseReward * activityScore * rrScalar);

                if (finalReward > 0)
                {
                    defender.GainRealmPoints(finalReward, false);
                    defender.Out.SendMessage(
                        $"Keep defense: {finalReward} RP (Activity: {activityScore:F2}x, RR: {rrScalar:F2}x)",
                        eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                }
            }

            // Reset for next tick
            pool.KillsThisTick = 0;
            pool.DefenderActivityThisTick.Clear();

            log.Debug($"[KEEP SIEGE] Defender tick for keep {pool.KeepID}: {defenders.Count} defenders, {baseReward} base RP");
        }

        private List<GamePlayer> GetDefendersInRange(AbstractGameKeep keep)
        {
            var defenders = new List<GamePlayer>();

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
                }
            }

            return defenders;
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
            AbstractGameKeep nearbyKeep = GameServer.KeepManager.GetKeepCloseToSpot(
                victim.CurrentRegionID,
                victim.X,
                victim.Y,
                victim.Z,
                Properties.KEEP_SIEGE_RADIUS
            );

            if (nearbyKeep == null)
                return;

            // Get or create siege pool for this keep
            KeepSiegePool pool;
            lock (_poolLock)
            {
                if (!_keepPools.TryGetValue(nearbyKeep.KeepID, out pool))
                {
                    pool = new KeepSiegePool(nearbyKeep.KeepID, nearbyKeep.Realm);
                    _keepPools[nearbyKeep.KeepID] = pool;
                    log.Info($"[KEEP SIEGE] Started siege pool for {nearbyKeep.Name} (ID: {nearbyKeep.KeepID})");
                }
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

            // Enforce pool cap
            long poolCap = pool.GetPoolCap();
            if (pool.CurrentPool > poolCap)
                pool.CurrentPool = poolCap;

            // Track participants
            TrackParticipant(pool, killer, victim, nearbyKeep.Realm);

            // Increment kill counter for defender tick
            pool.KillsThisTick++;

            // Log contribution (if pool actually increased)
            if (pool.CurrentPool > poolBefore)
            {
                log.Debug($"[KEEP SIEGE] {killer.Name} kill added {poolContribution} RP to {nearbyKeep.Name} pool (now {pool.CurrentPool}/{poolCap})");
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

            // TODO: Award capture rewards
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
        public int KillsThisTick { get; set; }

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
            KillsThisTick = 0;
            IsActive = true;
            CapturingRealm = null;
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
    }

    public class DefenderActivity
    {
        public int Kills { get; set; }
        public int Assists { get; set; }
        public long TotalDamage { get; set; }
        public long TotalHealing { get; set; }
        public long SiegeDamage { get; set; }
        public int Deaths { get; set; }
        public long TimeAliveSeconds { get; set; }
        public long TimeDeadSeconds { get; set; }

        public DefenderActivity()
        {
            Kills = 0;
            Assists = 0;
            TotalDamage = 0;
            TotalHealing = 0;
            SiegeDamage = 0;
            Deaths = 0;
            TimeAliveSeconds = 0;
            TimeDeadSeconds = 0;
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

        // Activity score calculation: 0.0 (inactive) to 2.0 (elite)
        public double CalculateScore()
        {
            if (HasNoActivity())
                return 0.0;

            double score = 0.0;

            // Bonuses
            score += Math.Min(Kills * 0.20, 0.40);
            score += Math.Min(Assists * 0.15, 0.30);
            score += Math.Min(TotalDamage / 4000.0, 0.40);
            score += Math.Min(TotalHealing / 2500.0, 0.30);
            score += Math.Min(TimeAliveSeconds / 200.0, 0.40);
            score += Math.Min(SiegeDamage / 2000.0, 0.20);

            // Penalties
            score -= Math.Min(Deaths * 0.10, 0.20);
            if (TimeDeadSeconds > 180) score -= 0.15;

            // Floor: 15% for any activity
            if (HasAnyActivity())
                score = Math.Max(score, 0.15);

            // Floor: 30% for meaningful contribution + death (but not griefer)
            if (HasMeaningfulActivity() && Deaths >= 0)
                score = Math.Max(score, 0.30);

            return Math.Clamp(score, 0.0, 2.0);
        }
    }
}
