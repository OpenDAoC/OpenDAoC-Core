using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Boundary marker NPC visible only to active predators
    /// </summary>
    public class PredatorBoundaryMarkerNPC : GameNPC
    {
        private const byte MARKER_SIZE = 40;

        // Realm-specific models
        private const ushort ALBION_MARKER_MODEL = 408;
        private const ushort MIDGARD_MARKER_MODEL = 410;
        private const ushort HIBERNIA_MARKER_MODEL = 411;

        public PredatorBoundaryMarkerNPC() : base()
        {
            // Default constructor
        }

        public void Initialize(eRealm realm)
        {
            // Select model based on realm
            Model = realm switch
            {
                eRealm.Albion => ALBION_MARKER_MODEL,
                eRealm.Midgard => MIDGARD_MARKER_MODEL,
                eRealm.Hibernia => HIBERNIA_MARKER_MODEL,
                _ => HIBERNIA_MARKER_MODEL // Default fallback
            };

            Name = "";
            Level = 1;
            Size = MARKER_SIZE;
            Realm = eRealm.None;

            // Basic stats to prevent issues
            Constitution = 1;
            Strength = 1;
            MaxHealth = 1;
            Health = 1;

            // Make it non-interactable and without nameplate
            Flags = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.PEACE;

            // Set brain to prevent any AI behavior
            SetOwnBrain(new EffectNPCBrain());

            // Mark as not loaded from script
            LoadedFromScript = true;
        }

        /// <summary>
        /// Override visibility - only active predators can see boundary markers
        /// </summary>
        public override bool IsVisibleTo(GameObject player)
        {
            return player is GamePlayer gp && PredatorService.PlayerIsActive(gp) && base.IsVisibleTo(player);
        }

        /// <summary>
        /// Prevent any interaction
        /// </summary>
        public override bool Interact(GamePlayer player)
        {
            return false;
        }

        /// <summary>
        /// Prevent targeting
        /// </summary>
        public override bool IsAttackable => false;

        /// <summary>
        /// No examine messages
        /// </summary>
        public override IList GetExamineMessages(GamePlayer player)
        {
            return new ArrayList();
        }

        /// <summary>
        /// Override to prevent this NPC from being saved to database
        /// </summary>
        public override void SaveIntoDatabase()
        {
            // Do nothing - this is a temporary marker NPC
        }

        /// <summary>
        /// Override to prevent death processing
        /// </summary>
        public override void Die(GameObject killer)
        {
            // Do nothing - marker NPCs should not die normally
        }
    }

    public sealed class PredatorService : GameServiceBase
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // Collections
        private static readonly List<GamePlayer> _queuedPlayers = new(); // Primary queue
        // SECONDARY QUEUE DISABLED - All participation now opt-in only via /predator join
        // Collection kept to avoid compilation errors, but is never populated (methods are disabled below)
        //private static readonly List<GamePlayer> _secondaryQueuedPlayers = new(); // Secondary queue (DISABLED - opt-out system removed)
        private static readonly List<PredatorBounty> _bounties = new();

        // Stealth-specific collections (Infiltrator, Scout, Shadowblade, Hunter, Nightshade, Ranger)
        private static readonly List<GamePlayer> _stealthQueuedPlayers = new(); // Stealth queue - only actively joined stealth classes
        private static readonly List<PredatorBounty> _stealthBounties = new(); // Active stealth hunts - stealthers only hunt other stealthers

        public static Dictionary<string, long> PlayersOnCooldown = new(); // Key: Character InternalID (database ID - persists across sessions)
        public static Dictionary<GamePlayer, long> HunterMessagingCooldowns = new();
        public static Dictionary<GamePlayer, long> OutOfBoundsTracking = new();
        public static Dictionary<GamePlayer, long> OutOfBoundsMessagingCooldowns = new();

        // Boundary marker system - single set of markers visible to all active predators
        private static readonly List<PredatorBoundaryMarkerNPC> _boundaryMarkers = new();
        private const int BOUNDARY_MARKER_COUNT = 1000;

        // Zone-based boundaries
        // Hibernia: Emain Macha (214) and Breifine (212)
        private const ushort ZONE_EMAIN_MACHA = 214;
        private const ushort ZONE_BREIFINE = 212;

        // Albion: Pennine Mountains (14) and Hadrian's Wall (15)
        private const ushort ZONE_PENNINE = 14;
        private const ushort ZONE_HADRIANS_WALL = 15;

        // Midgard: Jamtland Mountains (113) and Odin's Gate (115)
        private const ushort ZONE_JAMTLAND = 113;
        private const ushort ZONE_ODINS_GATE = 115;

        // Zone boundaries in game units (OffsetX/Y * 8192)
        // Hibernia zones:
        // Emain Macha: OffsetX=51, OffsetY=35, Width=8, Height=8
        private const int EMAIN_MIN_X = 417792;  // 51 * 8192
        private const int EMAIN_MAX_X = 483328;  // 59 * 8192
        private const int EMAIN_MIN_Y = 286720;  // 35 * 8192
        private const int EMAIN_MAX_Y = 352256;  // 43 * 8192

        // Breifine: OffsetX=47, OffsetY=43, Width=8, Height=8
        private const int BREIFINE_MIN_X = 385146;  // Adjusted west boundary (moved ~634 units east)
        private const int BREIFINE_MAX_X = 450048;  // 55 * 8192
        private const int BREIFINE_MIN_Y = 352256;  // 43 * 8192
        private const int BREIFINE_MAX_Y = 417792;  // 51 * 8192

        // Albion zones:
        // Pennine Mountains: OffsetX=69, OffsetY=43, Width=8, Height=8
        private const int PENNINE_MIN_X = 565248;  // 69 * 8192
        private const int PENNINE_MAX_X = 630784;  // 77 * 8192
        private const int PENNINE_MIN_Y = 352256;  // 43 * 8192
        private const int PENNINE_MAX_Y = 417792;  // 51 * 8192

        // Hadrian's Wall: OffsetX=73, OffsetY=35, Width=8, Height=8
        private const int HADRIANS_MIN_X = 598016;  // 73 * 8192
        private const int HADRIANS_MAX_X = 663552;  // 81 * 8192
        private const int HADRIANS_MIN_Y = 286720;  // 35 * 8192
        private const int HADRIANS_MAX_Y = 352256;  // 43 * 8192

        // Midgard zones:
        // Jamtland Mountains: OffsetX=80, OffsetY=74, Width=8, Height=8
        private const int JAMTLAND_MIN_X = 655360;  // 80 * 8192
        private const int JAMTLAND_MAX_X = 720896;  // 88 * 8192
        private const int JAMTLAND_MIN_Y = 606208;  // 74 * 8192
        private const int JAMTLAND_MAX_Y = 671744;  // 82 * 8192

        // Odin's Gate: OffsetX=72, OffsetY=70, Width=8, Height=8
        private const int ODINS_MIN_X = 589824;  // 72 * 8192
        private const int ODINS_MAX_X = 655360;  // 80 * 8192
        private const int ODINS_MIN_Y = 573440;  // 70 * 8192
        private const int ODINS_MAX_Y = 638976;  // 78 * 8192

        // Landmark-based tracking system for hunt zones
        private static readonly Dictionary<ushort, List<HuntLandmark>> _huntLandmarks = new();

        // Cycle-based reward tracking (15-minute cycles)
        private static readonly Dictionary<string, PredatorCycleStats> _cycleStats = new(); // Key: PlayerName_Realm
        private static readonly Lock _cycleStatsLock = new();

        // Cycle reward configuration
        private const int CYCLE_BASE_PARTICIPATION_AWARD = 50; // Base RP per valid 1v1 participation (win OR loss)
        private const int CYCLE_POOL_PER_PARTICIPANT = 50; // RP added to top hunter pool per active participant
        private const int CYCLE_POOL_PER_KILL = 15; // RP added to top hunter pool per kill across all hunters
        private const int CYCLE_TOP_HUNTER_COUNT = 5; // Top N hunters get bonus from pool

        /// <summary>
        /// Gets or creates cycle stats for a player. Thread-safe.
        /// </summary>
        private static PredatorCycleStats GetOrCreateCycleStats(GamePlayer player)
        {
            string key = $"{player.Name}_{(int)player.Realm}";

            lock (_cycleStatsLock)
            {
                if (!_cycleStats.ContainsKey(key))
                {
                    _cycleStats[key] = new PredatorCycleStats(player.Name, player.Realm);
                }

                // Mark as participating this cycle if they're an active hunter
                if (PlayerIsActive(player))
                {
                    _cycleStats[key].ParticipatedThisCycle = true;
                }

                return _cycleStats[key];
            }
        }

        /// <summary>
        /// Process and award cycle-based rewards at the end of each 15-minute hunting cycle.
        /// Awards base participation RP to all participants and distributes bonus pool to top hunters.
        /// Both awards are scaled down by realm rank using exponential decay.
        /// </summary>
        private static void ProcessCycleRewards()
        {
            List<PredatorCycleStats> cycleStatsSnapshot;
            lock (_cycleStatsLock)
            {
                cycleStatsSnapshot = new List<PredatorCycleStats>(_cycleStats.Values);
            }

            // Filter to only participants who were active this cycle
            var participants = cycleStatsSnapshot
                .Where(stats => stats.ParticipatedThisCycle)
                .ToList();

            if (!participants.Any())
            {
                log.Info("[PREDATOR:CYCLE] No participants this cycle - skipping rewards");
                return;
            }

            // Build efficient player lookup from bounty collections
            var playerLookup = BuildPlayerLookup();

            // Calculate total cycle kills and participations across all participants
            int totalCycleKills = participants.Sum(p => p.KillsThisCycle);
            int totalParticipations = participants.Sum(p => p.ValidParticipationsThisCycle);

            // Calculate the bonus pool for top hunters (reduced ceiling)
            int bonusPool = (CYCLE_POOL_PER_PARTICIPANT * participants.Count) + (CYCLE_POOL_PER_KILL * totalCycleKills);

            log.Info($"[PREDATOR:CYCLE] Processing rewards for {participants.Count} participants, {totalParticipations} participations, {totalCycleKills} kills, bonus pool: {bonusPool} RP");

            // Get top hunters sorted by kills
            var topHunters = participants
                .Where(p => p.KillsThisCycle > 0)
                .OrderByDescending(p => p.KillsThisCycle)
                .ThenBy(p => p.PlayerName) // Tiebreaker
                .Take(CYCLE_TOP_HUNTER_COUNT)
                .ToList();

            // Calculate pool distribution weights (proportional to kills)
            int totalTopHunterKills = topHunters.Sum(h => h.KillsThisCycle);
            var poolDistribution = new Dictionary<string, int>();

            if (totalTopHunterKills > 0)
            {
                foreach (var hunter in topHunters)
                {
                    double proportion = (double)hunter.KillsThisCycle / totalTopHunterKills;
                    int poolShare = (int)Math.Round(bonusPool * proportion);
                    poolDistribution[hunter.GetStatsKey()] = poolShare;
                }
            }

            // Award RP to all participants
            foreach (var stats in participants)
            {
                // Find the actual player object using efficient lookup
                if (!playerLookup.TryGetValue(stats.GetStatsKey(), out GamePlayer player))
                    continue;

                if (player == null || player.Client?.IsPlaying != true)
                    continue;

                // Calculate base participation award (per valid 1v1 participation - wins AND losses)
                int baseAward = CYCLE_BASE_PARTICIPATION_AWARD * stats.ValidParticipationsThisCycle;

                // Apply RR scaling to base award
                baseAward = ApplyRealmRankScaling(baseAward, player.RealmLevel);

                // Award base participation RP
                if (baseAward > 0)
                {
                    player.GainRealmPoints(baseAward, false, false);
                }

                // Check if this player is in top hunters and award bonus pool share
                int poolBonus = 0;
                if (poolDistribution.TryGetValue(stats.GetStatsKey(), out int rawPoolShare))
                {
                    // Apply RR scaling to pool bonus
                    poolBonus = ApplyRealmRankScaling(rawPoolShare, player.RealmLevel);

                    if (poolBonus > 0)
                    {
                        player.GainRealmPoints(poolBonus, false, false);
                    }
                }

                // Send summary message to player
                int totalAward = baseAward + poolBonus;
                if (totalAward > 0)
                {
                    string message = poolBonus > 0
                        ? $"Cycle Complete: {totalAward} RP ({baseAward} base + {poolBonus} bonus) - {stats.ValidParticipationsThisCycle} fights, {stats.KillsThisCycle} wins"
                        : $"Cycle Complete: {totalAward} RP - {stats.ValidParticipationsThisCycle} fights this cycle";

                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

                log.Info($"[PREDATOR:CYCLE] Awarded {player.Name} (RR{player.RealmLevel}): {totalAward} RP (base: {baseAward}, pool: {poolBonus}, participations: {stats.ValidParticipationsThisCycle}, kills: {stats.KillsThisCycle})");
            }

            // Broadcast top hunter leaderboard to all active hunters
            if (topHunters.Any())
            {
                BroadcastTopHunters(topHunters);
            }

            // Clear all cycle stats for next cycle
            lock (_cycleStatsLock)
            {
                foreach (var stats in _cycleStats.Values)
                {
                    stats.Reset();
                }
            }

            log.Info($"[PREDATOR:CYCLE] Cycle rewards complete - stats reset for next cycle");
        }

        /// <summary>
        /// Build efficient player lookup from bounty collections.
        /// Much faster than querying ClientService for each participant.
        /// </summary>
        private static Dictionary<string, GamePlayer> BuildPlayerLookup()
        {
            var lookup = new Dictionary<string, GamePlayer>();

            lock (_bountyLock)
            {
                // Add all normal bounty predators
                foreach (var bounty in _bounties)
                {
                    if (bounty.Predator != null)
                    {
                        string key = $"{bounty.Predator.Name}_{(int)bounty.Predator.Realm}";
                        lookup[key] = bounty.Predator;
                    }
                }

                // Add all stealth bounty predators
                foreach (var bounty in _stealthBounties)
                {
                    if (bounty.Predator != null)
                    {
                        string key = $"{bounty.Predator.Name}_{(int)bounty.Predator.Realm}";
                        lookup[key] = bounty.Predator;
                    }
                }
            }

            return lookup;
        }

        /// <summary>
        /// Apply realm rank scaling to RP awards using exponential decay.
        /// Scaling starts at RR41 and becomes very small by RR60+.
        /// </summary>
        private static int ApplyRealmRankScaling(int baseRP, int realmRank)
        {
            return realmRank switch
            {
                >= 60 => 1, // RR60+ gets minimal (1 RP)
                <= 40 => baseRP, // RR40 and below gets full award
                _ => (int)(baseRP * Math.Exp(-0.23 * (realmRank - 40))) // RR41-59 exponential decay
            };
        }

        /// <summary>
        /// Broadcast the top hunter leaderboard to all active hunters
        /// </summary>
        private static void BroadcastTopHunters(List<PredatorCycleStats> topHunters)
        {
            // Build trophy message
            var trophyMessage = "=== CYCLE COMPLETE - TOP HUNTERS ===\n";

            for (int i = 0; i < topHunters.Count; i++)
            {
                var hunter = topHunters[i];
                string medal = i switch
                {
                    0 => "1st",
                    1 => "2nd",
                    2 => "3rd",
                    3 => "4th",
                    4 => "5th",
                    _ => $"{i + 1}th"
                };

                trophyMessage += $"{medal}: {hunter.PlayerName} ({GetRealmDisplayName(hunter.Realm)}) - {hunter.KillsThisCycle} kills\n";
            }

            // Broadcast to all active hunters (both normal and stealth)
            List<PredatorBounty> allBounties;
            List<PredatorBounty> allStealthBounties;
            lock (_bountyLock)
            {
                allBounties = new List<PredatorBounty>(_bounties);
                allStealthBounties = new List<PredatorBounty>(_stealthBounties);
            }

            foreach (var bounty in allBounties)
            {
                if (IsPlayerValid(bounty.Predator))
                {
                    bounty.Predator.Out.SendMessage(trophyMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            foreach (var bounty in allStealthBounties)
            {
                if (IsPlayerValid(bounty.Predator))
                {
                    bounty.Predator.Out.SendMessage(trophyMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            log.Info($"[PREDATOR:CYCLE] Top hunters broadcast: {string.Join(", ", topHunters.Select(h => $"{h.PlayerName}:{h.KillsThisCycle}"))}");
        }

        // Portal Zone-In Locations (where players port into enemy frontiers via necklace/medallion)
        // These are 3000-unit radius safe zones that don't trigger timeout until player leaves and re-enters
        private const int PORTAL_ZONE_RADIUS = 3000;

        // Albion players porting to enemy realms
        private static readonly Point3D PORTAL_ODIN_FROM_ALB = new Point3D(596364, 631509, 5971);  // Region 240
        private static readonly Point3D PORTAL_EMAIN_FROM_ALB = new Point3D(475835, 343661, 4080);  // Region 241

        // Midgard players porting to enemy realms
        private static readonly Point3D PORTAL_HADRIAN_FROM_MID = new Point3D(655200, 293217, 4879);  // Region 239
        private static readonly Point3D PORTAL_EMAIN_FROM_MID = new Point3D(474107, 295199, 3871);  // Region 241

        // Hibernia players porting to enemy realms
        private static readonly Point3D PORTAL_ODIN_FROM_HIB = new Point3D(596055, 581400, 6031);  // Region 240
        private static readonly Point3D PORTAL_HADRIAN_FROM_HIB = new Point3D(605743, 293676, 4839);  // Region 239

        // Death Location Tracking System
        private static readonly List<PredatorDeathLocation> _deathLocations = new();
        private static readonly Dictionary<string, CombatReputation> _combatReputations = new();

        // Session-based discovery tracking - tracks cards discovered by each player this session
        private static readonly Dictionary<string, List<DiscoveredCard>> _sessionDiscoveries = new();

        // Thread safety locks - protects collections from concurrent access between Tick() and external calls
        private static readonly Lock _queueLock = new();
        private static readonly Lock _bountyLock = new();
        private static readonly Lock _deathLocationsLock = new();
        private static readonly Lock _reputationsLock = new();

        // Timing variables
        private static long lastMatchTick = 0;
        private static long lastResetTick = 0;
        private static long lastBoundsCheck = 0;
        private static long outofBoundsMessageCooldown = 10;
        private static long boundsCheckInterval = 5;

        public static PredatorService Instance { get; }

        static PredatorService()
        {
            Instance = new();
            InitializeLandmarks();
        }

        // ============= LANDMARK-BASED TRACKING SYSTEM =============

        /// <summary>
        /// Initialize hunting zone landmarks with their locations.
        /// Call this method to populate landmarks for all six hunting zones.
        /// </summary>
        private static void InitializeLandmarks()
        {
            // Odin's Gate (Zone 115 - Midgard Frontier)
            AddLandmark("Jamtland Border", 652218, 624771, 5580, ZONE_ODINS_GATE);
            AddLandmark("Bledmeer Crossroads", 646232, 612237, 5342, ZONE_ODINS_GATE);
            AddLandmark("Bledmeer Faste", 647870, 589792, 5609, ZONE_ODINS_GATE);
            AddLandmark("Hib Milegate", 624014, 584735, 5464, ZONE_ODINS_GATE);
            AddLandmark("West of Hib Milegate", 607786, 592873, 4296, ZONE_ODINS_GATE);
            AddLandmark("Bandit Camp", 626281, 610454, 6413, ZONE_ODINS_GATE);
            AddLandmark("Milegate Crossroads", 636780, 601852, 5495, ZONE_ODINS_GATE);
            AddLandmark("Alb Milegate", 622231, 601560, 5027, ZONE_ODINS_GATE);
            AddLandmark("West of Alb Milegate", 607835, 618162, 6077, ZONE_ODINS_GATE);

            // Jamtland Mountains (Zone 113 - Midgard Frontier)
            AddLandmark("Werewolf Hut", 715240, 640009, 4640, ZONE_JAMTLAND);
            AddLandmark("Blendrake Faste", 704141, 629117, 3808, ZONE_JAMTLAND);
            AddLandmark("Glenlock Faste", 705235, 657635, 4304, ZONE_JAMTLAND);
            AddLandmark("Central Jamtland", 686304, 643580, 4031, ZONE_JAMTLAND);
            AddLandmark("Hlidskialf Faste", 681291, 655735, 4408, ZONE_JAMTLAND);
            AddLandmark("Nottmoor Faste", 678190, 628981, 4712, ZONE_JAMTLAND);
            AddLandmark("Yggdra Border", 689953, 670342, 5698, ZONE_JAMTLAND);
            AddLandmark("Odin's Border", 655455, 627453, 5465, ZONE_JAMTLAND);

            // Hadrian's Wall (Zone 15 - Albion Frontier)
            AddLandmark("North of Mid Milegate", 643221, 308822, 2912, ZONE_HADRIANS_WALL);
            AddLandmark("Mid Milegate", 652085, 320936, 4305, ZONE_HADRIANS_WALL);
            AddLandmark("Stone Tower", 636133, 330133, 4894, ZONE_HADRIANS_WALL);
            AddLandmark("Templar Ruins", 607084, 329026, 4200, ZONE_HADRIANS_WALL);
            AddLandmark("Hib Milegate", 610042, 319127, 3872, ZONE_HADRIANS_WALL);
            AddLandmark("North of Hib Milegate", 622170, 305330, 3872, ZONE_HADRIANS_WALL);
            AddLandmark("Benowyc Crossroads", 625971, 342004, 4168, ZONE_HADRIANS_WALL);
            AddLandmark("Pennine Border", 610226, 351578, 4439, ZONE_HADRIANS_WALL);

            // Pennine Mountains (Zone 14 - Albion Frontier)
            AddLandmark("Hadrian's Border", 609075, 354273, 4202, ZONE_PENNINE);
            AddLandmark("Caer Erasleigh", 620249, 368365, 4768, ZONE_PENNINE);
            AddLandmark("Caer Sursbrooke", 581624, 367709, 4728, ZONE_PENNINE);
            AddLandmark("Caer Berkstead", 585145, 391875, 4744, ZONE_PENNINE);
            AddLandmark("Central Pennine", 603736, 388525, 5110, ZONE_PENNINE);
            AddLandmark("Caer Boldiam", 623067, 406378, 4208, ZONE_PENNINE);
            AddLandmark("Forest Sauvage Border", 596813, 416631, 5166, ZONE_PENNINE);
            AddLandmark("Snowdonia Border", 566559, 361666, 2552, ZONE_PENNINE);

            // Breifine (Zone 212 - Hibernia Frontier)
            AddLandmark("Crauchon Border", 386838, 373330, 2984, ZONE_BREIFINE);
            AddLandmark("Dun Bolg", 402920, 369448, 3872, ZONE_BREIFINE);
            AddLandmark("Dun nGed", 399018, 399605, 3472, ZONE_BREIFINE);
            AddLandmark("Dun da Behn", 430934, 402321, 4296, ZONE_BREIFINE);
            AddLandmark("Dun Crimthain", 435348, 367522, 3184, ZONE_BREIFINE);
            AddLandmark("Central Briefine", 416741, 388320, 2505, ZONE_BREIFINE);
            AddLandmark("Mt Collory Border", 405831, 414675, 1991, ZONE_BREIFINE);
            AddLandmark("Emain Border", 438334, 355920, 2615, ZONE_BREIFINE);

            // Emain Macha (Zone 214 - Hibernia Frontier)
            AddLandmark("Briefine Border", 439538, 350933, 2642, ZONE_EMAIN_MACHA);
            AddLandmark("Stone Tower", 440477, 337749, 3960, ZONE_EMAIN_MACHA);
            AddLandmark("Alb Milegate", 448779, 340593, 3456, ZONE_EMAIN_MACHA);
            AddLandmark("East of Alb Milegate", 463473, 336596, 1107, ZONE_EMAIN_MACHA);
            AddLandmark("Broken Tower", 426970, 338132, 5662, ZONE_EMAIN_MACHA);
            AddLandmark("Crauchon Crossroads", 439400, 316673, 3791, ZONE_EMAIN_MACHA);
            AddLandmark("Mid Milegate", 448519, 298613, 4256, ZONE_EMAIN_MACHA);
            AddLandmark("Northwest Lake", 432400, 297698, 4331, ZONE_EMAIN_MACHA);
            AddLandmark("East of Mid Milegate", 465075, 308999, 3369, ZONE_EMAIN_MACHA);

            log.Info("[PREDATOR] Landmark system initialized with 50 landmarks across 6 zones (Odin's Gate: 9, Jamtland: 8, Hadrian's Wall: 8, Pennine: 8, Breifine: 8, Emain Macha: 9)");
        }

        /// <summary>
        /// Add a landmark to a specific zone
        /// </summary>
        public static void AddLandmark(string name, int x, int y, int z, ushort zoneID)
        {
            if (!_huntLandmarks.ContainsKey(zoneID))
            {
                _huntLandmarks[zoneID] = new List<HuntLandmark>();
            }

            var landmark = new HuntLandmark(name, x, y, z, zoneID);
            _huntLandmarks[zoneID].Add(landmark);
            log.Debug($"[PREDATOR] Added landmark '{name}' to zone {zoneID} at ({x}, {y}, {z})");
        }

        /// <summary>
        /// Get landmark-based location description for prey.
        /// Returns "near [landmark]" if within half of VISIBILITY_DISTANCE, or "between [landmark1] and [landmark2]" otherwise.
        /// Includes compass direction for additional context.
        /// </summary>
        private static string GetLandmarkBasedLocation(GamePlayer prey, GamePlayer predator)
        {
            if (prey?.CurrentZone == null)
                return string.Empty;

            // Get landmarks for this zone
            if (!_huntLandmarks.TryGetValue(prey.CurrentZone.ID, out var landmarks) || !landmarks.Any())
                return string.Empty; // No landmarks configured for this zone

            // Find all landmarks sorted by distance
            var sortedLandmarks = landmarks
                .Select(lm => new { Landmark = lm, Distance = lm.GetDistanceTo(prey) })
                .OrderBy(x => x.Distance)
                .ToList();

            if (!sortedLandmarks.Any())
                return string.Empty;

            var nearest = sortedLandmarks.First();
            var direction = GetCardinalDirection(prey.GetHeading(predator));

            // Check if prey is "near" the nearest landmark (within half of VISIBILITY_DISTANCE)
            if (nearest.Distance <= WorldMgr.VISIBILITY_DISTANCE / 2)
            {
                return $"near {nearest.Landmark.Name} to the {direction}";
            }

            // Not near any landmark - find the two nearest landmarks for "between" description
            if (sortedLandmarks.Count >= 2)
            {
                var secondNearest = sortedLandmarks[1];
                return $"between {nearest.Landmark.Name} and {secondNearest.Landmark.Name} to the {direction}";
            }

            // Only one landmark in zone - just say direction from it
            return $"from {nearest.Landmark.Name} to the {direction}";
        }

        // Realm-specific message helper methods
        private static string GetJoinMessage(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "You take up the King's Blade. The throne will name your mark.",
                eRealm.Hibernia => "You join the Severing. The druids will mark a thread to cut.",
                eRealm.Midgard => "You take the Frost Pact. Skadi will mark your prey, Fenris will sharpen your bite, and Hel awaits their soul.",
                _ => "The Taskmaster acknowledges you. Your mark will be assigned soon."
            };
        }

        private static string GetAssignmentMessage(eRealm realm, string targetName, string zoneName)
        {
            return realm switch
            {
                eRealm.Albion => $"The King names {targetName} as your mark. Strike them down in {zoneName}!",
                eRealm.Hibernia => $"The seers have woven {targetName}'s fate. Sever their thread in {zoneName}.",
                eRealm.Midgard => $"Skadi marks {targetName} as your prey. Hunt them in {zoneName} and send them to Hel's halls.",
                _ => $"Your mark is {targetName}, last seen in {zoneName}."
            };
        }

        private static string GetPredatorVictoryBroadcast(eRealm predatorRealm, string predatorName, string preyName, string locationMessage)
        {
            return predatorRealm switch
            {
                eRealm.Albion => $"The King's Blade strikes! {predatorName} claims {preyName} in {locationMessage}!",
                eRealm.Hibernia => $"Thread severed! {predatorName} cuts {preyName}'s fate in {locationMessage}!",
                eRealm.Midgard => $"Winter's Teeth claim another! {predatorName} drags {preyName} to Hel's frozen realm in {locationMessage}!",
                _ => $"{predatorName} has defeated {preyName} in {locationMessage}!"
            };
        }

        private static string GetPreyVictoryBroadcast(eRealm preyRealm, string preyName, string predatorName, string locationMessage)
        {
            return preyRealm switch
            {
                eRealm.Albion => $"The blade breaks! {preyName} shatters {predatorName} in {locationMessage}!",
                eRealm.Hibernia => $"The thread tangles! {preyName} severs {predatorName} instead in {locationMessage}!",
                eRealm.Midgard => $"The tooth breaks! {preyName} shatters {predatorName} and defies winter's claim in {locationMessage}!",
                _ => $"{preyName} has defeated their hunter {predatorName} in {locationMessage}!"
            };
        }

        private static string GetValidZoneNamesForRealm(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Pennine Mountains or Hadrian's Wall",
                eRealm.Hibernia => "Emain Macha or Breifine",
                eRealm.Midgard => "Jamtland Mountains or Odin's Gate",
                _ => "valid hunting zones"
            };
        }

        public override void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt == null)
            {
                List<PredatorBounty> bountiesToNotify;
                List<PredatorBounty> stealthBountiesToNotify;
                List<GamePlayer> queuedToNotify;
                List<GamePlayer> stealthQueuedToNotify;

                lock (_bountyLock)
                {
                    if (_bounties.Count == 0 && _stealthBounties.Count == 0)
                    {
                        lock (_queueLock)
                        {
                            if (_queuedPlayers.Count == 0 && _stealthQueuedPlayers.Count == 0)
                                goto SkipShutdown;
                        }
                    }

                    bountiesToNotify = new List<PredatorBounty>(_bounties);
                    stealthBountiesToNotify = new List<PredatorBounty>(_stealthBounties);
                }

                lock (_queueLock)
                {
                    queuedToNotify = new List<GamePlayer>(_queuedPlayers);
                    stealthQueuedToNotify = new List<GamePlayer>(_stealthQueuedPlayers);
                }

                log.Info($"[PREDATOR] Taskmaster has become inactive. Gracefully ending all active hunts.");

                foreach (var bounty in bountiesToNotify)
                {
                    if (IsPlayerValid(bounty.Predator))
                    {
                        bounty.Predator.Out.SendMessage(
                            "The Taskmaster withdraws from the frontiers. Your mark fades.",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }
                }

                foreach (var stealthBounty in stealthBountiesToNotify)
                {
                    if (IsPlayerValid(stealthBounty.Predator))
                    {
                        stealthBounty.Predator.Out.SendMessage(
                            "The Taskmaster withdraws from the frontiers. Your mark fades.",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }
                }

                foreach (var queuedPlayer in queuedToNotify)
                {
                    if (IsPlayerValid(queuedPlayer))
                    {
                        queuedPlayer.Out.SendMessage(
                            "The Taskmaster withdraws from the frontiers. All marks are suspended.",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }
                }

                foreach (var stealthQueuedPlayer in stealthQueuedToNotify)
                {
                    if (IsPlayerValid(stealthQueuedPlayer))
                    {
                        stealthQueuedPlayer.Out.SendMessage(
                            "The Taskmaster withdraws from the frontiers. All marks are suspended.",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }
                }

                lock (_bountyLock)
                {
                    _bounties.Clear();
                    _stealthBounties.Clear();
                }

                lock (_queueLock)
                {
                    _queuedPlayers.Clear();
                    _stealthQueuedPlayers.Clear();
                    // SECONDARY QUEUE DISABLED
                    // _secondaryQueuedPlayers.Clear();
                }

                PlayersOnCooldown.Clear();
                HunterMessagingCooldowns.Clear();
                OutOfBoundsTracking.Clear();
                OutOfBoundsMessagingCooldowns.Clear();

                log.Info($"[PREDATOR] All hunts ended gracefully due to Taskmaster departure");
                return;
            }

            SkipShutdown:

            if (lastMatchTick + Properties.PREDATOR_MATCH_INTERVAL * 1000 <= currentTime) // seconds
            {
                try
                {
                    FillWaitingPlayers(); //make a new bounty for any players waiting in the queue (both normal and stealth)
                    MatchPlayers(); //assign prey only to hunters who don't already have targets
                    MatchStealthPlayers(); //assign stealth prey only to stealth hunters who don't already have targets
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to match players: {e}");
                }

                lastMatchTick = currentTime;
            }

            if (lastResetTick + Properties.PREDATOR_RESET_INTERVAL * 60000 <= currentTime) // minutes
            {
                try
                {
                    FullReset();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to reset PredatorManager: {e}");
                }

                lastResetTick = currentTime;
            }

            CleanupExpiredDeathLocations();

            List<PredatorBounty> bountiesToProcess;
            lock (_bountyLock)
            {
                bountiesToProcess = new List<PredatorBounty>(_bounties);
            }

            var bountiesToRemove = new List<PredatorBounty>();

            foreach (var bounty in bountiesToProcess)
            {
                try
                {
                    if (!HunterMessagingCooldowns.ContainsKey(bounty.Predator))
                        HunterMessagingCooldowns.Add(bounty.Predator, 0);

                    var messageCooldown = GetTrackingMessageCooldown(bounty.GetCurrentTrackingStage());
                    if (HunterMessagingCooldowns[bounty.Predator] + messageCooldown * 1000 <= currentTime)
                    {
                        BroadcastPreyMessage(bounty.Predator);
                        HunterMessagingCooldowns[bounty.Predator] = currentTime + (Util.Random(2000) - 1000);
                    }

                    if (lastBoundsCheck + boundsCheckInterval * 1000 <= currentTime)
                    {
                        if (bounty.Predator == null || bounty.Predator.ObjectState == GameObject.eObjectState.Deleted)
                        {
                            HandleCriticalViolation(bounty, bounty.Predator, "Player disconnected/offline");
                            bountiesToRemove.Add(bounty);
                            continue;
                        }

                        if (bounty.Predator.ObjectState != GameObject.eObjectState.Active)
                            continue;

                        if (bounty.Predator.Client?.Account == null || !bounty.Predator.Client.IsPlaying)
                        {
                            HandleCriticalViolation(bounty, bounty.Predator, "Player disconnected/offline");
                            bountiesToRemove.Add(bounty);
                            continue;
                        }

                        bool playerIsDead = !bounty.Predator.IsAlive;

                        if (playerIsDead && !bounty.IsPaused)
                        {
                            bounty.IsPaused = true;
                            bounty.PauseStartTime = currentTime;
                            bounty.LastPauseNotificationTime = currentTime;
                            bounty.Prey = null;
                            log.Info($"[PREDATOR] {bounty.Predator.Name} hunt paused due to death, target cleared");

                            bounty.Predator.Out.SendMessage(
                                "Your hunt has been paused. Respawn and return to the hunt zone to resume.",
                                eChatType.CT_Important,
                                eChatLoc.CL_SystemWindow);
                        }
                        else if (!playerIsDead && bounty.IsPaused)
                        {
                            bool isInBounds = !IsPlayerOutOfBounds(bounty.Predator);

                            if (isInBounds)
                            {
                                bounty.IsPaused = false;
                                long pauseDuration = (currentTime - bounty.PauseStartTime) / 1000;
                                log.Info($"[PREDATOR] {bounty.Predator.Name} hunt resumed after {pauseDuration}s pause");

                                bounty.Predator.Out.SendMessage(
                                    "Your hunt begins. The trail awaits...",
                                    eChatType.CT_Important,
                                    eChatLoc.CL_SystemWindow);

                                bounty.CurrentViolationStartTime = 0;
                                bounty.InGracePeriod = false;
                            }
                        }

                        if (bounty.IsPaused)
                        {
                            long pauseDuration = currentTime - bounty.PauseStartTime;

                            if (pauseDuration >= 900000)
                            {
                                log.Info($"[PREDATOR] {bounty.Predator.Name} exceeded 15 minute pause limit - removing from queue");

                                bounty.Predator.Out.SendMessage(
                                    "You have been paused too long. Your hunt has ended.",
                                    eChatType.CT_Important,
                                    eChatLoc.CL_SystemWindow);

                                CleanupAndDisqualifyPlayer(bounty.Predator, null);
                                bountiesToRemove.Add(bounty);
                                continue;
                            }

                            if (bounty.LastPauseNotificationTime + 30000 <= currentTime)
                            {
                                // Determine why they're paused and show appropriate message
                                if (!bounty.Predator.IsAlive)
                                {
                                    bounty.Predator.Out.SendMessage(
                                        "Your hunt remains paused. Respawn and return to the hunt zone to resume.",
                                        eChatType.CT_System,
                                        eChatLoc.CL_SystemWindow);
                                }
                                else if (IsPlayerOutOfBounds(bounty.Predator))
                                {
                                    bounty.Predator.Out.SendMessage(
                                        "Your hunt remains paused. Return to the hunting grounds (Emain Macha or Breifine) to begin.",
                                        eChatType.CT_System,
                                        eChatLoc.CL_SystemWindow);
                                }

                                bounty.LastPauseNotificationTime = currentTime;
                            }

                            continue;
                        }

                        if (bounty.Predator.Group != null)
                        {
                            HandleCriticalViolation(bounty, bounty.Predator, "Joined a group");
                            bountiesToRemove.Add(bounty);
                            continue;
                        }

                        // Portal zone tracking: Update flag if player has left the portal zone
                        bool isInPortalZone = IsInPortalZone(bounty.Predator);
                        if (!isInPortalZone && !bounty.HasLeftPortalZone)
                        {
                            // Player has left the portal zone for the first time
                            bounty.HasLeftPortalZone = true;
                            log.Debug($"[PREDATOR] {bounty.Predator.Name} has left the portal zone - portal camping protection now active");
                        }

                        // Check out-of-bounds, but skip portal zones if player hasn't left yet
                        bool shouldCheckOOB = !bounty.IsPaused;
                        if (shouldCheckOOB && isInPortalZone && !bounty.HasLeftPortalZone)
                        {
                            // Player is still in initial portal zone - paused state, no timeout
                            shouldCheckOOB = false;

                            // Clear any pre-existing violation state from before they ported
                            if (bounty.CurrentViolationStartTime > 0)
                            {
                                log.Info($"[PREDATOR] Clearing previous violation for {bounty.Predator.Name} - now in safe portal zone");
                                bounty.CurrentViolationStartTime = 0;
                                bounty.CurrentSeverity = OutOfBoundsSeverity.Moderate;
                                bounty.InGracePeriod = false;
                                OutOfBoundsMessagingCooldowns.Remove(bounty.Predator);
                            }
                        }

                        if (shouldCheckOOB && IsPlayerOutOfBounds(bounty.Predator))
                        {
                            var severity = GetViolationSeverity(bounty.Predator);

                            if (severity == OutOfBoundsSeverity.Critical)
                            {
                                HandleCriticalViolation(bounty, bounty.Predator, $"Entered Darkness Falls (Zone {bounty.Predator.CurrentZone?.ID})");
                                bountiesToRemove.Add(bounty);
                                continue;
                            }

                            if (bounty.CurrentViolationStartTime == 0)
                            {
                                bounty.CurrentViolationStartTime = currentTime;
                                bounty.CurrentSeverity = severity;
                                bounty.InGracePeriod = true;
                                bounty.ViolationCount++;

                                string violationDesc = GetViolationDescription(bounty.Predator);
                                string severityName = severity == OutOfBoundsSeverity.Severe ? $"SEVERE ({violationDesc})" : "MODERATE (beyond hunt boundary)";
                                log.Info($"[PREDATOR] {severityName} violation started - {bounty.Predator.Name} ({bounty.Predator.Realm}) in {bounty.Predator.CurrentZone?.Description ?? "Unknown Zone"}");
                            }

                            int elapsedSeconds = (int)((currentTime - bounty.CurrentViolationStartTime) / 1000);
                            int gracePeriod = GetGracePeriod(severity, bounty);
                            int activeTimeout = GetActiveTimeout(severity);

                            if (bounty.InGracePeriod)
                            {
                                if (elapsedSeconds >= gracePeriod)
                                {
                                    bounty.InGracePeriod = false;
                                    log.Info($"[PREDATOR] Grace period expired for {bounty.Predator.Name} - entering active timeout phase");
                                }
                            }

                            if (!bounty.InGracePeriod)
                            {
                                int timeoutElapsed = elapsedSeconds - gracePeriod;
                                bounty.TotalOutOfBoundsTime = Math.Min(bounty.TotalOutOfBoundsTime + 1, Properties.PREDATOR_MAX_TOTAL_OOB_TIME);

                                if (bounty.TotalOutOfBoundsTime >= Properties.PREDATOR_MAX_TOTAL_OOB_TIME)
                                {
                                    log.Info($"[PREDATOR] Cumulative OOB limit reached - {bounty.Predator.Name} ({bounty.TotalOutOfBoundsTime}s total)");

                                    bounty.Predator.Out.SendMessage(
                                        "You've strayed too far for too long. Your mark is lost.",
                                        eChatType.CT_Important,
                                        eChatLoc.CL_SystemWindow);

                                    CleanupAndDisqualifyPlayer(bounty.Predator, null);
                                    bountiesToRemove.Add(bounty);
                                    continue;
                                }

                                if (timeoutElapsed >= activeTimeout)
                                {
                                    string violationDesc = GetViolationDescription(bounty.Predator);
                                    log.Info($"[PREDATOR] Active timeout expired - {bounty.Predator.Name} disqualified for {violationDesc}");

                                    bounty.Predator.Out.SendMessage(
                                        "You've abandoned the field. Your mark slips away.",
                                        eChatType.CT_Important,
                                        eChatLoc.CL_SystemWindow);

                                    CleanupAndDisqualifyPlayer(bounty.Predator, null);
                                    bountiesToRemove.Add(bounty);
                                    continue;
                                }

                                if (OutOfBoundsMessagingCooldowns.GetValueOrDefault(bounty.Predator, 0) + outofBoundsMessageCooldown * 1000 <= currentTime)
                                {
                                    int timeLeft = activeTimeout - timeoutElapsed;
                                    string violationDesc = GetViolationDescription(bounty.Predator);
                                    string message = $"WARNING: You are {violationDesc}. Return in {timeLeft}s or be disqualified. (Total OOB: {bounty.TotalOutOfBoundsTime}s / {Properties.PREDATOR_MAX_TOTAL_OOB_TIME}s)";

                                    bounty.Predator.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                    OutOfBoundsMessagingCooldowns[bounty.Predator] = currentTime;
                                }
                            }
                            else
                            {
                                if (OutOfBoundsMessagingCooldowns.GetValueOrDefault(bounty.Predator, 0) + outofBoundsMessageCooldown * 1000 <= currentTime)
                                {
                                    int graceLeft = gracePeriod - elapsedSeconds;
                                    string violationDesc = GetViolationDescription(bounty.Predator);
                                    string message = $"You are {violationDesc}. Grace period: {graceLeft}s remaining before penalties begin.";

                                    bounty.Predator.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    OutOfBoundsMessagingCooldowns[bounty.Predator] = currentTime;
                                }
                            }
                        }
                        else
                        {
                            if (bounty.CurrentViolationStartTime > 0)
                            {
                                log.Info($"[PREDATOR] Player {bounty.Predator.Name} ({bounty.Predator.Realm}) returned to valid hunting grounds (violations: {bounty.ViolationCount}, total OOB: {bounty.TotalOutOfBoundsTime}s)");

                                bounty.CurrentViolationStartTime = 0;
                                bounty.CurrentSeverity = OutOfBoundsSeverity.Moderate;
                                bounty.InGracePeriod = false;
                                OutOfBoundsMessagingCooldowns.Remove(bounty.Predator);
                            }
                        }

                        // Validate assigned prey is still valid
                        if (bounty.Prey != null)
                        {
                            bool preyIsOffline = !IsPlayerValid(bounty.Prey);
                            bool preyIsOOB = IsPlayerOutOfBounds(bounty.Prey);

                            // Immediately remove offline prey
                            if (preyIsOffline)
                            {
                                log.Info($"[PREDATOR] Prey {bounty.Prey.Name} disconnected - clearing from {bounty.Predator.Name}'s hunt");
                                bounty.Prey = null;
                            }
                            // Check if OOB prey
                            else if (preyIsOOB)
                            {
                                var preyBounty = GetBountyForPredator(bounty.Prey);

                                if (preyBounty != null)
                                {
                                    // Prey is an active predator - ensure their bounty is tracking OOB
                                    if (preyBounty.CurrentViolationStartTime == 0)
                                    {
                                        // Not tracking yet - start OOB tracking on their predator bounty
                                        preyBounty.CurrentViolationStartTime = currentTime;
                                        preyBounty.CurrentSeverity = GetViolationSeverity(bounty.Prey);
                                        preyBounty.InGracePeriod = true;
                                        preyBounty.ViolationCount++;

                                        string severityName = preyBounty.CurrentSeverity == OutOfBoundsSeverity.Severe ? "SEVERE (keep camping)" : "MODERATE (beyond hunt boundary)";
                                        log.Info($"[PREDATOR] {severityName} violation started for prey-predator {bounty.Prey.Name} ({bounty.Prey.Realm}) in {bounty.Prey.CurrentZone?.Description ?? "Unknown Zone"}");
                                    }
                                    else
                                    {
                                        // Already tracking - check if grace period expired
                                        long oobDuration = (currentTime - preyBounty.CurrentViolationStartTime) / 1000;
                                        int gracePeriod = GetGracePeriod(preyBounty.CurrentSeverity, preyBounty);

                                        if (oobDuration >= gracePeriod)
                                        {
                                            log.Info($"[PREDATOR] Prey-predator {bounty.Prey.Name} exceeded OOB grace ({oobDuration}s) - removing as prey from {bounty.Predator.Name}");
                                            bounty.Prey = null;
                                        }
                                    }
                                }
                                // SECONDARY QUEUE DISABLED - This else block is no longer needed
                                // else
                                // {
                                //     // Prey is from secondary queue - immediately remove if OOB
                                //     log.Info($"[PREDATOR] Secondary queue prey {bounty.Prey.Name} is OOB - immediately removing from {bounty.Predator.Name}'s hunt");
                                //     bounty.Prey = null;
                                // }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to message hunter: {e}");
                }

                // Helper method to format and send the message
                static void SendOutOfBoundsMessage(GamePlayer player, TimeSpan timeLeft)
                {
                    string message = $"You are out of bounds. You have {timeLeft.Minutes}m {timeLeft.Seconds}s to return to the hunt.";
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            // Update bounds check timestamp after processing all bounties
            if (lastBoundsCheck + boundsCheckInterval * 1000 <= currentTime)
            {
                lastBoundsCheck = currentTime;
            }

            foreach (var bounty in bountiesToRemove)
            {
                RemovePlayer(bounty.Predator);
            }

            // Process stealth bounties
            List<PredatorBounty> stealthBountiesToProcess;
            lock (_bountyLock)
            {
                stealthBountiesToProcess = new List<PredatorBounty>(_stealthBounties);
            }

            var stealthBountiesToRemove = new List<PredatorBounty>();

            foreach (var bounty in stealthBountiesToProcess)
            {
                try
                {
                    if (!HunterMessagingCooldowns.ContainsKey(bounty.Predator))
                        HunterMessagingCooldowns.Add(bounty.Predator, 0);

                    var messageCooldown = GetTrackingMessageCooldown(bounty.GetCurrentTrackingStage());
                    if (HunterMessagingCooldowns[bounty.Predator] + messageCooldown * 1000 <= currentTime)
                    {
                        BroadcastPreyMessage(bounty.Predator);
                        HunterMessagingCooldowns[bounty.Predator] = currentTime + (Util.Random(2000) - 1000);
                    }

                    if (lastBoundsCheck + boundsCheckInterval * 1000 <= currentTime)
                    {
                        if (bounty.Predator == null || bounty.Predator.ObjectState == GameObject.eObjectState.Deleted)
                        {
                            HandleCriticalViolation(bounty, bounty.Predator, "Player disconnected/offline");
                            stealthBountiesToRemove.Add(bounty);
                            continue;
                        }

                        if (bounty.Predator.ObjectState != GameObject.eObjectState.Active)
                            continue;

                        if (bounty.Predator.Client?.Account == null || !bounty.Predator.Client.IsPlaying)
                        {
                            HandleCriticalViolation(bounty, bounty.Predator, "Player disconnected/offline");
                            stealthBountiesToRemove.Add(bounty);
                            continue;
                        }

                        bool playerIsDead = !bounty.Predator.IsAlive;

                        if (playerIsDead && !bounty.IsPaused)
                        {
                            bounty.IsPaused = true;
                            bounty.PauseStartTime = currentTime;
                            bounty.LastPauseNotificationTime = currentTime;
                            bounty.Prey = null;
                            log.Info($"[PREDATOR:STEALTH] {bounty.Predator.Name} hunt paused due to death, target cleared");

                            bounty.Predator.Out.SendMessage(
                                "Your hunt has been paused. Respawn and return to the hunt zone to resume.",
                                eChatType.CT_Important,
                                eChatLoc.CL_SystemWindow);
                        }
                        else if (!playerIsDead && bounty.IsPaused)
                        {
                            bool isInBounds = !IsPlayerOutOfBounds(bounty.Predator);

                            if (isInBounds)
                            {
                                bounty.IsPaused = false;
                                long pauseDuration = (currentTime - bounty.PauseStartTime) / 1000;
                                log.Info($"[PREDATOR:STEALTH] {bounty.Predator.Name} hunt resumed after {pauseDuration}s pause");

                                bounty.Predator.Out.SendMessage(
                                    "Your hunt begins. The trail awaits...",
                                    eChatType.CT_Important,
                                    eChatLoc.CL_SystemWindow);

                                bounty.CurrentViolationStartTime = 0;
                                bounty.InGracePeriod = false;
                            }
                        }

                        if (bounty.IsPaused)
                        {
                            long pauseDuration = currentTime - bounty.PauseStartTime;

                            if (pauseDuration >= 900000)
                            {
                                log.Info($"[PREDATOR:STEALTH] {bounty.Predator.Name} exceeded 15 minute pause limit - removing from queue");

                                bounty.Predator.Out.SendMessage(
                                    "You have been paused too long. Your hunt has ended.",
                                    eChatType.CT_Important,
                                    eChatLoc.CL_SystemWindow);

                                CleanupAndDisqualifyPlayer(bounty.Predator, null);
                                stealthBountiesToRemove.Add(bounty);
                                continue;
                            }

                            if (bounty.LastPauseNotificationTime + 30000 <= currentTime)
                            {
                                // Determine why they're paused and show appropriate message
                                if (!bounty.Predator.IsAlive)
                                {
                                    bounty.Predator.Out.SendMessage(
                                        "Your hunt remains paused. Respawn and return to the hunt zone to resume.",
                                        eChatType.CT_System,
                                        eChatLoc.CL_SystemWindow);
                                }
                                else if (IsPlayerOutOfBounds(bounty.Predator))
                                {
                                    bounty.Predator.Out.SendMessage(
                                        "Your hunt remains paused. Return to the hunting grounds (Emain Macha or Breifine) to begin.",
                                        eChatType.CT_System,
                                        eChatLoc.CL_SystemWindow);
                                }

                                bounty.LastPauseNotificationTime = currentTime;
                            }

                            continue;
                        }

                        if (bounty.Predator.Group != null)
                        {
                            HandleCriticalViolation(bounty, bounty.Predator, "Joined a group");
                            stealthBountiesToRemove.Add(bounty);
                            continue;
                        }

                        // Portal zone tracking: Update flag if player has left the portal zone
                        bool isInPortalZone = IsInPortalZone(bounty.Predator);
                        if (!isInPortalZone && !bounty.HasLeftPortalZone)
                        {
                            bounty.HasLeftPortalZone = true;
                            log.Debug($"[PREDATOR:STEALTH] {bounty.Predator.Name} has left the portal zone - portal camping protection now active");
                        }

                        // Check out-of-bounds
                        bool shouldCheckOOB = !bounty.IsPaused;
                        if (shouldCheckOOB && isInPortalZone && !bounty.HasLeftPortalZone)
                        {
                            shouldCheckOOB = false;

                            if (bounty.CurrentViolationStartTime > 0)
                            {
                                log.Info($"[PREDATOR:STEALTH] Clearing previous violation for {bounty.Predator.Name} - now in safe portal zone");
                                bounty.CurrentViolationStartTime = 0;
                                bounty.CurrentSeverity = OutOfBoundsSeverity.Moderate;
                                bounty.InGracePeriod = false;
                                OutOfBoundsMessagingCooldowns.Remove(bounty.Predator);
                            }
                        }

                        if (shouldCheckOOB && IsPlayerOutOfBounds(bounty.Predator))
                        {
                            var severity = GetViolationSeverity(bounty.Predator);

                            if (severity == OutOfBoundsSeverity.Critical)
                            {
                                HandleCriticalViolation(bounty, bounty.Predator, $"Entered Darkness Falls (Zone {bounty.Predator.CurrentZone?.ID})");
                                stealthBountiesToRemove.Add(bounty);
                                continue;
                            }

                            if (bounty.CurrentViolationStartTime == 0)
                            {
                                bounty.CurrentViolationStartTime = currentTime;
                                bounty.CurrentSeverity = severity;
                                bounty.InGracePeriod = true;
                                bounty.ViolationCount++;

                                string violationDesc = GetViolationDescription(bounty.Predator);
                                string severityName = severity == OutOfBoundsSeverity.Severe ? $"SEVERE ({violationDesc})" : "MODERATE (beyond hunt boundary)";
                                log.Info($"[PREDATOR:STEALTH] {severityName} violation started - {bounty.Predator.Name} ({bounty.Predator.Realm}) in {bounty.Predator.CurrentZone?.Description ?? "Unknown Zone"}");
                            }

                            int elapsedSeconds = (int)((currentTime - bounty.CurrentViolationStartTime) / 1000);
                            int gracePeriod = GetGracePeriod(severity, bounty);
                            int activeTimeout = GetActiveTimeout(severity);

                            if (bounty.InGracePeriod)
                            {
                                if (elapsedSeconds >= gracePeriod)
                                {
                                    bounty.InGracePeriod = false;
                                    log.Info($"[PREDATOR:STEALTH] Grace period expired for {bounty.Predator.Name} - entering active timeout phase");
                                }
                            }

                            if (!bounty.InGracePeriod)
                            {
                                int timeoutElapsed = elapsedSeconds - gracePeriod;
                                bounty.TotalOutOfBoundsTime = Math.Min(bounty.TotalOutOfBoundsTime + 1, Properties.PREDATOR_MAX_TOTAL_OOB_TIME);

                                if (bounty.TotalOutOfBoundsTime >= Properties.PREDATOR_MAX_TOTAL_OOB_TIME)
                                {
                                    log.Info($"[PREDATOR:STEALTH] Cumulative OOB limit reached - {bounty.Predator.Name} ({bounty.TotalOutOfBoundsTime}s total)");

                                    bounty.Predator.Out.SendMessage(
                                        "You've strayed too far for too long. Your mark is lost.",
                                        eChatType.CT_Important,
                                        eChatLoc.CL_SystemWindow);

                                    CleanupAndDisqualifyPlayer(bounty.Predator, null);
                                    stealthBountiesToRemove.Add(bounty);
                                    continue;
                                }

                                if (timeoutElapsed >= activeTimeout)
                                {
                                    string violationDesc = GetViolationDescription(bounty.Predator);
                                    log.Info($"[PREDATOR:STEALTH] Active timeout expired - {bounty.Predator.Name} disqualified for {violationDesc}");

                                    bounty.Predator.Out.SendMessage(
                                        "You've abandoned the field. Your mark slips away.",
                                        eChatType.CT_Important,
                                        eChatLoc.CL_SystemWindow);

                                    CleanupAndDisqualifyPlayer(bounty.Predator, null);
                                    stealthBountiesToRemove.Add(bounty);
                                    continue;
                                }

                                if (OutOfBoundsMessagingCooldowns.GetValueOrDefault(bounty.Predator, 0) + outofBoundsMessageCooldown * 1000 <= currentTime)
                                {
                                    int timeLeft = activeTimeout - timeoutElapsed;
                                    string violationDesc = GetViolationDescription(bounty.Predator);
                                    string message = $"WARNING: You are {violationDesc}. Return in {timeLeft}s or be disqualified. (Total OOB: {bounty.TotalOutOfBoundsTime}s / {Properties.PREDATOR_MAX_TOTAL_OOB_TIME}s)";

                                    bounty.Predator.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                    OutOfBoundsMessagingCooldowns[bounty.Predator] = currentTime;
                                }
                            }
                            else
                            {
                                if (OutOfBoundsMessagingCooldowns.GetValueOrDefault(bounty.Predator, 0) + outofBoundsMessageCooldown * 1000 <= currentTime)
                                {
                                    int graceLeft = gracePeriod - elapsedSeconds;
                                    string violationDesc = GetViolationDescription(bounty.Predator);
                                    string message = $"You are {violationDesc}. Grace period: {graceLeft}s remaining before penalties begin.";

                                    bounty.Predator.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    OutOfBoundsMessagingCooldowns[bounty.Predator] = currentTime;
                                }
                            }
                        }
                        else
                        {
                            if (bounty.CurrentViolationStartTime > 0)
                            {
                                log.Info($"[PREDATOR:STEALTH] Player {bounty.Predator.Name} ({bounty.Predator.Realm}) returned to valid hunting grounds (violations: {bounty.ViolationCount}, total OOB: {bounty.TotalOutOfBoundsTime}s)");

                                bounty.CurrentViolationStartTime = 0;
                                bounty.CurrentSeverity = OutOfBoundsSeverity.Moderate;
                                bounty.InGracePeriod = false;
                                OutOfBoundsMessagingCooldowns.Remove(bounty.Predator);
                            }
                        }

                        // Validate assigned prey is still valid
                        if (bounty.Prey != null)
                        {
                            bool preyIsOffline = !IsPlayerValid(bounty.Prey);
                            bool preyIsOOB = IsPlayerOutOfBounds(bounty.Prey);

                            if (preyIsOffline)
                            {
                                log.Info($"[PREDATOR:STEALTH] Prey {bounty.Prey.Name} disconnected - clearing from {bounty.Predator.Name}'s hunt");
                                bounty.Prey = null;
                            }
                            else if (preyIsOOB)
                            {
                                var preyBounty = GetStealthBountyForPredator(bounty.Prey);

                                if (preyBounty != null)
                                {
                                    if (preyBounty.CurrentViolationStartTime == 0)
                                    {
                                        preyBounty.CurrentViolationStartTime = currentTime;
                                        preyBounty.CurrentSeverity = GetViolationSeverity(bounty.Prey);
                                        preyBounty.InGracePeriod = true;
                                        preyBounty.ViolationCount++;

                                        string severityName = preyBounty.CurrentSeverity == OutOfBoundsSeverity.Severe ? "SEVERE (keep camping)" : "MODERATE (beyond hunt boundary)";
                                        log.Info($"[PREDATOR:STEALTH] {severityName} violation started for prey-predator {bounty.Prey.Name} ({bounty.Prey.Realm}) in {bounty.Prey.CurrentZone?.Description ?? "Unknown Zone"}");
                                    }
                                    else
                                    {
                                        long oobDuration = (currentTime - preyBounty.CurrentViolationStartTime) / 1000;
                                        int gracePeriod = GetGracePeriod(preyBounty.CurrentSeverity, preyBounty);

                                        if (oobDuration >= gracePeriod)
                                        {
                                            log.Info($"[PREDATOR:STEALTH] Prey-predator {bounty.Prey.Name} exceeded OOB grace ({oobDuration}s) - removing as prey from {bounty.Predator.Name}");
                                            bounty.Prey = null;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to message stealth hunter: {e}");
                }
            }

            foreach (var bounty in stealthBountiesToRemove)
            {
                RemovePlayer(bounty.Predator);
            }

            // SECONDARY QUEUE DISABLED
            // if (lastBoundsCheck + boundsCheckInterval * 1000 <= currentTime)
            // {
            //     CleanupSecondaryQueue();
            // }
        }

        public static void FullReset()
        {
            // Process cycle rewards BEFORE clearing bounties
            try
            {
                ProcessCycleRewards();
            }
            catch (Exception e)
            {
                log.Error($"[PREDATOR:CYCLE] Error processing cycle rewards during reset: {e.Message}", e);
            }

            // Reset normal bounties
            List<PredatorBounty> bountySnapshot;
            lock (_bountyLock)
            {
                bountySnapshot = new List<PredatorBounty>(_bounties);
            }

            int queuedCount;
            lock (_queueLock)
            {
                queuedCount = _queuedPlayers.Count;
            }

            log.Info($"[PREDATOR] Performing full reset - {bountySnapshot.Count} active hunters, {queuedCount} queued players");

            lock (_queueLock)
            {
                foreach (var active in bountySnapshot)
                {
                    if (IsPlayerValid(active.Predator) && !_queuedPlayers.Contains(active.Predator))
                    {
                        _queuedPlayers.Add(active.Predator);
                    }
                    else if (!IsPlayerValid(active.Predator))
                    {
                        log.Info($"[PREDATOR] Not re-queueing invalid player {active.Predator?.Name ?? "Unknown"} during reset");
                    }
                }

                CleanupQueuedPlayers();
            }

            lock (_bountyLock)
            {
                _bounties.Clear();
            }

            // Reset stealth bounties
            List<PredatorBounty> stealthBountySnapshot;
            lock (_bountyLock)
            {
                stealthBountySnapshot = new List<PredatorBounty>(_stealthBounties);
            }

            int stealthQueuedCount;
            lock (_queueLock)
            {
                stealthQueuedCount = _stealthQueuedPlayers.Count;
            }

            log.Info($"[PREDATOR:STEALTH] Performing full reset - {stealthBountySnapshot.Count} active stealth hunters, {stealthQueuedCount} queued players");

            lock (_queueLock)
            {
                foreach (var active in stealthBountySnapshot)
                {
                    if (IsPlayerValid(active.Predator) && !_stealthQueuedPlayers.Contains(active.Predator))
                    {
                        _stealthQueuedPlayers.Add(active.Predator);
                    }
                    else if (!IsPlayerValid(active.Predator))
                    {
                        log.Info($"[PREDATOR:STEALTH] Not re-queueing invalid stealth player {active.Predator?.Name ?? "Unknown"} during reset");
                    }
                }

                CleanupStealthQueuedPlayers();
            }

            lock (_bountyLock)
            {
                _stealthBounties.Clear();
            }

            // Rebuild both systems
            FillWaitingPlayers();
            MatchPlayers();
            MatchStealthPlayers();

            log.Info($"[PREDATOR] Reset completed");
        }

        public static void FillWaitingPlayers()
        {
            // Process normal queue
            List<GamePlayer> queueSnapshot;

            lock (_queueLock)
            {
                if (_queuedPlayers.Count > 0)
                {
                    CleanupQueuedPlayers();

                    if (_queuedPlayers.Count > 0)
                    {
                        queueSnapshot = new List<GamePlayer>(_queuedPlayers);
                        _queuedPlayers.Clear();

                        foreach (var queuedPlayer in queueSnapshot)
                        {
                            if (IsPlayerValid(queuedPlayer) && GetBountyForPredator(queuedPlayer) == null)
                            {
                                var newBounty = new PredatorBounty(queuedPlayer, null);

                                // Check if player is out of bounds - if so, start them paused
                                bool isOutOfBounds = IsPlayerOutOfBounds(queuedPlayer);
                                if (isOutOfBounds)
                                {
                                    newBounty.IsPaused = true;
                                    newBounty.PauseStartTime = GameLoop.GameLoopTime;
                                    newBounty.LastPauseNotificationTime = GameLoop.GameLoopTime;

                                    queuedPlayer.Out.SendMessage(
                                        $"You have joined the hunt, but you are outside the hunting grounds. Enter {GetValidZoneNamesForRealm(queuedPlayer.Realm)} to begin.",
                                        eChatType.CT_Important,
                                        eChatLoc.CL_SystemWindow);

                                    log.Info($"[PREDATOR] {queuedPlayer.Name} ({queuedPlayer.Realm}) activated but paused (out of bounds)");
                                }
                                else
                                {
                                    log.Info($"[PREDATOR] Moved {queuedPlayer.Name} ({queuedPlayer.Realm}) from queue to active hunt");
                                }

                                lock (_bountyLock)
                                {
                                    _bounties.Add(newBounty);
                                }
                            }
                            else if (!IsPlayerValid(queuedPlayer))
                            {
                                log.Info($"[PREDATOR] Skipping invalid queued player {queuedPlayer?.Name ?? "Unknown"}");
                            }
                        }
                    }
                }

                // Process stealth queue
                if (_stealthQueuedPlayers.Count > 0)
                {
                    CleanupStealthQueuedPlayers();

                    if (_stealthQueuedPlayers.Count > 0)
                    {
                        var stealthQueueSnapshot = new List<GamePlayer>(_stealthQueuedPlayers);
                        _stealthQueuedPlayers.Clear();

                        foreach (var stealthPlayer in stealthQueueSnapshot)
                        {
                            if (IsPlayerValid(stealthPlayer) && GetStealthBountyForPredator(stealthPlayer) == null)
                            {
                                var newStealthBounty = new PredatorBounty(stealthPlayer, null);

                                // Check if player is out of bounds - if so, start them paused
                                bool isOutOfBounds = IsPlayerOutOfBounds(stealthPlayer);
                                if (isOutOfBounds)
                                {
                                    newStealthBounty.IsPaused = true;
                                    newStealthBounty.PauseStartTime = GameLoop.GameLoopTime;
                                    newStealthBounty.LastPauseNotificationTime = GameLoop.GameLoopTime;

                                    stealthPlayer.Out.SendMessage(
                                        $"You have joined the hunt, but you are outside the hunting grounds. Enter {GetValidZoneNamesForRealm(stealthPlayer.Realm)} to begin.",
                                        eChatType.CT_Important,
                                        eChatLoc.CL_SystemWindow);

                                    log.Info($"[PREDATOR:STEALTH] {stealthPlayer.Name} ({stealthPlayer.CharacterClass.Name}) activated but paused (out of bounds)");
                                }
                                else
                                {
                                    log.Info($"[PREDATOR:STEALTH] Moved {stealthPlayer.Name} ({stealthPlayer.CharacterClass.Name}) from stealth queue to active stealth hunt");
                                }

                                lock (_bountyLock)
                                {
                                    _stealthBounties.Add(newStealthBounty);
                                }
                            }
                            else if (!IsPlayerValid(stealthPlayer))
                            {
                                log.Info($"[PREDATOR:STEALTH] Skipping invalid queued stealth player {stealthPlayer?.Name ?? "Unknown"}");
                            }
                        }
                    }
                }
            }
        }

        public static void MatchPlayers()
        {
            List<PredatorBounty> bountySnapshot;
            lock (_bountyLock)
            {
                bountySnapshot = new List<PredatorBounty>(_bounties);
            }

            var unassignedPredators = bountySnapshot
                .Where(b => IsPlayerValid(b.Predator) && b.Prey == null && !b.IsPaused)
                .GroupBy(b => b.Predator.Realm)
                .ToDictionary(g => g.Key, g => g.ToList());

            var totalUnassigned = unassignedPredators.Values.SelectMany(list => list).Count();
            var totalActive = bountySnapshot.Count(b => IsPlayerValid(b.Predator) && !b.IsPaused);

            if (totalUnassigned == 0)
            {
                // No unassigned hunters need prey
                log.Debug($"[PREDATOR] MatchPlayers: No unassigned hunters ({totalActive} total active)");
                return;
            }

            log.Info($"[PREDATOR] MatchPlayers: {totalUnassigned} unassigned hunters out of {totalActive} total active");

            if (unassignedPredators.Count < 2)
            {
                // Need at least 2 realms to create cross-realm matches
                // Try to assign from all active predators instead
                log.Info($"[PREDATOR] Only {unassignedPredators.Count} realm(s) have unassigned hunters, using fallback assignment");
                AssignPreyFromAllActivePredators(unassignedPredators);
                return;
            }

            // Create assignments for unassigned hunters only
            log.Info($"[PREDATOR] Creating cross-realm assignments for {unassignedPredators.Count} realms");
            CreateOptimalCrossRealmChains(unassignedPredators);
        }

        /// <summary>
        /// Match stealth hunters with stealth prey. Stealth classes only hunt other stealth classes.
        /// Uses the same matching logic as MatchPlayers but operates on the stealth bounty collection.
        /// </summary>
        public static void MatchStealthPlayers()
        {
            List<PredatorBounty> stealthBountySnapshot;
            lock (_bountyLock)
            {
                stealthBountySnapshot = new List<PredatorBounty>(_stealthBounties);
            }

            var unassignedStealthPredators = stealthBountySnapshot
                .Where(b => IsPlayerValid(b.Predator) && b.Prey == null && !b.IsPaused)
                .GroupBy(b => b.Predator.Realm)
                .ToDictionary(g => g.Key, g => g.ToList());

            var totalUnassigned = unassignedStealthPredators.Values.SelectMany(list => list).Count();
            var totalActive = stealthBountySnapshot.Count(b => IsPlayerValid(b.Predator) && !b.IsPaused);

            if (totalUnassigned == 0)
            {
                // No unassigned stealth hunters need prey
                log.Debug($"[PREDATOR:STEALTH] MatchStealthPlayers: No unassigned stealth hunters ({totalActive} total active)");
                return;
            }

            log.Info($"[PREDATOR:STEALTH] MatchStealthPlayers: {totalUnassigned} unassigned stealth hunters out of {totalActive} total active");

            if (unassignedStealthPredators.Count < 2)
            {
                // Need at least 2 realms to create cross-realm matches
                // Try to assign from all active stealth predators instead
                log.Info($"[PREDATOR:STEALTH] Only {unassignedStealthPredators.Count} realm(s) have unassigned stealth hunters, using fallback assignment");
                AssignStealthPreyFromAllActivePredators(unassignedStealthPredators);
                return;
            }

            // Create assignments for unassigned stealth hunters only
            log.Info($"[PREDATOR:STEALTH] Creating cross-realm assignments for {unassignedStealthPredators.Count} realms");
            CreateOptimalStealthCrossRealmChains(unassignedStealthPredators);
        }

        private static void CreateOptimalCrossRealmChains(Dictionary<eRealm, List<PredatorBounty>> predatorsByRealm, bool fullReset = false)
        {
            var realms = predatorsByRealm.Keys.ToList();

            if (fullReset)
            {
                // Clear existing prey assignments to rebuild optimal chains
                foreach (var bounty in _bounties)
                {
                    bounty.Prey = null;
                }
            }

            // Assign prey for each realm from the other two realms randomly
            foreach (var currentRealm in realms)
            {
                var hunters = predatorsByRealm[currentRealm];

                if (!hunters.Any())
                    continue;

                var availablePrey = GetExpandedPreyPool(hunters[0].Predator);

                if (!availablePrey.Any())
                    continue;

                // Randomize both hunters and available prey
                hunters = hunters.OrderBy(_ => Guid.NewGuid()).ToList();
                availablePrey = availablePrey.OrderBy(_ => Guid.NewGuid()).ToList();

                // Assign prey to hunters from this realm
                for (int i = 0; i < hunters.Count; i++)
                {
                    var hunter = hunters[i];
                    if(hunter.Prey != null)
                        continue; // Skip if already assigned prey

                    // Try to find a suitable prey using weighted random selection
                    var assignedPrey = SelectOptimalPreyRandomly(hunter, availablePrey);

                    if (assignedPrey != null)
                    {
                        bool isMutualHunt = WouldCreateMutualHunt(hunter.Predator, assignedPrey);
                        bool allowMutualHunt = availablePrey.Count == 1;

                        if (!isMutualHunt || allowMutualHunt)
                        {
                            hunter.AssignPrey(assignedPrey);

                            if (isMutualHunt && allowMutualHunt)
                                log.Info($"[PREDATOR] Allowing mutual hunt {hunter.Predator.Name} <-> {assignedPrey.Name} (only available pair)");

                            hunter.Predator.Out.SendMessage(
                                GetAssignmentMessage(hunter.Predator.Realm, hunter.Prey.Name, hunter.Prey.CurrentZone.Description),
                                eChatType.CT_ScreenCenterSmaller_And_CT_System,
                                eChatLoc.CL_SystemWindow);
                        }
                    }
                }
            }
        }

        private static void CreateOptimalStealthCrossRealmChains(Dictionary<eRealm, List<PredatorBounty>> predatorsByRealm, bool fullReset = false)
        {
            var realms = predatorsByRealm.Keys.ToList();

            if (fullReset)
            {
                // Clear existing prey assignments to rebuild optimal chains
                foreach (var bounty in _stealthBounties)
                {
                    bounty.Prey = null;
                }
            }

            // Assign prey for each realm from the other two realms randomly
            foreach (var currentRealm in realms)
            {
                var hunters = predatorsByRealm[currentRealm];

                if (!hunters.Any())
                    continue;

                var availablePrey = GetExpandedStealthPreyPool(hunters[0].Predator);

                if (!availablePrey.Any())
                    continue;

                // Randomize both hunters and available prey
                hunters = hunters.OrderBy(_ => Guid.NewGuid()).ToList();
                availablePrey = availablePrey.OrderBy(_ => Guid.NewGuid()).ToList();

                // Assign prey to hunters from this realm
                for (int i = 0; i < hunters.Count; i++)
                {
                    var hunter = hunters[i];
                    if(hunter.Prey != null)
                        continue; // Skip if already assigned prey

                    // Try to find a suitable prey using weighted random selection
                    var assignedPrey = SelectOptimalPreyRandomly(hunter, availablePrey);

                    if (assignedPrey != null)
                    {
                        bool isMutualHunt = WouldCreateMutualHunt(hunter.Predator, assignedPrey);
                        bool allowMutualHunt = availablePrey.Count == 1;

                        if (!isMutualHunt || allowMutualHunt)
                        {
                            hunter.AssignPrey(assignedPrey);

                            if (isMutualHunt && allowMutualHunt)
                                log.Info($"[PREDATOR:STEALTH] Allowing mutual hunt {hunter.Predator.Name} <-> {assignedPrey.Name} (only available pair)");

                            hunter.Predator.Out.SendMessage(
                                GetAssignmentMessage(hunter.Predator.Realm, hunter.Prey.Name, hunter.Prey.CurrentZone.Description),
                                eChatType.CT_ScreenCenterSmaller_And_CT_System,
                                eChatLoc.CL_SystemWindow);
                        }
                    }
                }
            }

            // Second pass: assign remaining hunters using fallback logic
            var unassignedHunters = _bounties.Where(b => b.Prey == null).ToList();
            foreach (var hunter in unassignedHunters)
            {
                var fallbackPrey = FindBestPreyMatchFallback(hunter);
                if (fallbackPrey != null)
                {
                    hunter.AssignPrey(fallbackPrey);
                    hunter.Predator.Out.SendMessage(
                        GetAssignmentMessage(hunter.Predator.Realm, hunter.Prey.Name, hunter.Prey.CurrentZone.Description),
                        eChatType.CT_ScreenCenterSmaller_And_CT_System,
                        eChatLoc.CL_SystemWindow);
                }
            }
        }

        private static GamePlayer SelectOptimalPreyRandomly(PredatorBounty hunter, List<GamePlayer> availablePrey)
        {
            if (!availablePrey.Any())
                return null;

            // Score all potential prey and create weighted selection
            var scoredPrey = availablePrey.Select(prey => new
                {
                    Player = prey,
                    Score = CalculateBalancedPreyScore(hunter.Predator, prey)
                })
                .Where(x => x.Score > -999) // Filter out invalid players
                .ToList();

            if (!scoredPrey.Any())
                return null;

            // Normalize scores to positive values for weighted selection
            double minScore = scoredPrey.Min(x => x.Score);
            var normalizedPrey = scoredPrey.Select(x => new
            {
                x.Player,
                Weight = Math.Max(1, x.Score - minScore + 100) // Ensure positive weights
            }).ToList();

            // Weighted random selection - higher scores have better chance
            double totalWeight = normalizedPrey.Sum(x => x.Weight);
            double randomValue = Util.RandomDouble() * totalWeight;

            double currentWeight = 0;
            foreach (var prey in normalizedPrey)
            {
                currentWeight += prey.Weight;
                if (randomValue <= currentWeight)
                {
                    return prey.Player;
                }
            }

            // Fallback to first valid prey if weighted selection fails
            return normalizedPrey.First().Player;
        }

        private static void AssignPreyFromAllActivePredators(Dictionary<eRealm, List<PredatorBounty>> unassignedPredatorsByRealm)
        {
            var allUnassignedHunters = unassignedPredatorsByRealm.Values
                .SelectMany(list => list)
                .ToList();

            foreach (var hunter in allUnassignedHunters)
            {
                var availablePrey = GetExpandedPreyPool(hunter.Predator)
                    .Where(p => IsPlayerValid(p))
                    .ToList();

                if (!availablePrey.Any())
                    continue;

                var bestPrey = SelectOptimalPreyRandomly(hunter, availablePrey);
                if (bestPrey != null)
                {
                    bool isMutualHunt = WouldCreateMutualHunt(hunter.Predator, bestPrey);
                    bool allowMutualHunt = availablePrey.Count == 1;

                    if (!isMutualHunt || allowMutualHunt)
                    {
                        hunter.AssignPrey(bestPrey);

                        if (isMutualHunt && allowMutualHunt)
                            log.Info($"[PREDATOR] Allowing mutual hunt (fallback) {hunter.Predator.Name} <-> {bestPrey.Name} (only available pair)");

                        hunter.Predator.Out.SendMessage(
                            GetAssignmentMessage(hunter.Predator.Realm, hunter.Prey.Name, hunter.Prey.CurrentZone.Description),
                            eChatType.CT_ScreenCenterSmaller_And_CT_System,
                            eChatLoc.CL_SystemWindow);

                        log.Info($"[PREDATOR] Single-realm assigned {hunter.Prey.Name} as prey for {hunter.Predator.Name}");
                    }
                }
            }
        }

        private static void AssignStealthPreyFromAllActivePredators(Dictionary<eRealm, List<PredatorBounty>> unassignedPredatorsByRealm)
        {
            var allUnassignedHunters = unassignedPredatorsByRealm.Values
                .SelectMany(list => list)
                .ToList();

            foreach (var hunter in allUnassignedHunters)
            {
                var availablePrey = GetExpandedStealthPreyPool(hunter.Predator)
                    .Where(p => IsPlayerValid(p))
                    .ToList();

                if (!availablePrey.Any())
                    continue;

                var bestPrey = SelectOptimalPreyRandomly(hunter, availablePrey);
                if (bestPrey != null)
                {
                    bool isMutualHunt = WouldCreateMutualHunt(hunter.Predator, bestPrey);
                    bool allowMutualHunt = availablePrey.Count == 1;

                    if (!isMutualHunt || allowMutualHunt)
                    {
                        hunter.AssignPrey(bestPrey);

                        if (isMutualHunt && allowMutualHunt)
                            log.Info($"[PREDATOR:STEALTH] Allowing mutual hunt (fallback) {hunter.Predator.Name} <-> {bestPrey.Name} (only available pair)");

                        hunter.Predator.Out.SendMessage(
                            GetAssignmentMessage(hunter.Predator.Realm, hunter.Prey.Name, hunter.Prey.CurrentZone.Description),
                            eChatType.CT_ScreenCenterSmaller_And_CT_System,
                            eChatLoc.CL_SystemWindow);

                        log.Info($"[PREDATOR:STEALTH] Single-realm assigned {hunter.Prey.Name} as stealth prey for {hunter.Predator.Name}");
                    }
                }
            }
        }

        private static bool WouldCreateMutualHunt(GamePlayer hunter, GamePlayer potentialPrey)
        {
            // Check if the potential prey is already hunting the hunter
            return IsHunting(potentialPrey, hunter);
        }

        private static GamePlayer FindBestPreyMatchFallback(PredatorBounty bounty)
        {
            var availablePlayers = GetExpandedPreyPool(bounty.Predator)
                .Where(p => p != bounty.Predator)
                .Where(p => IsPlayerValid(p))
                .ToList();

            if (!availablePlayers.Any())
                return null;

            var scoredPrey = availablePlayers.Select(player => new
            {
                Player = player,
                Score = CalculateBalancedPreyScore(bounty.Predator, player)
            }).ToList();

            return scoredPrey.OrderByDescending(x => x.Score).First().Player;
        }

        private static GamePlayer FindBestStealthPreyMatchFallback(PredatorBounty bounty)
        {
            var availablePlayers = GetExpandedStealthPreyPool(bounty.Predator)
                .Where(p => p != bounty.Predator)
                .Where(p => IsPlayerValid(p))
                .ToList();

            if (!availablePlayers.Any())
                return null;

            var scoredPrey = availablePlayers.Select(player => new
            {
                Player = player,
                Score = CalculateBalancedPreyScore(bounty.Predator, player)
            }).ToList();

            return scoredPrey.OrderByDescending(x => x.Score).First().Player;
        }

        private static double CalculateBalancedPreyScore(GamePlayer hunter, GamePlayer potentialPrey)
        {
            // Check if either player is offline or invalid
            if (!IsPlayerValid(hunter))
            {
                RemovePlayer(hunter);
                return -9999;
            }

            if (!IsValidPrey(potentialPrey))
            {
                RemovePlayer(potentialPrey);
                return -9999;
            }

            double score = 100; // Base score

            // LOCALITY BONUSES - Prioritize same zone/region matches heavily
            bool sameZone = hunter.CurrentZone?.ID == potentialPrey.CurrentZone?.ID;
            bool sameRegion = hunter.CurrentRegionID == potentialPrey.CurrentRegionID;

            if (sameZone)
                score += 1000; // Same zone = MASSIVE bonus (prioritize local fights)
            else if (sameRegion)
                score += 500; // Same region but different zone = Large bonus
            else
                score -= 200; // Cross-region = Penalty (only use as last resort)

            // Heavily penalize if the prey is already hunting the hunter (mutual hunt)
            if (IsHunting(potentialPrey, hunter))
                score -= 1000;

            // Light penalty if the prey is already being hunted (we want balanced distribution)
            if (IsBeingHunted(potentialPrey))
                score -= 100; // Reduced from 500 to allow better distribution

            // Bonus if the prey isn't hunting anyone yet
            if (!HasActivePrey(potentialPrey))
                score += 150;

            // Bigger bonus if the prey isn't being hunted yet
            if (!IsBeingHunted(potentialPrey))
                score += 200;

            // Penalty based on how many hunters this prey already has
            int hunterCount = GetHuntersFor(potentialPrey).Count;
            score -= hunterCount * 50;

            // Add randomness to prevent static patterns (smaller range to preserve locality priority)
            score += Util.RandomDouble() * 25;

            return score;
        }

        public static void AddPlayer(GamePlayer player)
        {
            // Check if player is banned from predator system
            if (IsPlayerBannedFromPredator(player, out string banReason))
            {
                player.Out.SendMessage(banReason, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Info($"[PREDATOR] Banned player {player.Name} ({player.Realm}) tried to join predator system");
                return;
            }

            // Block Minstrels from participating entirely
            if (player.CharacterClass?.ID == (int)eCharacterClass.Minstrel)
            {
                player.Out.SendMessage("Minstrels are not permitted to participate in the hunt.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Info($"[PREDATOR] Minstrel {player.Name} ({player.Realm}) attempted to join - blocked");
                return;
            }

            // Check if Taskmaster is active - can join queue anytime, but won't be active until Taskmaster arrives
            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt == null)
            {
                player.Out.SendMessage("The Taskmaster is not yet in the field. You have joined the queue and will be activated when they establish operations.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) joined queue while Taskmaster inactive");
            }

            // Check if player is in a group - the hunt is solo only
            if (player.Group != null)
            {
                player.Out.SendMessage("The hunt is a solitary pursuit. You must leave your group to participate.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) tried to join but is in a group");
                return;
            }

            if (PlayersOnCooldown.ContainsKey(player.InternalID))
            {
                if (PlayersOnCooldown[player.InternalID] + Properties.PREDATOR_DISQUALIFICATION_COOLDOWN * 60000 >=
                    GameLoop.GameLoopTime)
                {
                    long timeLeft = Math.Abs(Properties.PREDATOR_DISQUALIFICATION_COOLDOWN * 60000 + PlayersOnCooldown[player.InternalID] -
                                             GameLoop.GameLoopTime);
                    player.Out.SendMessage("You recently abandoned the hunt. " +
                                           "Your body needs " + TimeSpan.FromMilliseconds(timeLeft).Minutes + "m "
                                           + TimeSpan.FromMilliseconds(timeLeft).Seconds + "s" +
                                           " to recover before you may rejoin.", eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                    log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) tried to join but is on cooldown for {TimeSpan.FromMilliseconds(timeLeft).Minutes}m {TimeSpan.FromMilliseconds(timeLeft).Seconds}s");
                    return;
                }

                PlayersOnCooldown.Remove(player.InternalID);
                log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) cooldown expired, allowing rejoin");
            }

            bool isActive = PlayerIsActive(player);
            bool isStealthClass = IsStealthClass(player);

            lock (_queueLock)
            {
                // Route stealth classes to stealth queue, others to normal queue
                if (isStealthClass)
                {
                    if (!_stealthQueuedPlayers.Contains(player) && !isActive)
                    {
                        _stealthQueuedPlayers.Add(player);
                        player.Out.SendMessage(GetJoinMessage(player.Realm), eChatType.CT_ScreenCenterSmaller_And_CT_System,
                            eChatLoc.CL_SystemWindow);

                        log.Info($"[PREDATOR:STEALTH] Player {player.Name} ({player.CharacterClass.Name}) joined the stealth hunt queue from {player.CurrentZone?.Description ?? "Unknown Zone"}");
                    }
                    else if (isActive)
                    {
                        log.Info($"[PREDATOR:STEALTH] Player {player.Name} ({player.Realm}) tried to join but is already active");
                    }
                    else if (_stealthQueuedPlayers.Contains(player))
                    {
                        log.Info($"[PREDATOR:STEALTH] Player {player.Name} ({player.Realm}) tried to join but is already queued");
                    }
                }
                else
                {
                    if (!_queuedPlayers.Contains(player) && !isActive)
                    {
                        _queuedPlayers.Add(player);
                        player.Out.SendMessage(GetJoinMessage(player.Realm), eChatType.CT_ScreenCenterSmaller_And_CT_System,
                            eChatLoc.CL_SystemWindow);

                        log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) joined the hunt queue from {player.CurrentZone?.Description ?? "Unknown Zone"}");
                    }
                    else if (isActive)
                    {
                        log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) tried to join but is already active");
                    }
                    else if (_queuedPlayers.Contains(player))
                    {
                        log.Info($"[PREDATOR] Player {player.Name} ({player.Realm}) tried to join but is already queued");
                    }
                }
            }
        }

        /// <summary>
        /// Removes an active hunter from the predator system via voluntary abandonment.
        /// Removes them as a hunter AND clears them as prey from any active hunts.
        /// Does NOT remove from secondary queue - they can still become prey later.
        /// Only works if player is an active hunter - ignores command if they're not hunting.
        /// </summary>
        public static void RemovePlayerAsPredatorOnly(GamePlayer player)
        {
            if (player == null) return;

            bool wasQueued;
            bool wasStealthQueued;
            lock (_queueLock)
            {
                wasQueued = _queuedPlayers.Remove(player);
                wasStealthQueued = _stealthQueuedPlayers.Remove(player);
                // Note: Do not remove from _secondaryQueuedPlayers - they can still be prey later
            }

            PredatorBounty predatorBounty;
            PredatorBounty stealthPredatorBounty;
            List<PredatorBounty> preyBounties;
            List<PredatorBounty> stealthPreyBounties;

            lock (_bountyLock)
            {
                // Check if they're an active hunter
                predatorBounty = _bounties.FirstOrDefault(b => b.Predator == player);
                stealthPredatorBounty = _stealthBounties.FirstOrDefault(b => b.Predator == player);

                // If not an active hunter (and not queued), ignore the abandon command
                if (predatorBounty == null && stealthPredatorBounty == null && !wasQueued && !wasStealthQueued)
                {
                    log.Debug($"[PREDATOR] Ignoring abandon from {player.Name} - not an active hunter");
                    return;
                }

                // Remove as hunter
                if (predatorBounty != null)
                {
                    _bounties.Remove(predatorBounty);
                }

                if (stealthPredatorBounty != null)
                {
                    _stealthBounties.Remove(stealthPredatorBounty);
                }

                // Clear as prey from any active hunts
                preyBounties = _bounties.Where(b => b.Prey == player).ToList();
                stealthPreyBounties = _stealthBounties.Where(b => b.Prey == player).ToList();
            }

            // Clear prey assignments and notify hunters
            foreach (var bounty in preyBounties)
            {
                bounty.Prey = null;
                log.Info($"[PREDATOR] Cleared {player.Name} as prey for {bounty.Predator.Name} due to abandonment");

                bounty.Predator.Out.SendMessage(
                    $"Your prey {player.Name} has abandoned the hunt. A new target will be assigned soon.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            foreach (var stealthBounty in stealthPreyBounties)
            {
                stealthBounty.Prey = null;
                log.Info($"[PREDATOR:STEALTH] Cleared {player.Name} as stealth prey for {stealthBounty.Predator.Name} due to abandonment");

                stealthBounty.Predator.Out.SendMessage(
                    $"Your prey {player.Name} has abandoned the hunt. A new target will be assigned soon.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            if (predatorBounty != null)
                log.Info($"[PREDATOR] Removed {player.Name} ({player.Realm}) as active hunter via abandonment");

            if (stealthPredatorBounty != null)
                log.Info($"[PREDATOR:STEALTH] Removed {player.Name} ({player.Realm}) as active stealth hunter via abandonment");

            HunterMessagingCooldowns.Remove(player);
            OutOfBoundsTracking.Remove(player);

            if (wasQueued || wasStealthQueued || predatorBounty != null || stealthPredatorBounty != null)
            {
                string systemType = wasStealthQueued || stealthPredatorBounty != null ? "STEALTH" : "";
                log.Info($"[PREDATOR{(string.IsNullOrEmpty(systemType) ? "" : ":" + systemType)}] {player.Name} ({player.Realm}) abandoned the hunt - cleared as hunter and prey");
            }
        }

        public static void RemovePlayer(GamePlayer player)
        {
            if (player == null) return;

            bool wasQueued;
            bool wasStealthQueued;
            bool wasInSecondaryQueue;
            lock (_queueLock)
            {
                wasQueued = _queuedPlayers.Remove(player);
                wasStealthQueued = _stealthQueuedPlayers.Remove(player);
                //wasInSecondaryQueue = _secondaryQueuedPlayers.Remove(player);
            }

            bool wasActive = false;
            PredatorBounty predatorBounty;
            PredatorBounty stealthPredatorBounty;
            List<PredatorBounty> preyBounties;
            List<PredatorBounty> stealthPreyBounties;

            lock (_bountyLock)
            {
                // Check normal bounties
                predatorBounty = _bounties.FirstOrDefault(b => b.Predator == player);
                if (predatorBounty != null)
                {
                    _bounties.Remove(predatorBounty);
                    wasActive = true;
                }

                preyBounties = _bounties.Where(b => b.Prey == player).ToList();

                // Check stealth bounties
                stealthPredatorBounty = _stealthBounties.FirstOrDefault(b => b.Predator == player);
                if (stealthPredatorBounty != null)
                {
                    _stealthBounties.Remove(stealthPredatorBounty);
                    wasActive = true;
                }

                stealthPreyBounties = _stealthBounties.Where(b => b.Prey == player).ToList();
            }

            if (predatorBounty != null)
                log.Info($"[PREDATOR] Removed {player.Name} ({player.Realm}) as active predator");

            if (stealthPredatorBounty != null)
                log.Info($"[PREDATOR:STEALTH] Removed {player.Name} ({player.Realm}) as active stealth predator");

            // Reassign normal prey bounties
            foreach (var bounty in preyBounties)
            {
                bounty.Prey = null;
                wasActive = true;
                log.Info($"[PREDATOR] Removed {player.Name} ({player.Realm}) as prey for {bounty.Predator.Name}");

                var bestPrey = FindBestPreyMatchFallback(bounty);
                if (bestPrey != null)
                {
                    bounty.AssignPrey(bestPrey);
                    bounty.Predator.Out.SendMessage($"Your prey had fled the frontiers. Your sights turn instead to {bestPrey.Name} in {bestPrey.CurrentZone.Description}.", eChatType.CT_ScreenCenterSmaller_And_CT_System,
                        eChatLoc.CL_SystemWindow);
                    log.Info($"[PREDATOR] Reassigned {bounty.Predator.Name}'s target to {bestPrey.Name}");
                }
                else
                {
                    log.Info($"[PREDATOR] Could not find replacement prey for {bounty.Predator.Name}");
                }
            }

            // Reassign stealth prey bounties
            foreach (var stealthBounty in stealthPreyBounties)
            {
                stealthBounty.Prey = null;
                wasActive = true;
                log.Info($"[PREDATOR:STEALTH] Removed {player.Name} ({player.Realm}) as stealth prey for {stealthBounty.Predator.Name}");

                var bestStealthPrey = FindBestStealthPreyMatchFallback(stealthBounty);
                if (bestStealthPrey != null)
                {
                    stealthBounty.AssignPrey(bestStealthPrey);
                    stealthBounty.Predator.Out.SendMessage($"Your prey had fled the frontiers. Your sights turn instead to {bestStealthPrey.Name} in {bestStealthPrey.CurrentZone.Description}.", eChatType.CT_ScreenCenterSmaller_And_CT_System,
                        eChatLoc.CL_SystemWindow);
                    log.Info($"[PREDATOR:STEALTH] Reassigned {stealthBounty.Predator.Name}'s target to {bestStealthPrey.Name}");
                }
                else
                {
                    log.Info($"[PREDATOR:STEALTH] Could not find replacement stealth prey for {stealthBounty.Predator.Name}");
                }
            }

            HunterMessagingCooldowns.Remove(player);
            OutOfBoundsTracking.Remove(player);
            OutOfBoundsMessagingCooldowns.Remove(player);

            if (wasQueued || wasStealthQueued || wasActive)
            {
                string systemType = wasStealthQueued || stealthPredatorBounty != null ? ":STEALTH" : "";
                log.Info($"[PREDATOR{systemType}] Player {player.Name} ({player.Realm}) completely removed from predator system");
            }
            // else if (wasInSecondaryQueue)
            // {
            //     log.Debug($"[PREDATOR] Player {player.Name} ({player.Realm}) removed from secondary queue");
            // }
        }

        private static void CleanupAndDisqualifyPlayer(GamePlayer player, string customMessage)
        {
            // Add to cooldown to prevent immediate rejoin (using InternalID so it persists across logout/login)
            PlayersOnCooldown[player.InternalID] = GameLoop.GameLoopTime;

            // Clean up tracking dictionaries
            OutOfBoundsTracking.Remove(player);
            OutOfBoundsMessagingCooldowns.Remove(player);
            HunterMessagingCooldowns.Remove(player);
            
            // Send custom message if provided
            if (!string.IsNullOrEmpty(customMessage) && player.Client != null && player.Client.IsPlaying)
            {
                try
                {
                    player.Out.SendMessage(customMessage, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                catch (Exception ex)
                {
                    log.Warn($"[PREDATOR] Failed to send message to disqualified player {player.Name}: {ex.Message}");
                }
            }
        }

        private static void CleanupQueuedPlayers()
        {
            var invalidPlayers = _queuedPlayers.Where(p => !IsPlayerValid(p)).ToList();
            foreach (var invalidPlayer in invalidPlayers)
            {
                _queuedPlayers.Remove(invalidPlayer);
                log.Info($"[PREDATOR] Removed invalid player {invalidPlayer?.Name ?? "Unknown"} from queue");
            }
        }

        private static void CleanupStealthQueuedPlayers()
        {
            var invalidPlayers = _stealthQueuedPlayers.Where(p => !IsPlayerValid(p)).ToList();
            foreach (var invalidPlayer in invalidPlayers)
            {
                _stealthQueuedPlayers.Remove(invalidPlayer);
                log.Info($"[PREDATOR:STEALTH] Removed invalid player {invalidPlayer?.Name ?? "Unknown"} from stealth queue");
            }
        }

        // private static void CleanupSecondaryQueuedPlayers()
        // {
        //     var invalidPlayers = _secondaryQueuedPlayers.Where(p => !IsPlayerValid(p)).ToList();
        //     foreach (var invalidPlayer in invalidPlayers)
        //     {
        //         _secondaryQueuedPlayers.Remove(invalidPlayer);
        //         log.Debug($"[PREDATOR] Removed invalid player {invalidPlayer?.Name ?? "Unknown"} from secondary queue");
        //     }
        // }

        // private static void CleanupSecondaryQueue()
        // {
        //     if (_secondaryQueuedPlayers.Count == 0)
        //         return;
        //
        //     var playersToRemove = new List<GamePlayer>();
        //
        //     foreach (var player in _secondaryQueuedPlayers)
        //     {
        //         if (!IsPlayerValid(player))
        //         {
        //             playersToRemove.Add(player);
        //             log.Debug($"[PREDATOR] Removing invalid player {player?.Name ?? "Unknown"} from secondary queue");
        //             continue;
        //         }
        //
        //         if (player.CurrentZone.ID == 249)
        //         {
        //             playersToRemove.Add(player);
        //             log.Debug($"[PREDATOR] Removing {player.Name} from secondary queue (Darkness Falls)");
        //             continue;
        //         }
        //
        //         if (player.Group != null)
        //         {
        //             playersToRemove.Add(player);
        //             log.Debug($"[PREDATOR] Removing {player.Name} from secondary queue (grouped)");
        //             continue;
        //         }
        //
        //         if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt == null)
        //         {
        //             playersToRemove.Add(player);
        //             log.Debug($"[PREDATOR] Removing {player.Name} from secondary queue (Taskmaster inactive)");
        //             continue;
        //         }
        //
        //         if (!IsPlayerInValidZone(player))
        //         {
        //             playersToRemove.Add(player);
        //             log.Debug($"[PREDATOR] Removing {player.Name} from secondary queue (outside valid zones)");
        //             continue;
        //         }
        //
        //         foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID))
        //         {
        //             if (player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 3000)
        //             {
        //                 playersToRemove.Add(player);
        //                 log.Debug($"[PREDATOR] Removing {player.Name} from secondary queue (near keep)");
        //                 break;
        //             }
        //         }
        //
        //         // Check if player is near a friendly guard
        //         if (!playersToRemove.Contains(player))
        //         {
        //             var nearbyGuards = player.GetNPCsInRadius(1000)
        //                 .OfType<GameGuard>()
        //                 .Where(guard => guard.Realm == player.Realm)
        //                 .ToList();
        //
        //             if (nearbyGuards.Any())
        //             {
        //                 playersToRemove.Add(player);
        //                 log.Debug($"[PREDATOR] Removing {player.Name} from secondary queue (near friendly guard)");
        //             }
        //         }
        //     }
        //
        //     foreach (var player in playersToRemove)
        //     {
        //         _secondaryQueuedPlayers.Remove(player);
        //     }
        // }

        // public static void AddPlayerToSecondaryQueue(GamePlayer player)
        // {
        //     if (player == null || !IsPlayerValid(player))
        //         return;
        //
        //     // Stealth classes are completely exempt from secondary queue
        //     // They can only enter the predator system by actively joining via /predator join
        //     if (IsStealthClass(player))
        //     {
        //         log.Debug($"[PREDATOR] Stealth class {player.Name} ({player.CharacterClass.Name}) exempt from secondary queue");
        //         return;
        //     }
        //
        //     // Block Minstrels entirely from secondary queue
        //     if (player.CharacterClass?.ID == (int)eCharacterClass.Minstrel)
        //     {
        //         log.Debug($"[PREDATOR] Minstrel {player.Name} blocked from secondary queue");
        //         return;
        //     }
        //
        //     if (_secondaryQueuedPlayers.Contains(player) || _queuedPlayers.Contains(player) || PlayerIsActive(player))
        //         return;
        //
        //     _secondaryQueuedPlayers.Add(player);
        //     log.Debug($"[PREDATOR] Player {player.Name} ({player.Realm}) added to secondary queue");
        // }
        //
        // public static void RemovePlayerFromSecondaryQueue(GamePlayer player)
        // {
        //     if (_secondaryQueuedPlayers.Remove(player))
        //     {
        //         log.Debug($"[PREDATOR] Player {player?.Name ?? "Unknown"} removed from secondary queue");
        //     }
        // }
        //
        // public static bool IsPlayerInSecondaryQueue(GamePlayer player)
        // {
        //     return _secondaryQueuedPlayers.Contains(player);
        // }
        //
        // public static List<GamePlayer> GetSecondaryQueuedPlayers()
        // {
        //     return _secondaryQueuedPlayers;
        // }

        private static List<GamePlayer> GetExpandedPreyPool(GamePlayer hunter)
        {
            if (hunter == null)
                return new List<GamePlayer>();

            eRealm excludeRealm = hunter.Realm;
            ushort hunterRegion = hunter.CurrentRegionID;

            List<PredatorBounty> bountySnapshot;
            lock (_bountyLock)
            {
                bountySnapshot = new List<PredatorBounty>(_bounties);
            }

            // SECONDARY QUEUE DISABLED - Only return active predators (opt-in only)
            var activePredators = bountySnapshot
                .Where(b => IsValidPrey(b.Predator) && !b.IsPaused && b.Predator.Realm != excludeRealm)
                .Where(b => b.Predator.CurrentRegionID == hunterRegion)
                .Select(b => b.Predator)
                .ToList();

            return activePredators;

            // SECONDARY QUEUE DISABLED - Code below commented out (opt-out system removed)
            // List<GamePlayer> secondarySnapshot;
            // lock (_queueLock)
            // {
            //     secondarySnapshot = new List<GamePlayer>(_secondaryQueuedPlayers);
            // }
            //
            // var secondaryTargets = secondarySnapshot
            //     .Where(p => IsValidPrey(p) && p.Realm != excludeRealm)
            //     .Where(p => p.CurrentRegionID == hunterRegion)
            //     .ToList();
            //
            // return activePredators.Concat(secondaryTargets).ToList();
        }

        /// <summary>
        /// Gets the expanded stealth prey pool for a stealth hunter.
        /// Only includes active stealth hunters (no secondary queue as stealth classes are exempt).
        /// </summary>
        private static List<GamePlayer> GetExpandedStealthPreyPool(GamePlayer hunter)
        {
            if (hunter == null)
                return new List<GamePlayer>();

            eRealm excludeRealm = hunter.Realm;
            ushort hunterRegion = hunter.CurrentRegionID;

            List<PredatorBounty> stealthBountySnapshot;
            lock (_bountyLock)
            {
                stealthBountySnapshot = new List<PredatorBounty>(_stealthBounties);
            }

            // Only active stealth predators can be prey for stealth hunters
            var activeStealthPredators = stealthBountySnapshot
                .Where(b => IsValidPrey(b.Predator) && !b.IsPaused && b.Predator.Realm != excludeRealm)
                .Where(b => b.Predator.CurrentRegionID == hunterRegion)
                .Select(b => b.Predator)
                .ToList();

            return activeStealthPredators;
        }

        public static void DisqualifyPlayer(GamePlayer player)
        {
            log.Info($"[PREDATOR] Manually disqualifying player {player.Name} ({player.Realm}) - User abandoned hunt");
            CleanupAndDisqualifyPlayer(player, null);
            RemovePlayerAsPredatorOnly(player);  // Only remove as hunter, keep as prey for others
        }

        public static bool PlayerIsActive(GamePlayer player)
        {
            lock (_bountyLock)
            {
                // Check both normal and stealth bounties
                return _bounties.FirstOrDefault(bounty => bounty.Predator == player) != null ||
                       _bounties.FirstOrDefault(bounty => bounty.Prey == player) != null ||
                       _stealthBounties.FirstOrDefault(bounty => bounty.Predator == player) != null ||
                       _stealthBounties.FirstOrDefault(bounty => bounty.Prey == player) != null;
            }
        }

        /// <summary>
        /// Checks if player is an active hunter (has predator role).
        /// Secondary queue prey will return false.
        /// </summary>
        public static bool IsActiveHunter(GamePlayer player)
        {
            lock (_bountyLock)
            {
                // Check both normal and stealth bounties
                return _bounties.FirstOrDefault(bounty => bounty.Predator == player) != null ||
                       _stealthBounties.FirstOrDefault(bounty => bounty.Predator == player) != null;
            }
        }


        public static List<GamePlayer> GetQueuedPlayers()
        {
            lock (_queueLock)
            {
                return new List<GamePlayer>(_queuedPlayers);
            }
        }

        public static bool IsPlayerQueued(GamePlayer player)
        {
            lock (_queueLock)
            {
                // Check both normal and stealth queues
                return _queuedPlayers.Contains(player) || _stealthQueuedPlayers.Contains(player);
            }
        }

        private static bool IsPlayerValid(GamePlayer player)
        {
            if (player == null) return false;
            if (!player.IsAlive) return false;
            if (player.Client?.Account == null) return false;
            if (!player.Client.IsPlaying) return false;
            if (player.LevelToUse != 50) return false;
            if (player.Group != null) return false;
            if (player.CurrentZone is {IsOF: false}) return false;

            return true;
        }

        private static bool IsValidPrey(GamePlayer player)
        {
            // Must be connected, alive, and IN BOUNDS to be valid prey
            return IsPlayerValid(player) && !IsPlayerOutOfBounds(player);
        }

        /// <summary>
        /// Checks if a player is a stealth class (Infiltrator, Scout, Shadowblade, Hunter, Nightshade, Ranger).
        /// Stealth classes have separate queue and matching logic in the predator system.
        /// </summary>
        private static bool IsStealthClass(GamePlayer player)
        {
            if (player == null || player.CharacterClass == null)
                return false;

            return (eCharacterClass)player.CharacterClass.ID is
                eCharacterClass.Infiltrator or
                eCharacterClass.Scout or
                eCharacterClass.Shadowblade or
                eCharacterClass.Hunter or
                eCharacterClass.Nightshade or
                eCharacterClass.Ranger;
        }

        /// <summary>
        /// Checks if a player is within the allowed hunting zones
        /// </summary>
        private static bool IsPlayerInValidZone(GamePlayer player)
        {
            if (player.CurrentZone == null)
                return false;

            var zoneId = player.CurrentZone.ID;

            // Hibernia zones
            if (zoneId == ZONE_EMAIN_MACHA || zoneId == ZONE_BREIFINE)
                return true;

            // Albion zones
            if (zoneId == ZONE_PENNINE || zoneId == ZONE_HADRIANS_WALL)
                return true;

            // Midgard zones
            if (zoneId == ZONE_JAMTLAND || zoneId == ZONE_ODINS_GATE)
                return true;

            return false;
        }

        /// <summary>
        /// Checks if player is within a portal zone-in area (3000 unit radius from portal locations).
        /// These are safe zones where players port in via necklace/medallion system.
        /// </summary>
        private static bool IsInPortalZone(GamePlayer player)
        {
            if (player == null || player.CurrentRegionID == 0)
                return false;

            // Check realm-specific portal locations based on which frontier the player is in
            switch (player.CurrentRegionID)
            {
                case 239: // Albion frontier
                    // Midgard players port to Hadrian from Mid portal
                    if (player.Realm == eRealm.Midgard && player.GetDistanceTo(PORTAL_HADRIAN_FROM_MID) < PORTAL_ZONE_RADIUS)
                        return true;
                    // Hibernia players port to Hadrian from Hib portal
                    if (player.Realm == eRealm.Hibernia && player.GetDistanceTo(PORTAL_HADRIAN_FROM_HIB) < PORTAL_ZONE_RADIUS)
                        return true;
                    break;

                case 240: // Midgard frontier
                    // Albion players port to Odin from Alb portal
                    if (player.Realm == eRealm.Albion && player.GetDistanceTo(PORTAL_ODIN_FROM_ALB) < PORTAL_ZONE_RADIUS)
                        return true;
                    // Hibernia players port to Odin from Hib portal
                    if (player.Realm == eRealm.Hibernia && player.GetDistanceTo(PORTAL_ODIN_FROM_HIB) < PORTAL_ZONE_RADIUS)
                        return true;
                    break;

                case 241: // Hibernia frontier
                    // Albion players port to Emain from Alb portal
                    if (player.Realm == eRealm.Albion && player.GetDistanceTo(PORTAL_EMAIN_FROM_ALB) < PORTAL_ZONE_RADIUS)
                        return true;
                    // Midgard players port to Emain from Mid portal
                    if (player.Realm == eRealm.Midgard && player.GetDistanceTo(PORTAL_EMAIN_FROM_MID) < PORTAL_ZONE_RADIUS)
                        return true;
                    break;
            }

            return false;
        }

        private static bool IsPlayerOutOfBounds(GamePlayer player)
        {
            if (player.CurrentZone == null || player.ObjectState != GameObject.eObjectState.Active)
                return false;

            // Darkness Falls is always out of bounds (Critical violation)
            if (player.CurrentZone.ID == 249)
                return true;

            // If no active Taskmaster, gracefully handle shutdown (don't mark as out of bounds)
            // This is handled separately in the Tick() method
            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt == null)
                return false;

            // Check if player is in valid hunting zones for their realm
            if (!IsPlayerInValidZone(player))
                return true;

            // Check if player is near a keep (Severe violation even within valid zones)
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID))
            {
                if (player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 3000)
                    return true;
            }

            // Check if player is near a friendly guard NPC (Severe violation - guard camping)
            var nearbyGuards = player.GetNPCsInRadius(1000)
                .OfType<GameGuard>()
                .Where(guard => guard.Realm == player.Realm)
                .ToList();

            if (nearbyGuards.Any())
                return true;

            // Check if player is in a portal zone (Severe violation - portal camping)
            // Note: This will be filtered out in Tick() for players who haven't left the portal zone yet
            if (IsInPortalZone(player))
                return true;

            return false;
        }

        private static OutOfBoundsSeverity GetViolationSeverity(GamePlayer player)
        {
            // Darkness Falls = instant disqualification (Critical)
            if (player.CurrentZone != null && player.CurrentZone.ID == 249)
                return OutOfBoundsSeverity.Critical;

            // Check if player is near a keep = Severe violation
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID))
            {
                if (player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 3000)
                    return OutOfBoundsSeverity.Severe;
            }

            // Check if player is near a friendly guard NPC = Severe violation (guard camping)
            var nearbyGuards = player.GetNPCsInRadius(1000)
                .OfType<GameGuard>()
                .Where(guard => guard.Realm == player.Realm)
                .ToList();

            if (nearbyGuards.Any())
                return OutOfBoundsSeverity.Severe;

            // Check if player is in a portal zone = Severe violation (portal camping)
            if (IsInPortalZone(player))
                return OutOfBoundsSeverity.Severe;

            // Default: outside 25k radius from Taskmaster = Moderate violation
            return OutOfBoundsSeverity.Moderate;
        }

        /// <summary>
        /// Get human-readable description of why player is out of bounds
        /// </summary>
        private static string GetViolationDescription(GamePlayer player)
        {
            // Check guards first (most specific)
            var nearbyGuards = player.GetNPCsInRadius(1000)
                .OfType<GameGuard>()
                .Where(guard => guard.Realm == player.Realm)
                .ToList();

            if (nearbyGuards.Any())
                return "near a friendly guard";

            // Check keeps
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID))
            {
                if (player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 3000)
                    return "near a friendly keep";
            }

            // Check portal zones
            if (IsInPortalZone(player))
                return "camping a portal zone";

            // Default to general boundary violation
            return "beyond hunt boundaries";
        }

        private static int GetGracePeriod(OutOfBoundsSeverity severity, PredatorBounty bounty)
        {
            // Critical violations have no grace period
            if (severity == OutOfBoundsSeverity.Critical)
                return 0;

            // Get base grace period from server properties
            int baseGrace = severity == OutOfBoundsSeverity.Severe
                ? Properties.PREDATOR_GRACE_KEEP_CAMPING
                : Properties.PREDATOR_GRACE_OUT_OF_RVR;

            // Reduce grace by 50% for each repeat violation (minimum 20 seconds)
            int reducedGrace = baseGrace;
            for (int i = 0; i < bounty.ViolationCount; i++)
            {
                reducedGrace = (int)(reducedGrace * 0.5);
            }

            return Math.Max(20, reducedGrace);
        }

        private static int GetActiveTimeout(OutOfBoundsSeverity severity)
        {
            // Critical violations have NO timeout (instant disqualification)
            if (severity == OutOfBoundsSeverity.Critical)
                return 0;

            // Get timeout from server properties
            return severity == OutOfBoundsSeverity.Severe
                ? Properties.PREDATOR_TIMEOUT_KEEP_CAMPING
                : Properties.PREDATOR_TIMEOUT_OUT_OF_RVR;
        }

        private static void HandleCriticalViolation(PredatorBounty bounty, GamePlayer player, string violationType)
        {
            log.Info($"[PREDATOR] CRITICAL violation - {player.Name} ({player.Realm}) - {violationType} - Instant disqualification");

            string message = violationType.Contains("group", StringComparison.OrdinalIgnoreCase)
                ? "The hunt is a solitary pursuit. Your mark is forfeit."
                : "You've entered forbidden ground. Your mark is forfeit.";

            player.Out.SendMessage(
                message,
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            CleanupAndDisqualifyPlayer(player, null);
        }

        private static bool IsHunting(GamePlayer predator, GamePlayer prey)
        {
            var bounty = _bounties.FirstOrDefault(b => b.Predator == predator);
            return bounty?.Prey == prey;
        }

        private static bool IsBeingHunted(GamePlayer player)
        {
            return _bounties.Any(b => b.Prey == player);
        }

        private static bool HasActivePrey(GamePlayer player)
        {
            var bounty = _bounties.FirstOrDefault(b => b.Predator == player);
            return bounty?.Prey != null;
        }

        public static void PreyKillsPredator(PredatorBounty bounty)
        {
            if (bounty?.Prey == null || bounty.Predator == null) return;

            GamePlayer predator = bounty.Predator;
            GamePlayer prey = bounty.Prey;

            // Calculate damage as percentage of target's max HP
            double predatorDamagePercent = prey.XPGainers.TryGetValue(predator, out double predatorDamage)
                ? predatorDamage / prey.MaxHealth
                : 0;

            double preyDamagePercent = predator.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / predator.MaxHealth
                : 0;

            string locationMessage = $"{prey.CurrentZone.Description}";

            // Broadcast: Prey defeated their hunter (to both normal and stealth hunters)
            List<PredatorBounty> allBounties;
            List<PredatorBounty> allStealthBounties;
            lock (_bountyLock)
            {
                allBounties = new List<PredatorBounty>(_bounties);
                allStealthBounties = new List<PredatorBounty>(_stealthBounties);
            }

            foreach (var activeBounty in allBounties)
            {
                activeBounty.Predator.Out.SendMessage(
                    GetPreyVictoryBroadcast(prey.Realm, prey.Name, predator.Name, locationMessage),
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            foreach (var stealthBounty in allStealthBounties)
            {
                stealthBounty.Predator.Out.SendMessage(
                    GetPreyVictoryBroadcast(prey.Realm, prey.Name, predator.Name, locationMessage),
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            // Award full reward to prey for successful defense (with rank bonus)
            var preyRankMultiplier = GetRankMultiplier(prey);
            var hunterRankMultiplier = GetRankMultiplier(predator);

            // Prey gets full base reward for successful defense, scaled by damage and rank bonus
            int preyReward = CalculateRPReward(bounty.Reward, preyDamagePercent, preyRankMultiplier);
            prey.GainRealmPoints(preyReward, false, false);
            prey.Out.SendMessage(
                $"You receive {preyReward} realm points for defeating your hunter! (Rank bonus: {preyRankMultiplier:F2}x)", 
                eChatType.CT_Important, 
                eChatLoc.CL_SystemWindow);
                
            // Predator gets partial reward for their efforts, scaled by damage and rank bonus
            int predatorReward = CalculateRPReward(bounty.Reward, predatorDamagePercent, hunterRankMultiplier, 0.5);
            predator.GainRealmPoints(predatorReward, false, false);
            predator.Out.SendMessage(
                $"Your hunt fails, but you receive {predatorReward} realm points for your efforts! (Rank bonus: {hunterRankMultiplier:F2}x)", 
                eChatType.CT_Important, 
                eChatLoc.CL_SystemWindow);

            log.Info($"[PREDATOR] RP Awards - Prey {prey.Name} defeated {predator.Name}: Prey={preyReward} RP (damage={preyDamagePercent:F2}, rank={preyRankMultiplier:F2}), Predator={predatorReward} RP (damage={predatorDamagePercent:F2}, rank={hunterRankMultiplier:F2})");

            // Update reputation system
            UpdateCombatReputation(predator, prey, false);
        }

        public static void PredatorKillsPrey(PredatorBounty bounty)
        {
            if (bounty?.Prey == null || bounty.Predator == null) return;

            GamePlayer predator = bounty.Predator;
            GamePlayer prey = bounty.Prey;

            // Calculate damage as percentage of target's max HP
            double predatorDamagePercent = prey.XPGainers.TryGetValue(predator, out double predatorDamage)
                ? predatorDamage / prey.MaxHealth
                : 0;

            double preyDamagePercent = predator.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / predator.MaxHealth
                : 0;

            string locationMessage = $"{prey.CurrentZone.Description}";

            // Broadcast: Predator successfully hunted their prey (to both normal and stealth hunters)
            List<PredatorBounty> allBounties;
            List<PredatorBounty> allStealthBounties;
            lock (_bountyLock)
            {
                allBounties = new List<PredatorBounty>(_bounties);
                allStealthBounties = new List<PredatorBounty>(_stealthBounties);
            }

            foreach (var activeBounty in allBounties)
            {
                activeBounty.Predator.Out.SendMessage(
                    GetPredatorVictoryBroadcast(predator.Realm, predator.Name, prey.Name, locationMessage),
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            foreach (var stealthBounty in allStealthBounties)
            {
                stealthBounty.Predator.Out.SendMessage(
                    GetPredatorVictoryBroadcast(predator.Realm, predator.Name, prey.Name, locationMessage),
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            // Streamlined RP award system - base reward scaled by participation and rank bonus
            var hunterRankMultiplier = GetRankMultiplier(predator);
            var preyRankMultiplier = GetRankMultiplier(prey);

            // Predator gets full base reward for successful hunt, scaled by damage and rank bonus
            int predatorReward = CalculateRPReward(bounty.Reward, predatorDamagePercent, hunterRankMultiplier);
            if (predatorReward > 0)
            {
                predator.GainRealmPoints(predatorReward, false, false);
                predator.Out.SendMessage(
                    $"You receive {predatorReward} realm points for slaying your prey! (Rank bonus: {hunterRankMultiplier:F2}x)", 
                    eChatType.CT_Important, 
                    eChatLoc.CL_SystemWindow);
            }

            // Prey gets partial reward for defensive efforts, scaled by damage and rank bonus
            int preyReward = CalculateRPReward(bounty.Reward, preyDamagePercent, preyRankMultiplier, 0.75);
            if (preyReward > 0)
            {
                prey.GainRealmPoints(preyReward, false, false);
                prey.Out.SendMessage(
                    $"You receive {preyReward} realm points for a valiant defense! (Rank bonus: {preyRankMultiplier:F2}x)", 
                    eChatType.CT_Important, 
                    eChatLoc.CL_SystemWindow);
            }

            log.Info($"[PREDATOR] RP Awards - Predator {predator.Name} killed {prey.Name}: Predator={predatorReward} RP (damage={predatorDamagePercent:F2}, rank={hunterRankMultiplier:F2}), Prey={preyReward} RP (damage={preyDamagePercent:F2}, rank={preyRankMultiplier:F2})");

            bounty.Prey = null;

            // Update reputation system and create death location
            UpdateCombatReputation(predator, prey, true);
            CreateDeathLocation(predator, prey, new Point3D(prey.X, prey.Y, prey.Z), prey.CurrentZone.ID, prey.CurrentRegionID);
        }

        /// <summary>
        /// Calculate RP reward based on base reward, damage percentage, rank multiplier, and optional scaling factor
        /// </summary>
        /// <param name="baseReward">Base RP reward amount</param>
        /// <param name="damagePercent">Percentage of damage dealt (0.0 to 1.0)</param>
        /// <param name="rankMultiplier">Rank bonus multiplier</param>
        /// <param name="scalingFactor">Optional scaling factor (default 1.0 for full reward)</param>
        /// <returns>Calculated RP reward</returns>
        private static int CalculateRPReward(int baseReward, double damagePercent, double rankMultiplier, double scalingFactor = 1.0)
        {
            // Ensure damage percentage is within valid range
            damagePercent = Math.Max(0.0, Math.Min(1.0, damagePercent));

            // Calculate reward: Base * Damage * Rank Bonus * Scaling
            double calculatedReward = baseReward * damagePercent * rankMultiplier * scalingFactor;
            
            // Ensure minimum reward of 1 RP if any damage was dealt
            if (damagePercent > 0 && calculatedReward < 1)
            {
                calculatedReward = 1;
            }
            
            return (int)Math.Round(calculatedReward);
        }

        private static void BroadcastPreyMessage(GamePlayer player)
        {
            var activeBounty = _bounties.FirstOrDefault(b => b.Predator == player);
            if (activeBounty == null) return;
            if (activeBounty.Prey == null) return;
            if (!activeBounty.Prey.IsAlive) return;

            // Skip if both players are in combat with each other
            if (activeBounty.Predator.InCombat && activeBounty.Prey.InCombat) return;

            var trackingStage = activeBounty.GetCurrentTrackingStage();
            var message = GetProgressiveTrackingMessage(activeBounty, trackingStage);

            if (!string.IsNullOrEmpty(message))
            {
                activeBounty.Predator.Out.SendMessage(message, eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);

                            // Send counter-message to prey if appropriate
            var preyMessage = GetPreyCounterMessage(activeBounty, trackingStage);
            if (!string.IsNullOrEmpty(preyMessage))
            {
                activeBounty.Prey.Out.SendMessage(preyMessage, eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
            }
            }
        }

        private static string GetProgressiveTrackingMessage(PredatorBounty bounty, TrackingStage stage)
        {
            var predator = bounty.Predator;
            var prey = bounty.Prey;
            bool sameZone = predator.CurrentZone == prey.CurrentZone;
            bool inVisibilityRange = sameZone && predator.GetDistanceTo(prey) <= WorldMgr.VISIBILITY_DISTANCE;

            switch (stage)
            {
                case TrackingStage.Initial:
                    return GetInitialTrackingMessage(bounty, sameZone);

                case TrackingStage.Active:
                    return GetActiveTrackingMessage(bounty, sameZone);

                case TrackingStage.ClosingIn:
                    return GetClosingInTrackingMessage(bounty, sameZone, inVisibilityRange);

                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Stage 1: Initial (0-3 minutes) - Zone and compass only
        /// </summary>
        private static string GetInitialTrackingMessage(PredatorBounty bounty, bool sameZone)
        {
            var prey = bounty.Prey;
            var predator = bounty.Predator;

            if (!sameZone)
                return $"Your prey lurks somewhere in {prey.CurrentZone.Description}";

            // Same zone - just compass direction
            return $"You sense your prey to the {GetCardinalDirection(prey.GetHeading(predator))}";
        }

        /// <summary>
        /// Stage 2: Active (3-10 minutes) - Landmark tracking begins
        /// </summary>
        private static string GetActiveTrackingMessage(PredatorBounty bounty, bool sameZone)
        {
            var prey = bounty.Prey;
            var predator = bounty.Predator;

            if (!sameZone)
                return $"Your prey moves through {prey.CurrentZone.Description}";

            // Same zone - use landmark-based location
            var landmarkLocation = GetLandmarkBasedLocation(prey, predator);
            if (!string.IsNullOrEmpty(landmarkLocation))
                return $"Your prey is {landmarkLocation}";

            // Fallback if no landmarks configured
            return $"Your prey is to the {GetCardinalDirection(prey.GetHeading(predator))}";
        }

        /// <summary>
        /// Stage 3: ClosingIn (10+ minutes) - Landmark tracking + distance qualifier
        /// </summary>
        private static string GetClosingInTrackingMessage(PredatorBounty bounty, bool sameZone, bool inVisibilityRange)
        {
            var prey = bounty.Prey;
            var predator = bounty.Predator;

            if (!sameZone)
                return $"Your prey hunts within {prey.CurrentZone.Description}";

            // Same zone - landmark with distance qualifier integrated
            var landmarkLocation = GetLandmarkBasedLocation(prey, predator);
            if (!string.IsNullOrEmpty(landmarkLocation))
            {
                // Get distance and add qualifier
                double distance = predator.GetDistanceTo(prey);
                string distanceQualifier = GetDistanceQualifier(distance);

                return $"Your prey is {distanceQualifier}, {landmarkLocation}";
            }

            // Fallback if no landmarks configured
            return $"Your prey is to the {GetCardinalDirection(prey.GetHeading(predator))}";
        }

        /// <summary>
        /// Get distance qualifier for Stage 3 tracking
        /// </summary>
        private static string GetDistanceQualifier(double distance)
        {
            if (distance < WorldMgr.VISIBILITY_DISTANCE)
                return "close";
            else if (distance < WorldMgr.VISIBILITY_DISTANCE * 2.5)
                return "at moderate distance";
            else
                return "distant";
        }

        /// <summary>
        /// Prey counter-messages - warnings when hunter is nearby (based on visibility range, not tracking stage)
        /// </summary>
        private static string GetPreyCounterMessage(PredatorBounty bounty, TrackingStage stage)
        {
            var predator = bounty.Predator;
            var prey = bounty.Prey;
            bool sameZone = predator.CurrentZone == prey.CurrentZone;
            bool inVisibilityRange = sameZone && predator.GetDistanceTo(prey) <= WorldMgr.VISIBILITY_DISTANCE;

            // Don't warn mutual hunters
            if (IsHunting(prey, predator))
                return string.Empty;

            // Warnings only trigger when within visibility range or during ClosingIn stage
            if (inVisibilityRange)
                return "You sense eyes upon you!";

            // Stage-based warnings for same zone proximity
            if (sameZone && stage == TrackingStage.ClosingIn)
                return "You sense danger nearby...";

            return string.Empty;
        }

        private static string GetPreyAreaDescription(GamePlayer prey)
        {
            try
            {
                var area = prey.CurrentZone.GetAreasOfSpot(prey.X, prey.Y, prey.Z)
                    .OfType<AbstractArea>()
                    .FirstOrDefault(a => a.DisplayMessage && !string.IsNullOrEmpty(a.Description));

                return area?.Description ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string GetPreyActivityHint(GamePlayer prey)
        {
            if (prey.InCombat)
                return "Fighting";

            if (prey.IsMoving)
                return "Moving";

            if (prey.IsStealthed)
                return "Stealthed";

            if (prey.IsSitting)
                return "Sitting";

            return "Idle";
        }

        private static string GetPreyBehaviorHint(GamePlayer prey)
        {
            var hints = new List<string>();

            if (prey.InCombat)
                hints.Add("fighting");
            else if (prey.IsMoving)
                hints.Add("moving cautiously");
            else if (prey.IsSitting)
                hints.Add("resting");
            else
                hints.Add("standing alert");

            if (prey.IsStealthed)
                hints.Add("hiding in the shadows");

            return hints.Any() ? string.Join(", ", hints) : string.Empty;
        }

        private static string GetPreyMovementHint(GamePlayer prey)
        {
            if (!prey.IsMoving)
                return "Idle";
            else
                return "Moving";
        }

        private static string GetPreyStealthHint(GamePlayer prey)
        {
            if (prey.IsStealthed)
                return "Hiding in the shadows";

            return string.Empty;
        }

        private static string GetProximityToLandmarks(GamePlayer prey)
        {
            try
            {
                // Check proximity to keeps
                var nearbyKeeps = GameServer.KeepManager.GetKeepsOfRegion(prey.CurrentRegionID)
                    .Where(keep => prey.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 5000)
                    .OrderBy(keep => prey.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)))
                    .FirstOrDefault();

                if (nearbyKeeps != null)
                {
                    string realmName = GetRealmDisplayName(nearbyKeeps.Realm);
                    double distance = prey.GetDistanceTo(new Point3D(nearbyKeeps.X, nearbyKeeps.Y, nearbyKeeps.Z));

                    if (distance < 2000)
                        return $"Very close to {realmName} keep";
                    else if (distance < 3500)
                        return $"Near {realmName} keep";
                    else
                        return $"Approaching {realmName} territory";
                }

                return string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static long GetTrackingMessageCooldown(TrackingStage stage)
        {
            return stage switch
            {
                TrackingStage.Initial => 60, // 60 seconds - sparse for organic discovery
                TrackingStage.Active => 45, // 45 seconds - regular updates
                TrackingStage.ClosingIn => 30, // 30 seconds - frequent updates to build tension
                _ => 45
            };
        }

        private static string GetRoughDistance(double distance)
        {
            return distance switch
            {
                < 300 => "very close",
                < 600 => "close",
                < 1000 => "moderate distance",
                < 2000 => "far",
                < 5000 => "very far",
                < 10000 => "distant",
                _ => "extremely distant"
            };
        }

        public static string GetCardinalDirection(ushort heading)
        {
            // Each cardinal direction covers 512 units (4096 / 8)
            // North     = 3840 - 4096 & 0 - 256     (Center at 0/4096)
            // Northeast = 256 - 768                  (Center at 512)
            // East      = 768 - 1280                (Center at 1024)
            // Southeast = 1280 - 1792               (Center at 1536)
            // South     = 1792 - 2304               (Center at 2048)
            // Southwest = 2304 - 2816               (Center at 2560)
            // West      = 2816 - 3328               (Center at 3072)
            // Northwest = 3328 - 3840               (Center at 3584)

            if (heading > 3840 || heading <= 256)
                return "N";
            if (heading > 256 && heading <= 768)
                return "NE";
            if (heading > 768 && heading <= 1280)
                return "E";
            if (heading > 1280 && heading <= 1792)
                return "SE";
            if (heading > 1792 && heading <= 2304)
                return "S";
            if (heading > 2304 && heading <= 2816)
                return "SW";
            if (heading > 2816 && heading <= 3328)
                return "W";
            if (heading > 3328 && heading <= 3840)
                return "NW";

            return "Unknown"; // Default fallback
        }

        public static PredatorBounty GetBountyForPredator(GamePlayer predator)
        {
            lock (_bountyLock)
            {
                return _bounties.FirstOrDefault(bounty => bounty.Predator == predator);
            }
        }

        public static PredatorBounty GetStealthBountyForPredator(GamePlayer predator)
        {
            lock (_bountyLock)
            {
                return _stealthBounties.FirstOrDefault(bounty => bounty.Predator == predator);
            }
        }

        public static List<GamePlayer> GetHuntersFor(GamePlayer prey)
        {
            lock (_bountyLock)
            {
                return _bounties.Where(bounty => bounty.Prey == prey).Select(bounty => bounty.Predator).ToList();
            }
        }

        public static IEnumerable<PredatorBounty> GetBountiesNeedingPrey()
        {
            lock (_bountyLock)
            {
                return _bounties.Where(bounty => bounty.Prey == null).ToList();
            }
        }

        public static IEnumerable<PredatorBounty> GetAllBounties()
        {
            lock (_bountyLock)
            {
                return new List<PredatorBounty>(_bounties);
            }
        }

        public static List<GamePlayer> GetUnhunted()
        {
            lock (_bountyLock)
            {
                var huntedPrey = _bounties.Where(b => b.Prey != null).Select(b => b.Prey).ToList();
                return _bounties.Select(b => b.Predator).Where(p => !huntedPrey.Contains(p)).ToList();
            }
        }

        public static List<GamePlayer> GetOverhunted()
        {
            lock (_bountyLock)
            {
                return _bounties.GroupBy(b => b.Prey)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToList();
            }
        }

        public static IList<string> GetStatus()
        {
            List<string> temp = new List<string>();
            List<PredatorBounty> bountySnapshot;

            lock (_bountyLock)
            {
                bountySnapshot = new List<PredatorBounty>(_bounties);
            }

            temp.Add($"Active Hunters: {bountySnapshot.Count} | Queued: {GetQueuedPlayers().Count} | Unhunted: {GetUnhunted().Count} | Overhunted: {GetOverhunted().Count} \n");

            foreach (var activeBounty in bountySnapshot)
            {
                temp.Add($"Predator: {activeBounty.Predator?.Name} | Prey: {activeBounty.Prey?.Name} | Reward: {activeBounty.Reward}");
            }

            return temp;
        }

        /// <summary>
        /// Gets minimal prey tracking information for stealth hunters.
        /// No cardinal directions, no tracking stages, minimal region info.
        /// </summary>
        private static IList<string> GetStealthPreyInfo(GamePlayer predator, PredatorBounty stealthBounty)
        {
            List<string> temp = new List<string>();

            if (stealthBounty.Prey == null)
            {
                var huntDuration = stealthBounty.GetHuntDuration();
                temp.Add($"Your instincts sharpen, but no prey is yet assigned.\n" +
                         $"\n" +
                         $"Hunt Duration: {huntDuration.Minutes}m {huntDuration.Seconds}s\n" +
                         $"\n" +
                         $"Please standby and a new target will be chosen soon.");
            }
            else
            {
                GamePlayer prey = stealthBounty.Prey;
                var trackingDuration = stealthBounty.GetPreyTrackingDuration();
                var rankTitle = GetRankTitle(prey);

                // Minimal tracking info - region only, no zone detail, no directions
                string regionInfo = prey.CurrentRegion?.Description ?? "Unknown Region";

                var baseInfo = $"TARGET: {prey.Name} ({prey.RaceName})\n" +
                              $"REGION: {regionInfo}\n" +
                              $"TRACKING: {trackingDuration.Minutes}m {trackingDuration.Seconds}s\n" +
                              $"RANK: {rankTitle}\n" +
                              $"\n" +
                              $"Stealth prey leaves few traces. Only your instincts can guide you.";

                temp.Add(baseInfo);
            }

            // No prey counts or echoes of the hunt for stealth tracking

            return temp;
        }

        public static IList<string> GetActivePrey(GamePlayer predator)
        {
            if (!PlayerIsActive(predator)) return null;

            // Check if this is a stealth hunter - they get minimal tracking info
            PredatorBounty stealthBounty;
            lock (_bountyLock)
            {
                stealthBounty = _stealthBounties.FirstOrDefault(x => x.Predator == predator);
            }

            if (stealthBounty != null)
            {
                return GetStealthPreyInfo(predator, stealthBounty);
            }

            // Normal hunter - full tracking
            List<string> temp = new List<string>();

            PredatorBounty activeBounty;
            lock (_bountyLock)
            {
                activeBounty = _bounties.FirstOrDefault(x => x.Predator == predator);
            }

            if (activeBounty == null) return null;

            if (activeBounty.Prey == null)
            {
                var huntDuration = activeBounty.GetHuntDuration();
                temp.Add($"Your senses sharpen, but your primal instincts do not detect any valid prey.\n" +
                         $"\n" +
                         $"Hunt Duration: {huntDuration.Minutes}m {huntDuration.Seconds}s\n" +
                         $"\n" +
                         $"Please standby and a new target will be chosen soon.");
            }
            else
            {
                GamePlayer prey = activeBounty.Prey;
                var trackingStage = activeBounty.GetCurrentTrackingStage();
                var trackingDuration = activeBounty.GetPreyTrackingDuration();
                var stageDescription = GetTrackingStageDescription(trackingStage);

                var directionInfo = prey.CurrentZone == predator.CurrentZone ?
                    $" ({GetCardinalDirection(prey.GetHeading(predator))})" : "";

                var rankTitle = GetRankTitle(prey);
                var nearbyLocations = GetNearbyDeathLocations(predator, 3000);
                
                var baseInfo = $"TARGET: {prey.Name} ({prey.RaceName})\n" +
                              $"LOCATION: {prey.CurrentZone.Description}{directionInfo}\n" +
                              $"TRACKING: {stageDescription} {trackingDuration.Minutes}m {trackingDuration.Seconds}s\n" +
                              $"RANK: {rankTitle}\n" +
                              $"\n" +
                              GetDetailedTrackingInfo(activeBounty);
                
                if (nearbyLocations.Any())
                {
                    baseInfo += $"\n\nECHOES OF THE HUNT:";
                    foreach (var location in nearbyLocations.Take(3)) // Limit to 3 most recent
                    {
                        var distance = predator.GetDistanceTo(location.Location);
                        var timeAgo = TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - location.CreatedTime);
                        var timeDesc = timeAgo.TotalHours >= 1 ? $"{timeAgo.Hours}h ago" : $"{timeAgo.Minutes}m ago";
                        
                        baseInfo += $"\n[{distance:N0}u - {timeDesc}] {location.GetBriefSummary()}";
                        
                        // Show the message for the closest/most recent location
                        if (distance <= 500 || location == nearbyLocations.First())
                        {
                            baseInfo += $"\n  \"{location.Message}\"";
                        }
                    }
                }

                temp.Add(baseInfo);
            }

            var preyCountsDisplay = GetPreyCountsByRegion(predator);
            if (!string.IsNullOrEmpty(preyCountsDisplay))
            {
                temp.Add(preyCountsDisplay);
            }

            return temp;
        }

        public static IList<string> GetHuntInfo(GamePlayer player)
        {
            var result = new List<string>();
            var reputation = GetOrCreateReputation(player);
            var currentRank = reputation.GetCurrentRank();
            var progress = reputation.GetRankProgress();
            var progressPercent = (int)(progress * 100);
            var killsToNext = reputation.GetKillsToNextRank();

            // Header
            result.Add("=== PREDATOR STATISTICS ===");
            result.Add("");

            // Core stats (matching Huntmaster format)
            result.Add($"Rank: {reputation.GetRankTitle()}");
            result.Add($"Total Kills: {reputation.TotalKills}");
            result.Add($"Total Deaths: {reputation.TotalDeaths}");
            result.Add($"Current Streak: {reputation.KillStreak}");
            result.Add($"Best Streak: {reputation.BestStreak}");
            result.Add($"Successful Hunts: {reputation.SuccessfulHunts}");

            // Rank progress
            if (killsToNext > 0)
            {
                result.Add("");
                result.Add($"Next Rank: {reputation.GetNextRankName()}");
                result.Add($"Progress: {progressPercent}% ({killsToNext} kills needed)");
            }
            else
            {
                result.Add("");
                result.Add("You have achieved the highest rank!");
            }

            // KDR and bonuses
            double kdr = reputation.TotalDeaths > 0
                ? Math.Round((double)reputation.TotalKills / reputation.TotalDeaths, 2)
                : reputation.TotalKills;

            result.Add($"Kill/Death Ratio: {kdr}");
            result.Add($"Hunt Rank Bonus: +{((reputation.GetRankMultiplier() - 1.0) * 100):F0}% to predator RP");

            // Current hunt status section
            result.Add("");
            result.Add("--- CURRENT HUNT STATUS ---");

            if (PlayerIsActive(player))
            {
                PredatorBounty activeBounty;
                lock (_bountyLock)
                {
                    activeBounty = _bounties.FirstOrDefault(x => x.Predator == player);
                }

                if (activeBounty != null)
                {
                    var huntDuration = activeBounty.GetHuntDuration();
                    result.Add($"Status: Active Hunter");
                    result.Add($"Duration: {huntDuration.Minutes}m {huntDuration.Seconds}s");

                    if (activeBounty.Prey != null)
                    {
                        result.Add($"Target: {activeBounty.Prey.Name} in {activeBounty.Prey.CurrentZone.Description}");
                    }
                    else
                    {
                        result.Add($"Target: Awaiting assignment");
                    }
                }
                else
                {
                    result.Add("Status: Active Hunter");
                }
            }
            else if (IsPlayerQueued(player))
            {
                result.Add("Status: Queued (awaiting matching)");
            }
            else
            {
                result.Add("Status: Not participating");
                result.Add("");
                result.Add("Use '/predator join' to enter the hunt!");
            }

            // Prey availability section
            result.Add("");
            result.Add("--- PREY AVAILABILITY ---");

            bool isStealthClass = IsStealthClass(player);
            int albionCount = CountValidPreyInRegion(player, 239, isStealthClass);
            int midgardCount = CountValidPreyInRegion(player, 240, isStealthClass);
            int hiberniaCount = CountValidPreyInRegion(player, 241, isStealthClass);

            string preyLabel = isStealthClass ? "stealth prey" : "prey";
            result.Add($"Albion Frontier: {albionCount} {preyLabel}");
            result.Add($"Midgard Frontier: {midgardCount} {preyLabel}");
            result.Add($"Hibernia Frontier: {hiberniaCount} {preyLabel}");

            // Calling cards section
            result.Add("");
            result.Add("--- CALLING CARDS ---");

            var unlockedCards = reputation.GetUnlockedCallingCards();
            result.Add($"Unlocked: {unlockedCards.Count}");

            if (!string.IsNullOrEmpty(reputation.SelectedCallingCard))
            {
                result.Add($"Active: \"{reputation.SelectedCallingCard}\"");
            }
            else
            {
                result.Add("Active: None selected");
                if (unlockedCards.Count > 0)
                {
                    result.Add("Use '/predator message' to select one");
                }
            }

            // Current cycle stats section
            result.Add("");
            result.Add("--- CURRENT CYCLE ---");

            PredatorCycleStats cycleStats;
            lock (_cycleStatsLock)
            {
                string key = $"{player.Name}_{(int)player.Realm}";
                _cycleStats.TryGetValue(key, out cycleStats);
            }

            // Calculate time remaining until cycle end
            long currentTime = GameLoop.GameLoopTime;
            long nextResetTime = lastResetTick + (Properties.PREDATOR_RESET_INTERVAL * 60000);
            long timeRemainingMs = nextResetTime - currentTime;
            int minutesRemaining = (int)(timeRemainingMs / 60000);
            int secondsRemaining = (int)((timeRemainingMs % 60000) / 1000);

            if (cycleStats != null && cycleStats.ParticipatedThisCycle)
            {
                result.Add($"Fights This Cycle: {cycleStats.ValidParticipationsThisCycle}");
                result.Add($"Wins This Cycle: {cycleStats.KillsThisCycle}");
                result.Add($"Time Until Cycle End: {minutesRemaining}m {secondsRemaining}s");
            }
            else
            {
                result.Add("Not yet active this cycle");
                result.Add($"Time Until Cycle End: {minutesRemaining}m {secondsRemaining}s");
            }

            // Related commands section
            result.Add("");
            result.Add("--- RELATED COMMANDS ---");
            result.Add("/predator prey - View current target");
            result.Add("/predator cards - View nearby calling cards");
            result.Add("/predator message - Change calling card");
            result.Add("/predator reputation - Full reputation details");

            result.Add("");
            result.Add("===========================");

            return result;
        }

        private static string GetPreyCountsByRegion(GamePlayer predator)
        {
            bool isStealthHunter = IsStealthClass(predator);

            var albionCount = CountValidPreyInRegion(predator, 239, isStealthHunter);
            var midgardCount = CountValidPreyInRegion(predator, 240, isStealthHunter);
            var hiberniaCount = CountValidPreyInRegion(predator, 241, isStealthHunter);

            string preyType = isStealthHunter ? "stealth prey" : "prey";

            return $"\nAVAILABLE {preyType.ToUpper()} BY FRONTIER:\n" +
                   $"Albion Frontier: {albionCount}\n" +
                   $"Midgard Frontier: {midgardCount}\n" +
                   $"Hibernia Frontier: {hiberniaCount}\n\n" +
                   $"Targets are only assigned within your current frontier.";
        }

        private static int CountValidPreyInRegion(GamePlayer predator, ushort regionId, bool countStealthOnly)
        {
            eRealm excludeRealm = predator.Realm;

            if (countStealthOnly)
            {
                // Stealth hunters only count stealth prey (active stealth hunters)
                List<PredatorBounty> stealthBountySnapshot;
                lock (_bountyLock)
                {
                    stealthBountySnapshot = new List<PredatorBounty>(_stealthBounties);
                }

                return stealthBountySnapshot
                    .Where(b => IsValidPrey(b.Predator) && !b.IsPaused && b.Predator.Realm != excludeRealm)
                    .Count(b => b.Predator.CurrentRegionID == regionId);
            }
            else
            {
                // SECONDARY QUEUE DISABLED - Normal hunters count only active hunters (opt-in only)
                List<PredatorBounty> bountySnapshot;
                lock (_bountyLock)
                {
                    bountySnapshot = new List<PredatorBounty>(_bounties);
                }

                var activePredators = bountySnapshot
                    .Where(b => IsValidPrey(b.Predator) && !b.IsPaused && b.Predator.Realm != excludeRealm)
                    .Count(b => b.Predator.CurrentRegionID == regionId);

                return activePredators;

                // SECONDARY QUEUE DISABLED - Code below commented out (opt-out system removed)
                // List<GamePlayer> secondarySnapshot;
                // lock (_queueLock)
                // {
                //     secondarySnapshot = new List<GamePlayer>(_secondaryQueuedPlayers);
                // }
                //
                // var secondaryTargets = secondarySnapshot
                //     .Where(p => IsValidPrey(p) && p.Realm != excludeRealm)
                //     .Count(p => p.CurrentRegionID == regionId);
                //
                // return activePredators + secondaryTargets;
            }
        }

        private static string GetTrackingStageDescription(TrackingStage stage)
        {
            return stage switch
            {
                TrackingStage.Initial => "",
                TrackingStage.Active => "",
                TrackingStage.ClosingIn => "",
                _ => "Unknown"
            };
        }

        private static string GetDetailedTrackingInfo(PredatorBounty bounty)
        {
            var stage = bounty.GetCurrentTrackingStage();
            var prey = bounty.Prey;
            var predator = bounty.Predator;
            bool sameZone = predator.CurrentZone == prey.CurrentZone;

            return stage switch
            {
                TrackingStage.Initial => sameZone ? $"Direction: {GetCardinalDirection(prey.GetHeading(predator))}" : "",

                TrackingStage.Active => sameZone ? GetLandmarkInfo(prey, predator) : "",

                TrackingStage.ClosingIn => sameZone ? GetLandmarkInfoWithDistance(prey, predator) : "",

                _ => ""
            };
        }

        private static string GetLandmarkInfo(GamePlayer prey, GamePlayer predator)
        {
            var landmarkLocation = GetLandmarkBasedLocation(prey, predator);
            if (!string.IsNullOrEmpty(landmarkLocation))
                return $"Landmark: {landmarkLocation}";

            return $"Direction: {GetCardinalDirection(prey.GetHeading(predator))}";
        }

        private static string GetLandmarkInfoWithDistance(GamePlayer prey, GamePlayer predator)
        {
            var landmarkLocation = GetLandmarkBasedLocation(prey, predator);
            if (!string.IsNullOrEmpty(landmarkLocation))
            {
                double distance = predator.GetDistanceTo(prey);
                string distanceQualifier = GetDistanceQualifier(distance);
                return $"Landmark: {distanceQualifier}, {landmarkLocation}";
            }

            return $"Direction: {GetCardinalDirection(prey.GetHeading(predator))}";
        }

        // ============= REPUTATION & CALLING CARD SYSTEM =============
        
        public static string GetRealmDisplayName(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Albion",
                eRealm.Midgard => "Midgard", 
                eRealm.Hibernia => "Hibernia",
                _ => "Unknown"
            };
        }
        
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

                if (dbProgression != null)
                {
                    string key = $"{player.Name}_{player.Realm}";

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

                    _combatReputations[key] = reputation;
                    log.Info($"[PREDATOR] Loaded progression for {player.Name}: Rank {reputation.GetCurrentRank()}, {reputation.TotalKills} kills");
                }
                else
                {
                    log.Debug($"[PREDATOR] No existing progression found for {player.Name}, will create on first activity");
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

                if (!_combatReputations.TryGetValue(key, out var reputation))
                {
                    // No reputation data to save
                    return;
                }

                var dbProgression = GameServer.Database.SelectObject<DbPredatorProgression>(
                    DB.Column("PlayerName").IsEqualTo(player.Name)
                    .And(DB.Column("Realm").IsEqualTo((int)player.Realm)));

                if (dbProgression == null)
                {
                    // Create new record
                    dbProgression = new DbPredatorProgression
                    {
                        PlayerName = player.Name,
                        Realm = (int)player.Realm
                    };
                }

                // Update all fields
                dbProgression.SuccessfulHunts = reputation.SuccessfulHunts;
                dbProgression.KillStreak = reputation.KillStreak;
                dbProgression.BestStreak = reputation.BestStreak;
                dbProgression.TotalKills = reputation.TotalKills;
                dbProgression.TotalDeaths = reputation.TotalDeaths;
                dbProgression.LastActiveTime = reputation.LastActiveTime;
                dbProgression.SelectedCallingCard = reputation.SelectedCallingCard ?? "";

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
            }
            catch (Exception e)
            {
                log.Error($"[PREDATOR] Failed to save progression for {player.Name}: {e.Message}", e);
            }
        }

        public static void CreateDeathLocation(GamePlayer hunter, GamePlayer victim, Point3D location, ushort zoneID, ushort regionID)
        {
            var reputation = GetOrCreateReputation(hunter);
            var unlockedCards = reputation.GetUnlockedCallingCards();
            string selectedMessage = reputation.SelectedCallingCard ?? unlockedCards.FirstOrDefault() ?? "The hunt continues.";
            string rankTitle = reputation.GetRankTitle();
            int rank = (int)reputation.GetCurrentRank();

            var deathLocation = new PredatorDeathLocation(hunter.Name, hunter.Realm, victim.Name, victim.Realm,
                selectedMessage, location, zoneID, regionID, rankTitle, rank);

            lock (_deathLocationsLock)
            {
                _deathLocations.Add(deathLocation);
            }

            // Spawn decorative objects at death location
            deathLocation.SpawnDecorativeObjects();

            // Broadcast the kill to all active hunters remains the same...
    
            log.Info($"[PREDATOR] Death location created: {hunter.Name} -> {victim.Name} in zone {zoneID} with message: '{selectedMessage}'");
        }

        private static void CleanupExpiredDeathLocations()
        {
            List<PredatorDeathLocation> expiredLocations;
            lock (_deathLocationsLock)
            {
                expiredLocations = _deathLocations.Where(loc => loc.IsExpired()).ToList();
                foreach (var expiredLocation in expiredLocations)
                {
                    _deathLocations.Remove(expiredLocation);
                }
            }

            foreach (var expiredLocation in expiredLocations)
            {
                expiredLocation.DestroyDecorativeObjects();
                log.Debug($"[PREDATOR] Removed expired death location {expiredLocation.ID}");
            }
        }

        /// <summary>
        /// Get death locations near a game object within specified radius
        /// Optimized to calculate distance only once per location
        /// </summary>
        public static List<PredatorDeathLocation> GetNearbyDeathLocations(GameObject source, int radius = 2000)
        {
            lock (_deathLocationsLock)
            {
                return _deathLocations
                    .Where(loc => loc.RegionID == source.CurrentRegionID)
                    .Select(loc => new { Location = loc, Distance = source.GetDistanceTo(loc.Location) })
                    .Where(x => x.Distance <= radius)
                    .OrderBy(x => x.Distance)
                    .Select(x => x.Location)
                    .ToList();
            }
        }

        public static IList<string> GetDeathLocationStatus(GamePlayer player)
        {
            var result = new List<string>();
            
            // Permission check for non-admin players
            if (!PlayerIsActive(player) && !IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
            {
                result.Add("You must be participating in the hunt to view calling cards.");
                return result;
            }
            
            // Get undiscovered cards in the same zone
            var undiscoveredCards = GetUndiscoveredCardsInZone(player);
            var nearbyUndiscovered = undiscoveredCards
                .OrderBy(loc => player.GetDistanceTo(loc.Location))
                .Take(3)
                .ToList();
            
            // Get recently discovered cards for this session
            var recentlyDiscovered = GetRecentlyDiscoveredCards(player);
            
            // Section 1: Nearby Undiscovered Cards
            if (nearbyUndiscovered.Any())
            {
                result.Add("NEARBY UNDISCOVERED HUNT TRACES:");
                result.Add("");
                
                foreach (var location in nearbyUndiscovered)
                {
                    var distance = player.GetDistanceTo(location.Location);
                    var heading = GetCardinalDirection(location.Location.GetHeading(player));

                    string locationInfo = $"[{heading}";
                    if (distance <= 10000)
                    {
                        locationInfo += $" - {distance:N0}u";
                    }
                    locationInfo += "] Undiscovered Hunt Trace";

                    result.Add(locationInfo);
                }
                result.Add("");
            }
            else
            {
                result.Add("No undiscovered hunt traces detected in this area.");
                result.Add("");
            }
            
            // Section 2: Recently Discovered Cards
            if (recentlyDiscovered.Any())
            {
                result.Add("RECENTLY DISCOVERED HUNT RECORDS:");
                result.Add("");
                
                foreach (var discovery in recentlyDiscovered)
                {
                    var timeAgo = TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - discovery.DiscoveryTime);
                    var timeDesc = timeAgo.TotalHours >= 1 ? $"{timeAgo.Hours}h {timeAgo.Minutes}m ago" : $"{timeAgo.Minutes}m ago";
                    
                    result.Add($"[{timeDesc}] {discovery.HunterTitle} {discovery.HunterName} -> {discovery.VictimName}");
                    result.Add($"  \"{discovery.Message}\"");
                    result.Add("");
                }
            }
            else
            {
                result.Add("No hunt records discovered this session.");
                result.Add("");
            }
            
            return result;
        }
        
        private static List<PredatorDeathLocation> GetUndiscoveredCardsInZone(GamePlayer player)
        {
            return _deathLocations
                .Where(loc => loc.ZoneID == player.CurrentZone.ID) // Same zone only
                .Where(loc => !IsCardDiscoveredByPlayer(player, loc)) // Not discovered yet
                .ToList();
        }
        
        private static List<DiscoveredCard> GetRecentlyDiscoveredCards(GamePlayer player)
        {
            string playerKey = $"{player.Name}_{player.Realm}";
            if (!_sessionDiscoveries.ContainsKey(playerKey))
                return new List<DiscoveredCard>();
                
            return _sessionDiscoveries[playerKey]
                .OrderByDescending(card => card.DiscoveryTime) // Most recent first
                .Take(5)
                .ToList();
        }
        
        private static bool IsCardDiscoveredByPlayer(GamePlayer player, PredatorDeathLocation location)
        {
            // Check if the orb NPC has marked this player as discovered
            if (location.OrbNPC != null)
            {
                return location.OrbNPC.HasPlayerDiscovered(player);
            }
            return false;
        }
        
        public static void RecordCardDiscovery(GamePlayer player, PredatorDeathLocation location)
        {
            string playerKey = $"{player.Name}_{player.Realm}";
            
            if (!_sessionDiscoveries.ContainsKey(playerKey))
            {
                _sessionDiscoveries[playerKey] = new List<DiscoveredCard>();
            }
            
            var discoveredCard = new DiscoveredCard
            {
                HunterName = location.HunterName,
                HunterTitle = location.HunterTitle,
                VictimName = location.VictimName,
                Message = location.Message,
                DiscoveryTime = GameLoop.GameLoopTime,
                OriginalCreationTime = location.CreatedTime
            };
            
            _sessionDiscoveries[playerKey].Add(discoveredCard);
            
            // Keep only the most recent 10 discoveries to prevent memory bloat
            if (_sessionDiscoveries[playerKey].Count > 10)
            {
                _sessionDiscoveries[playerKey] = _sessionDiscoveries[playerKey]
                    .OrderByDescending(card => card.DiscoveryTime)
                    .Take(10)
                    .ToList();
            }
        }

        /// <summary>
        /// Validate that this was a legitimate 1v1 fight between predator and prey
        /// Allows pets and NPCs, but rejects if other players were involved
        /// </summary>
        private static bool IsValid1v1Fight(GamePlayer predator, GamePlayer prey)
        {
            var involvedPlayers = new HashSet<string>();

            // Check all damage dealers on the prey
            if (prey.XPGainers != null)
            {
                foreach (var attacker in prey.XPGainers.Keys)
                {
                    if (attacker is GamePlayer player)
                    {
                        involvedPlayers.Add(player.Name);
                    }
                }
            }

            // Check all damage dealers on the predator
            if (predator.XPGainers != null)
            {
                foreach (var attacker in predator.XPGainers.Keys)
                {
                    if (attacker is GamePlayer player)
                    {
                        involvedPlayers.Add(player.Name);
                    }
                }
            }

            // Valid 1v1 means exactly 2 players involved: predator and prey
            // (Pets and NPCs are ignored as they don't count as GamePlayer)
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

            if (predatorWon)
            {
                // Check if this is first valid kill (before incrementing)
                bool predatorFirstKill = (predatorRep.TotalKills == 0);
                bool preyFirstKill = (preyRep.TotalKills == 0);

                // Predator successful hunt
                predatorRep.SuccessfulHunts++;

                var previousRank = predatorRep.GetCurrentRank();

                if (isValid1v1)
                {
                    predatorRep.TotalKills++; // Only increment for valid 1v1
                    predatorRep.KillStreak++;
                    predatorRep.BestStreak = Math.Max(predatorRep.BestStreak, predatorRep.KillStreak);

                    // Track cycle stats for supplemental cycle rewards
                    var predatorCycleStats = GetOrCreateCycleStats(predator);
                    predatorCycleStats.KillsThisCycle++; // Win counts toward top hunter pool
                    predatorCycleStats.ValidParticipationsThisCycle++; // Win counts toward base participation

                    var preyCycleStatsLoss = GetOrCreateCycleStats(prey);
                    preyCycleStatsLoss.ValidParticipationsThisCycle++; // Loss still counts toward base participation
                }
                else
                {
                    // ABUSE DETECTION: Predator won but it wasn't a fair 1v1
                    // Track this as potential ganking/abuse by the predator
                    TrackSuspiciousKill(predator, prey);
                }

                var newRank = predatorRep.GetCurrentRank();
                bool rankedUp = newRank > previousRank;

                // Prey defensive loss - reset kill streak
                if (isValid1v1)
                {
                    preyRep.TotalDeaths++;
                }
                preyRep.KillStreak = 0;

                // Grant titles for first-time participation (only on valid 1v1)
                if (predatorFirstKill && isValid1v1 && predator is BTPlayer btPredator)
                {
                    var predatorTitle = new DOL.GS.PlayerTitles.PredatorTitle();
                    btPredator.AddTitle(predatorTitle);
                    btPredator.Out.SendMessage(
                        $"You have unlocked the Predator title: {predatorRep.GetRankTitle()}!",
                        eChatType.CT_ScreenCenterSmaller,
                        eChatLoc.CL_SystemWindow);
                }
                else if (rankedUp && predator is BTPlayer btPredatorRankUp)
                {
                    btPredatorRankUp.Out.SendMessage(
                        $"You have advanced to rank {(int)newRank}: {predatorRep.GetRankTitle()}!",
                        eChatType.CT_ScreenCenterSmaller,
                        eChatLoc.CL_SystemWindow);
                    log.Info($"[PREDATOR] {predator.Name} advanced to rank {(int)newRank}: {predatorRep.GetRankTitle()}");
                }

                log.Info($"[PREDATOR] Reputation updated: {predator.Name} successful hunt (Total: {predatorRep.TotalKills}, Rank: {predatorRep.GetCurrentRank()}, Streak: {predatorRep.KillStreak}, Valid1v1: {isValid1v1})");
            }
            else
            {
                // Check if this is prey's first participation (before incrementing)
                bool preyFirstParticipation = (preyRep.TotalKills == 0 && preyRep.TotalDeaths == 0);
                bool predatorFirstParticipation = (predatorRep.TotalKills == 0 && predatorRep.TotalDeaths == 0);

                var previousRank = preyRep.GetCurrentRank();

                // Prey defensive victory
                if (isValid1v1)
                {
                    preyRep.TotalKills++; // Only increment for valid 1v1
                    preyRep.KillStreak++;
                    preyRep.BestStreak = Math.Max(preyRep.BestStreak, preyRep.KillStreak);

                    // Track cycle stats for supplemental cycle rewards
                    var preyCycleStats = GetOrCreateCycleStats(prey);
                    preyCycleStats.KillsThisCycle++; // Win counts toward top hunter pool
                    preyCycleStats.ValidParticipationsThisCycle++; // Win counts toward base participation

                    var predatorCycleStatsLoss = GetOrCreateCycleStats(predator);
                    predatorCycleStatsLoss.ValidParticipationsThisCycle++; // Loss still counts toward base participation
                }
                else
                {
                    // ABUSE DETECTION: Prey won but it wasn't a fair 1v1
                    // Track this as potential ganking/abuse by the prey
                    TrackSuspiciousKill(prey, predator);
                }

                var newRank = preyRep.GetCurrentRank();
                bool rankedUp = newRank > previousRank;

                // Predator hunt failure - reset kill streak
                if (isValid1v1)
                {
                    predatorRep.TotalDeaths++;
                }
                predatorRep.KillStreak = 0;

                // Grant titles for first-time participation (only on valid 1v1)
                if (preyFirstParticipation && isValid1v1 && prey is BTPlayer btPrey)
                {
                    var preyTitle = new DOL.GS.PlayerTitles.PredatorTitle();
                    btPrey.AddTitle(preyTitle);
                    btPrey.Out.SendMessage(
                        $"You have unlocked the Predator title: {preyRep.GetRankTitle()}!",
                        eChatType.CT_ScreenCenterSmaller,
                        eChatLoc.CL_SystemWindow);
                }
                else if (rankedUp && prey is BTPlayer btPreyRankUp)
                {
                    btPreyRankUp.Out.SendMessage(
                        $"You have advanced to rank {(int)newRank}: {preyRep.GetRankTitle()}!",
                        eChatType.CT_ScreenCenterSmaller,
                        eChatLoc.CL_SystemWindow);
                    log.Info($"[PREDATOR] {prey.Name} advanced to rank {(int)newRank}: {preyRep.GetRankTitle()}");
                }

                log.Info($"[PREDATOR] Reputation updated: {prey.Name} defensive victory (Total: {preyRep.TotalKills}, Rank: {preyRep.GetCurrentRank()}, Streak: {preyRep.KillStreak}, Valid1v1: {isValid1v1})");
            }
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

        public static IList<string> GetReputationStatus(GamePlayer player)
        {
            var result = new List<string>();

            // Permission check for non-admin players
            if (!PlayerIsActive(player) && !IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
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

        public static bool SelectCallingCardTemplate(GamePlayer player, int templateNumber)
        {
            // Permission check for non-admin players
            if (!PlayerIsActive(player) && !IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
            {
                return false;
            }

            var reputation = GetOrCreateReputation(player);
            var unlockedCards = reputation.GetUnlockedCallingCards();

            if (templateNumber < 1 || templateNumber > unlockedCards.Count)
                return false;

            reputation.SelectedCallingCard = unlockedCards[templateNumber - 1];
            log.Info($"[PREDATOR] {player.Name} selected template #{templateNumber}: '{reputation.SelectedCallingCard}'");
            return true;
        }
        
        public static IList<string> GetCallingCardOptions(GamePlayer player)
        {
            var result = new List<string>();

            // Permission check for non-admin players
            if (!PlayerIsActive(player) && !IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
            {
                result.Add("You must be participating in the hunt to manage calling card messages.");
                return result;
            }

            var reputation = GetOrCreateReputation(player);
            var unlockedCards = reputation.GetUnlockedCallingCards();

            result.Add("AVAILABLE CALLING CARD MESSAGES:");
            result.Add("");
            result.Add("Use '/predator message #<number>' to select your calling card:");
            result.Add("");

            for (int i = 0; i < unlockedCards.Count; i++)
            {
                string prefix = reputation.SelectedCallingCard == unlockedCards[i] ? "*" : " ";
                result.Add($"{prefix}{i + 1}. \"{unlockedCards[i]}\"");
            }

            result.Add("");
            result.Add($"Current message: \"{reputation.SelectedCallingCard ?? "Not set"}\"");

            return result;
        }

                // ============= MISSING HELPER METHODS =============
        // Duplicate helper methods removed - these are already defined above

        // Duplicate methods removed - these are already defined above

        // ============= DEATH LOCATION SYSTEM =============
        
        // Death locations are automatically discovered via proximity when players approach the orb objects
        // No manual tracking or complex discovery systems needed
        
        public static TestCardResults CreateTestDeathLocations(GamePlayer admin, int count)
        {
            var testHunterNames = new[]
            {
                "Grimfang", "Shadowclaw", "Bloodhound", "Nightstalker", "Ironwolf", "Darkbane", 
                "Swiftarrow", "Bonecrusher", "Ravenclaw", "Thornspike", "Stormhunter", "Frostbite"
            };
            
            var testVictimNames = new[]
            {
                "Lightbringer", "Goldenshield", "Starweaver", "Moonwhisper", "Brightblade", "Sunfire",
                "Crystalheart", "Silverwing", "Dawnbreaker", "Rosepetal", "Angelsong", "Peacekeeper"
            };
            
            var testRealms = new[] { eRealm.Albion, eRealm.Hibernia, eRealm.Midgard };
            var testTitles = new[] 
            { 
                "Novice Hunter", "Proven Hunter", "Experienced Tracker", "Skilled Hunter", 
                "Veteran Stalker", "Master Hunter", "Apex Predator" 
            };
            
            var testMessages = new[]
            {
                "Another one falls to the hunt.",
                "The wild claims another soul.",
                "Nature's justice is swift and merciless.",
                "Honor in the kill, respect in the chase.",
                "The hunt never ends.",
                "Your realm shall know my name.",
                "May you find peace in defeat.",
                "Skill over luck, always.",
                "The strong survive, the weak perish."
            };
            
            int cardsCreated = 0;
            string exampleCard = null;
            var adminLocation = new Point3D(admin.X, admin.Y, admin.Z);
            
            // Get NPCs within the specified distance range (2000-9000 units) in the same zone
            var suitableNPCs = admin.GetNPCsInRadius(9000)
                .Where(npc => npc.CurrentZone.ID == admin.CurrentZone.ID) // Must be in same zone as admin
                .Where(npc => npc.IsAlive && !npc.InCombat)
                .Where(npc => npc.Brain is not DOL.AI.Brain.IControlledBrain) // Exclude pets
                .Where(npc => admin.GetDistanceTo(npc) >= 2000) // Must be at least 2000 units away
                .Where(npc => admin.GetDistanceTo(npc) <= 9000) // Must be no more than 9000 units away
                .OrderBy(_ => Util.Random(1000)) // Randomize the selection
                .Take(count * 3) // Get more than needed in case some locations are problematic
                .ToList();
            
            if (!suitableNPCs.Any())
            {
                log.Info($"[PREDATOR] No suitable NPCs found in range 2000-9000 units from {admin.Name}, using fallback positioning");
                // Fallback: create cards at random positions within the specified range
                for (int i = 0; i < count; i++)
                {
                    CreateTestCardAtRandomLocation(adminLocation, i);
                }
            }
            else
            {
                log.Info($"[PREDATOR] Found {suitableNPCs.Count} suitable NPC locations for calling card placement (range: 2000-9000 units)");
                
                for (int i = 0; i < count && i < suitableNPCs.Count; i++)
                {
                    var npc = suitableNPCs[i];
                    var npcLocation = new Point3D(npc.X, npc.Y, npc.Z);
                    var distance = admin.GetDistanceTo(npcLocation);
                    
                    log.Info($"[PREDATOR] Using NPC location at {distance:N0} units from admin for test card #{i + 1}");
                    CreateTestCardAtLocation(npcLocation, i);
                }
            }
            
            // Local helper method to create cards at NPC locations
            void CreateTestCardAtLocation(Point3D npcLocation, int index)
            {
                // Random data
                var hunterName = testHunterNames[Util.Random(testHunterNames.Length-1)];
                var victimName = testVictimNames[Util.Random(testVictimNames.Length-1)];
                var hunterRealm = testRealms[Util.Random(testRealms.Length-1)];
                var victimRealm = testRealms[Util.Random(testRealms.Length-1)];
                var message = testMessages[Util.Random(testMessages.Length-1)];
                var title = testTitles[Util.Random(testTitles.Length-1)];
                var rank = Util.Random(1, 10); // Random rank between 1-10 for test data

                // Create the test death location with random age (0-30 minutes ago)
                var deathLocation = new PredatorDeathLocation(hunterName, hunterRealm, victimName, victimRealm,
                                          message, npcLocation, admin.CurrentZone.ID, admin.CurrentRegionID, title, rank);
                
                // Make some locations appear older for testing
                deathLocation.CreatedTime = GameLoop.GameLoopTime - Util.Random(0, 30 * 60 * 1000); // 0-30 minutes ago
                
                _deathLocations.Add(deathLocation);
                deathLocation.SpawnDecorativeObjects();
                cardsCreated++;
                
                // Store first card as example
                if (exampleCard == null)
                {
                    var distance = admin.GetDistanceTo(npcLocation);
                    exampleCard = $"{title} {hunterName} claimed {victimName} ({distance:N0}u away)";
                }
                
                var distanceFromAdmin = admin.GetDistanceTo(npcLocation);
                log.Info($"[PREDATOR] Test calling card created by {admin.Name}: {hunterName} -> {victimName} at distance {distanceFromAdmin:N0} from admin");
            }
            
            // Fallback method for random positioning when no suitable NPCs are found
            void CreateTestCardAtRandomLocation(Point3D adminPos, int index)
            {
                // Generate random position within 2000-9000 unit range
                var angle = Util.Random(0, 360) * Math.PI / 180; // Random angle in radians
                var distance = Util.Random(2000, 9000); // Random distance within range
                
                var cardLocation = new Point3D(
                    adminPos.X + (int)(Math.Cos(angle) * distance),
                    adminPos.Y + (int)(Math.Sin(angle) * distance),
                    adminPos.Z
                );
                
                // Random data
                var hunterName = testHunterNames[Util.Random(testHunterNames.Length-1)];
                var victimName = testVictimNames[Util.Random(testVictimNames.Length-1)];
                var hunterRealm = testRealms[Util.Random(testRealms.Length-1)];
                var victimRealm = testRealms[Util.Random(testRealms.Length-1)];
                var message = testMessages[Util.Random(testMessages.Length-1)];
                var title = testTitles[Util.Random(testTitles.Length-1)];
                var rank = Util.Random(1, 10); // Random rank between 1-10 for test data

                // Create the test death location with random age (0-30 minutes ago)
                var deathLocation = new PredatorDeathLocation(hunterName, hunterRealm, victimName, victimRealm,
                                          message, cardLocation, admin.CurrentZone.ID, admin.CurrentRegionID, title, rank);
                
                // Make some locations appear older for testing
                deathLocation.CreatedTime = GameLoop.GameLoopTime - Util.Random(0, 30 * 60 * 1000); // 0-30 minutes ago
                
                _deathLocations.Add(deathLocation);
                deathLocation.SpawnDecorativeObjects();
                cardsCreated++;

                // Store first card as example if needed
                if (exampleCard == null)
                {
                    var distanceTo = admin.GetDistanceTo(cardLocation);
                    exampleCard = $"{title} {hunterName} claimed {victimName} ({distanceTo:N0}u away)";
                }

                // Log each test card creation
                log.Info($"[PREDATOR] Test calling card created at random location: {hunterName} ({hunterRealm}) -> {victimName} ({victimRealm}) at distance {admin.GetDistanceTo(cardLocation):N0}");
            }
            
            // No longer needed - death locations handle their own visibility automatically
            
            return new TestCardResults
            {
                CardsCreated = cardsCreated,
                ExampleCard = exampleCard
            };
        }

        // ============= ABUSE DETECTION & TRACKING SYSTEM =============

        /// <summary>
        /// Get current Unix timestamp (seconds since epoch)
        /// </summary>
        private static long GetCurrentUnixTimestamp()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        /// <summary>
        /// Track a suspicious kill (non-1v1) and analyze for ganking patterns
        /// </summary>
        private static void TrackSuspiciousKill(GamePlayer killer, GamePlayer victim)
        {
            try
            {
                // Gather all accounts involved in the kill
                var friendlyAccounts = new List<string>();
                var enemyAccounts = new List<string>();

                // Analyze killer's side (their allies who damaged the victim)
                if (victim.XPGainers != null)
                {
                    foreach (var attacker in victim.XPGainers.Keys)
                    {
                        if (attacker is GamePlayer player && player.Realm == killer.Realm)
                        {
                            // Track account name for accomplice tracking
                            string accountName = player.Client?.Account?.Name;
                            if (!string.IsNullOrEmpty(accountName))
                            {
                                friendlyAccounts.Add(accountName);
                            }
                        }
                    }
                }

                // Analyze victim's side (their allies who damaged the killer)
                if (killer.XPGainers != null)
                {
                    foreach (var attacker in killer.XPGainers.Keys)
                    {
                        if (attacker is GamePlayer player && player.Realm == victim.Realm)
                        {
                            string accountName = player.Client?.Account?.Name;
                            if (!string.IsNullOrEmpty(accountName))
                            {
                                enemyAccounts.Add(accountName);
                            }
                        }
                    }
                }

                int friendlyCount = friendlyAccounts.Count;
                int enemyCount = enemyAccounts.Count;
                int outnumberRatio = friendlyCount - enemyCount;

                // Only track if the killer's side outnumbered the victim's side
                if (outnumberRatio <= 0)
                {
                    log.Debug($"[PREDATOR-ABUSE] {killer.Name} kill on {victim.Name} not tracked - victim had equal/more allies ({friendlyCount} vs {enemyCount})");
                    return;
                }

                // Log the suspicious kill to database (with account names for better tracking)
                var killRecord = new DbPredatorKillParticipation
                {
                    PredatorName = killer.Name,
                    PredatorRealm = (int)killer.Realm,
                    PreyName = victim.Name,
                    PreyRealm = (int)victim.Realm,
                    KillTimestamp = GetCurrentUnixTimestamp(),
                    FriendlyParticipants = string.Join(",", friendlyAccounts),
                    FriendlyCount = friendlyCount,
                    EnemyParticipants = string.Join(",", enemyAccounts),
                    EnemyCount = enemyCount,
                    OutnumberRatio = outnumberRatio,
                    ZoneID = victim.CurrentZone?.ID ?? 0,
                    RegionID = victim.CurrentRegionID,
                    PositionX = victim.X,
                    PositionY = victim.Y,
                    PositionZ = victim.Z,
                    Notes = $"{friendlyCount}v{enemyCount} - Outnumbered by {outnumberRatio}"
                };

                GameServer.Database.AddObject(killRecord);

                log.Info($"[PREDATOR-ABUSE] Suspicious kill logged: {killer.Name} ({friendlyCount}) vs {victim.Name} ({enemyCount}) - Ratio: +{outnumberRatio}");
                log.Info($"[PREDATOR-ABUSE] Participants - Friendly Accounts: [{string.Join(", ", friendlyAccounts)}] vs Enemy Accounts: [{string.Join(", ", enemyAccounts)}]");

                // Update abuse record for the killer (pass accomplice account names)
                UpdateAbuseRecord(killer, friendlyAccounts, outnumberRatio);
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error tracking suspicious kill: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Update abuse record for a player and check for escalating violations
        /// </summary>
        private static void UpdateAbuseRecord(GamePlayer player, List<string> accomplices, int outnumberRatio)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot track abuse for {player.Name} - account name is null or empty");
                    return;
                }

                // Load or create abuse record (account-level tracking)
                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbPredatorAbuseRecord
                    {
                        AccountName = accountName,
                        PlayerRealm = (int)player.Realm
                    };
                    GameServer.Database.AddObject(abuseRecord);
                }

                // Update violation counts
                abuseRecord.TotalViolations++;
                abuseRecord.LastViolationTime = GetCurrentUnixTimestamp();

                if (outnumberRatio >= 2)
                    abuseRecord.SevereViolations++; // 3v1 or worse

                if (outnumberRatio >= 3)
                    abuseRecord.ExtremeViolations++; // 4v1 or worse

                // Track accomplice accounts (remove the player's own account from the list)
                var actualAccomplices = accomplices.Where(acct => acct != accountName).ToList();
                if (actualAccomplices.Any())
                {
                    UpdateAccompliceTracking(abuseRecord, actualAccomplices);
                }

                GameServer.Database.SaveObject(abuseRecord);

                // Check thresholds and issue warnings/disqualifications
                CheckAbuseThresholds(player, abuseRecord);

                log.Info($"[PREDATOR-ABUSE] Updated abuse record for account '{accountName}' (character: {player.Name}): Total={abuseRecord.TotalViolations}, Severe={abuseRecord.SevereViolations}, Extreme={abuseRecord.ExtremeViolations}");
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error updating abuse record: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Update the list of frequent accomplice accounts for pattern detection
        /// </summary>
        private static void UpdateAccompliceTracking(DbPredatorAbuseRecord record, List<string> newAccomplices)
        {
            // Parse existing accomplices (format: "accountname1:count,accountname2:count")
            var accompliceDict = new Dictionary<string, int>();

            if (!string.IsNullOrEmpty(record.FrequentAccomplices))
            {
                var pairs = record.FrequentAccomplices.Split(',');
                foreach (var pair in pairs)
                {
                    var parts = pair.Split(':');
                    if (parts.Length == 2 && int.TryParse(parts[1], out int count))
                    {
                        accompliceDict[parts[0]] = count;
                    }
                }
            }

            // Add new accomplices
            foreach (var accomplice in newAccomplices)
            {
                if (accompliceDict.ContainsKey(accomplice))
                    accompliceDict[accomplice]++;
                else
                    accompliceDict[accomplice] = 1;
            }

            // Sort by frequency and keep top 20
            var topAccomplices = accompliceDict
                .OrderByDescending(kvp => kvp.Value)
                .Take(20)
                .Select(kvp => $"{kvp.Key}:{kvp.Value}");

            record.FrequentAccomplices = string.Join(",", topAccomplices);
            record.UniqueAccompliceCount = accompliceDict.Count;
        }

        /// <summary>
        /// Check abuse thresholds and take action (warnings, disqualification, bans)
        /// </summary>
        private static void CheckAbuseThresholds(GamePlayer player, DbPredatorAbuseRecord record)
        {
            // Check if player is already banned
            if (record.IsBanned)
            {
                // Check if ban has expired (temp ban)
                if (record.BanExpiryTime > 0 && GetCurrentUnixTimestamp() >= record.BanExpiryTime)
                {
                    record.IsBanned = false;
                    record.BanExpiryTime = 0;
                    GameServer.Database.SaveObject(record);
                    log.Info($"[PREDATOR-ABUSE] Ban expired for {player.Name} - violations reset to monitoring");
                }
                else
                {
                    // Still banned - disqualify them
                    DisqualifyPlayerForAbuse(player, "You are banned from the predator system for repeated abuse.");
                    return;
                }
            }

            // Threshold 1: First warning at 3 violations
            if (record.TotalViolations >= 3 && record.WarningCount == 0)
            {
                record.WarningCount++;
                GameServer.Database.SaveObject(record);

                player.Out.SendMessage(
                    "WARNING: You have been detected ganking prey with allies. The predator system is for solo 1v1 combat only. " +
                    "Continued abuse will result in disqualification and bans.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);

                log.Warn($"[PREDATOR-ABUSE] First warning issued to {player.Name} (Violations: {record.TotalViolations})");
            }

            // Threshold 2: Second warning at 5 violations
            else if (record.TotalViolations >= 5 && record.WarningCount == 1)
            {
                record.WarningCount++;
                GameServer.Database.SaveObject(record);

                player.Out.SendMessage(
                    "FINAL WARNING: You have been repeatedly detected abusing the predator system by ganking with allies. " +
                    "Next violation will result in automatic disqualification and temporary ban.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);

                log.Warn($"[PREDATOR-ABUSE] Final warning issued to {player.Name} (Violations: {record.TotalViolations})");
            }

            // Threshold 3: Auto-disqualify at 7 violations (1 day temp ban)
            else if (record.TotalViolations >= 7 && record.AutoDisqualifyCount == 0)
            {
                record.AutoDisqualifyCount++;
                record.IsBanned = true;
                record.BanExpiryTime = GetCurrentUnixTimestamp() + (24 * 60 * 60); // 1 day ban (in seconds)
                GameServer.Database.SaveObject(record);

                DisqualifyPlayerForAbuse(player,
                    "You have been disqualified and temporarily banned (24 hours) from the predator system for repeated ganking abuse.");

                log.Warn($"[PREDATOR-ABUSE] Auto-disqualified {player.Name} with 1-day ban (Violations: {record.TotalViolations})");
            }

            // Threshold 4: Extreme violations - immediate 3 day ban
            else if (record.ExtremeViolations >= 3 && record.AutoDisqualifyCount <= 1)
            {
                record.AutoDisqualifyCount++;
                record.IsBanned = true;
                record.BanExpiryTime = GetCurrentUnixTimestamp() + (3 * 24 * 60 * 60); // 3 day ban (in seconds)
                GameServer.Database.SaveObject(record);

                DisqualifyPlayerForAbuse(player,
                    "You have been disqualified and banned (3 days) from the predator system for extreme ganking abuse (4v1 or worse).");

                log.Warn($"[PREDATOR-ABUSE] Auto-disqualified {player.Name} with 3-day ban for extreme abuse (Extreme Violations: {record.ExtremeViolations})");
            }

            // Threshold 5: Repeat offender - permanent ban
            else if (record.TotalViolations >= 15 || record.AutoDisqualifyCount >= 3)
            {
                record.IsBanned = true;
                record.BanExpiryTime = 0; // Permanent ban
                GameServer.Database.SaveObject(record);

                DisqualifyPlayerForAbuse(player,
                    "You have been permanently banned from the predator system for persistent abuse. Contact an administrator to appeal.");

                log.Error($"[PREDATOR-ABUSE] PERMANENT BAN issued to {player.Name} (Violations: {record.TotalViolations}, Auto-DQs: {record.AutoDisqualifyCount})");
            }
        }

        /// <summary>
        /// Disqualify a player for abuse and remove them from the predator system
        /// </summary>
        private static void DisqualifyPlayerForAbuse(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // Remove from predator system
            CleanupAndDisqualifyPlayer(player, null);
            RemovePlayer(player);

            log.Warn($"[PREDATOR-ABUSE] {player.Name} disqualified and removed from predator system for abuse");
        }

        /// <summary>
        /// Check if a player is banned from the predator system
        /// Returns true if banned, false if allowed to participate
        /// </summary>
        public static bool IsPlayerBannedFromPredator(GamePlayer player, out string banReason)
        {
            banReason = null;

            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot check ban status for {player.Name} - account name is null or empty");
                    return false; // Allow them to play if we can't verify - safer than blocking legitimate players
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                    return false;

                if (!abuseRecord.IsBanned)
                    return false;

                // Check if temp ban expired
                if (abuseRecord.BanExpiryTime > 0 && GetCurrentUnixTimestamp() >= abuseRecord.BanExpiryTime)
                {
                    abuseRecord.IsBanned = false;
                    abuseRecord.BanExpiryTime = 0;
                    GameServer.Database.SaveObject(abuseRecord);
                    log.Info($"[PREDATOR-ABUSE] Temp ban expired for account '{accountName}' (character: {player.Name})");
                    return false;
                }

                // Still banned
                if (abuseRecord.BanExpiryTime == 0)
                {
                    banReason = "Your account is permanently banned from the predator system for repeated abuse.";
                }
                else
                {
                    var timeRemaining = TimeSpan.FromSeconds(abuseRecord.BanExpiryTime - GetCurrentUnixTimestamp());
                    banReason = $"Your account is temporarily banned from the predator system. Ban expires in {timeRemaining.Hours}h {timeRemaining.Minutes}m.";
                }

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error checking ban status for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Get abuse statistics for a player (admin command)
        /// </summary>
        public static IList<string> GetAbuseStatistics(GamePlayer player)
        {
            var result = new List<string>();

            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    result.Add($"Cannot retrieve abuse statistics - account name is unavailable.");
                    return result;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    result.Add($"No abuse record found for account '{accountName}'.");
                    return result;
                }

                result.Add($"ABUSE RECORD FOR ACCOUNT: {accountName}");
                result.Add($"Character: {player.Name} ({PredatorService.GetRealmDisplayName(player.Realm)})");
                result.Add("");
                result.Add($"Total Violations: {abuseRecord.TotalViolations}");
                result.Add($"Severe Violations (3+v1): {abuseRecord.SevereViolations}");
                result.Add($"Extreme Violations (4+v1): {abuseRecord.ExtremeViolations}");
                result.Add("");
                result.Add($"Warnings Issued: {abuseRecord.WarningCount}");
                result.Add($"Auto-Disqualifications: {abuseRecord.AutoDisqualifyCount}");
                result.Add("");

                if (abuseRecord.IsBanned)
                {
                    if (abuseRecord.BanExpiryTime == 0)
                    {
                        result.Add("Status: PERMANENTLY BANNED");
                    }
                    else
                    {
                        var timeRemaining = TimeSpan.FromSeconds(abuseRecord.BanExpiryTime - GetCurrentUnixTimestamp());
                        result.Add($"Status: TEMP BANNED ({timeRemaining.Hours}h {timeRemaining.Minutes}m remaining)");
                    }
                }
                else
                {
                    result.Add("Status: Active (No current ban)");
                }

                result.Add("");
                result.Add($"Unique Accomplices: {abuseRecord.UniqueAccompliceCount}");

                if (!string.IsNullOrEmpty(abuseRecord.FrequentAccomplices))
                {
                    result.Add("Frequent Accomplices:");
                    var pairs = abuseRecord.FrequentAccomplices.Split(',').Take(10);
                    foreach (var pair in pairs)
                    {
                        var parts = pair.Split(':');
                        if (parts.Length == 2)
                        {
                            result.Add($"  {parts[0]}: {parts[1]} times");
                        }
                    }
                }

                if (abuseRecord.LastViolationTime > 0)
                {
                    var timeSince = TimeSpan.FromSeconds(GetCurrentUnixTimestamp() - abuseRecord.LastViolationTime);
                    result.Add("");
                    result.Add($"Last Violation: {timeSince.Days}d {timeSince.Hours}h {timeSince.Minutes}m ago");
                }

                if (!string.IsNullOrEmpty(abuseRecord.AdminNotes))
                {
                    result.Add("");
                    result.Add($"Admin Notes: {abuseRecord.AdminNotes}");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error getting abuse statistics: {ex.Message}", ex);
                result.Add("Error retrieving abuse statistics.");
            }

            return result;
        }

        /// <summary>
        /// Get recent suspicious kills (admin command)
        /// </summary>
        public static IList<string> GetRecentSuspiciousKills(int limit = 20)
        {
            var result = new List<string>();

            try
            {
                var sevenDaysAgo = GetCurrentUnixTimestamp() - (7 * 24 * 60 * 60); // 7 days in seconds
                var recentKills = GameServer.Database.SelectObjects<DbPredatorKillParticipation>(
                    DB.Column("KillTimestamp").IsGreaterThan(sevenDaysAgo))
                    .OrderByDescending(k => k.KillTimestamp)
                    .Take(limit)
                    .ToList();

                result.Add($"RECENT SUSPICIOUS KILLS (Last 7 days, showing {Math.Min(limit, recentKills.Count)})");
                result.Add("");

                foreach (var kill in recentKills)
                {
                    var timeAgo = TimeSpan.FromSeconds(GetCurrentUnixTimestamp() - kill.KillTimestamp);
                    var timeDesc = timeAgo.TotalDays >= 1
                        ? $"{timeAgo.Days}d {timeAgo.Hours}h ago"
                        : $"{timeAgo.Hours}h {timeAgo.Minutes}m ago";

                    result.Add($"[{timeDesc}] {kill.PredatorName} ({kill.FriendlyCount}) vs {kill.PreyName} ({kill.EnemyCount}) - Ratio: +{kill.OutnumberRatio}");
                    result.Add($"  Allies: [{kill.FriendlyParticipants}]");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error getting recent suspicious kills: {ex.Message}", ex);
                result.Add("Error retrieving suspicious kills.");
            }

            return result;
        }

        // ============= GM MANUAL INTERVENTION METHODS =============

        /// <summary>
        /// Manually ban a player from the predator system (GM command)
        /// </summary>
        /// <param name="player">Player to ban</param>
        /// <param name="hours">Duration in hours (0 = permanent)</param>
        /// <param name="adminName">Name of admin issuing the ban</param>
        /// <returns>True if ban was successful</returns>
        public static bool ManualBanPlayer(GamePlayer player, int hours, string adminName)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot ban {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbPredatorAbuseRecord
                    {
                        AccountName = accountName,
                        PlayerRealm = (int)player.Realm
                    };
                    GameServer.Database.AddObject(abuseRecord);
                }

                abuseRecord.IsBanned = true;
                abuseRecord.BanExpiryTime = hours == 0 ? 0 : GetCurrentUnixTimestamp() + (hours * 60 * 60);
                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string noteText = hours == 0
                    ? $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Permanently banned by {adminName} (Character: {player.Name})"
                    : $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Banned for {hours} hours by {adminName} (Character: {player.Name})";

                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = noteText;
                else
                    abuseRecord.AdminNotes += "\n" + noteText;

                GameServer.Database.SaveObject(abuseRecord);

                // Remove from predator system if currently active
                if (PlayerIsActive(player) || IsPlayerQueued(player))
                {
                    RemovePlayer(player);
                }

                log.Warn($"[PREDATOR-ABUSE] GM {adminName} manually banned account '{accountName}' (character: {player.Name}) for {(hours == 0 ? "permanent" : $"{hours} hours")}");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error manually banning player {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Manually unban a player from the predator system (GM command)
        /// </summary>
        /// <param name="player">Player to unban</param>
        /// <param name="adminName">Name of admin lifting the ban</param>
        /// <returns>True if player was unbanned</returns>
        public static bool ManualUnbanPlayer(GamePlayer player, string adminName)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot unban {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null || !abuseRecord.IsBanned)
                    return false;

                abuseRecord.IsBanned = false;
                abuseRecord.BanExpiryTime = 0;
                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string noteText = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Ban lifted by {adminName} (Character: {player.Name})";
                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = noteText;
                else
                    abuseRecord.AdminNotes += "\n" + noteText;

                GameServer.Database.SaveObject(abuseRecord);

                log.Info($"[PREDATOR-ABUSE] GM {adminName} manually unbanned account '{accountName}' (character: {player.Name})");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error manually unbanning player {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Clear all violations for a player (GM command)
        /// </summary>
        /// <param name="player">Player whose violations to clear</param>
        /// <param name="adminName">Name of admin clearing violations</param>
        /// <returns>True if violations were cleared</returns>
        public static bool ClearViolations(GamePlayer player, string adminName)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot clear violations for {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                    return false;

                // Store old values for logging
                int oldTotal = abuseRecord.TotalViolations;
                int oldSevere = abuseRecord.SevereViolations;
                int oldExtreme = abuseRecord.ExtremeViolations;

                // Clear violation counts but keep accomplice data for reference
                abuseRecord.TotalViolations = 0;
                abuseRecord.SevereViolations = 0;
                abuseRecord.ExtremeViolations = 0;
                abuseRecord.WarningCount = 0;
                abuseRecord.AutoDisqualifyCount = 0;
                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string noteText = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Violations cleared by {adminName} (was {oldTotal} total, {oldSevere} severe, {oldExtreme} extreme) (Character: {player.Name})";
                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = noteText;
                else
                    abuseRecord.AdminNotes += "\n" + noteText;

                GameServer.Database.SaveObject(abuseRecord);

                log.Info($"[PREDATOR-ABUSE] GM {adminName} cleared violations for account '{accountName}' (character: {player.Name}) (Total: {oldTotal}, Severe: {oldSevere}, Extreme: {oldExtreme})");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error clearing violations for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Add an admin note to a player's abuse record (GM command)
        /// </summary>
        /// <param name="player">Player to add note to</param>
        /// <param name="adminName">Name of admin adding the note</param>
        /// <param name="noteText">Note text to add</param>
        /// <returns>True if note was added</returns>
        public static bool AddAdminNote(GamePlayer player, string adminName, string noteText)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot add note for {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbPredatorAbuseRecord
                    {
                        AccountName = accountName,
                        PlayerRealm = (int)player.Realm
                    };
                    GameServer.Database.AddObject(abuseRecord);
                }

                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string formattedNote = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] {adminName}: {noteText} (Character: {player.Name})";
                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = formattedNote;
                else
                    abuseRecord.AdminNotes += "\n" + formattedNote;

                GameServer.Database.SaveObject(abuseRecord);

                log.Info($"[PREDATOR-ABUSE] GM {adminName} added note to account '{accountName}' (character: {player.Name}): {noteText}");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error adding admin note for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        // ============= BOUNDARY MARKER SYSTEM =============

        /// <summary>
        /// Creates boundary marker NPCs around the perimeter of all hunting zones across all realms.
        /// These markers are visible only to active predators and indicate the hunting zone boundaries.
        /// Markers are realm-specific and always active.
        /// </summary>
        public static void CreateBoundaryMarkers()
        {
            // Clean up any existing markers first
            DestroyBoundaryMarkers();

            int totalMarkersCreated = 0;

            // Define realm-specific boundary zones
            var realmBoundaries = new List<(eRealm realm, ushort regionID, List<(int startX, int startY, int endX, int endY, string edgeName)> edges)>
            {
                // Hibernia - Emain Macha & Breifine
                (eRealm.Hibernia, 241, new List<(int, int, int, int, string)>
                {
                    (BREIFINE_MIN_X, BREIFINE_MIN_Y, BREIFINE_MIN_X, BREIFINE_MAX_Y, "West edge of Breifine"),
                    (BREIFINE_MIN_X, BREIFINE_MAX_Y, BREIFINE_MAX_X, BREIFINE_MAX_Y, "South edge of Breifine")
                }),

                // Albion - Pennine Mountains only (Hadrian's Wall is a pocket zone, no separate markers needed)
                (eRealm.Albion, 239, new List<(int, int, int, int, string)>
                {
                    // Pennine - South and West only (East is natural wall, North connects to Hadrian)
                    (PENNINE_MIN_X, PENNINE_MAX_Y, PENNINE_MAX_X, PENNINE_MAX_Y, "South edge of Pennine"),
                    (PENNINE_MIN_X, PENNINE_MIN_Y, PENNINE_MIN_X, PENNINE_MAX_Y, "West edge of Pennine")
                }),

                // Midgard - Jamtland Mountains & Odin's Gate
                (eRealm.Midgard, 240, new List<(int, int, int, int, string)>
                {
                    // Jamtland - East and South only (North is natural wall, West connects to Odin)
                    (JAMTLAND_MAX_X, JAMTLAND_MIN_Y, JAMTLAND_MAX_X, JAMTLAND_MAX_Y, "East edge of Jamtland"),
                    (JAMTLAND_MIN_X, JAMTLAND_MAX_Y, JAMTLAND_MAX_X, JAMTLAND_MAX_Y, "South edge of Jamtland")
                })
            };

            log.Info($"[PREDATOR] Creating boundary markers for all three realms ({BOUNDARY_MARKER_COUNT} per realm)");

            // Create markers for each realm
            foreach (var (realm, regionID, edges) in realmBoundaries)
            {
                // Calculate total perimeter for this realm
                double totalPerimeter = 0;
                foreach (var edge in edges)
                {
                    double length = Math.Sqrt(Math.Pow(edge.endX - edge.startX, 2) + Math.Pow(edge.endY - edge.startY, 2));
                    totalPerimeter += length;
                }

                int markersForRealm = 0;

                // Distribute markers proportionally along each edge
                foreach (var edge in edges)
                {
                    double edgeLength = Math.Sqrt(Math.Pow(edge.endX - edge.startX, 2) + Math.Pow(edge.endY - edge.startY, 2));
                    int markersForThisEdge = Math.Max(1, (int)(BOUNDARY_MARKER_COUNT * (edgeLength / totalPerimeter)));

                    for (int i = 0; i <= markersForThisEdge; i++)
                    {
                        try
                        {
                            // Calculate position along this edge
                            double t = i / (double)markersForThisEdge;
                            int markerX = edge.startX + (int)((edge.endX - edge.startX) * t);
                            int markerY = edge.startY + (int)((edge.endY - edge.startY) * t);
                            int markerZ = 0; // Ground level

                            // Create and initialize marker with realm-specific model
                            var marker = new PredatorBoundaryMarkerNPC();
                            marker.Initialize(realm);

                            // Set position
                            marker.X = markerX;
                            marker.Y = markerY;
                            marker.Z = markerZ;
                            marker.Heading = 0;
                            marker.CurrentRegionID = regionID;

                            // Add to world
                            if (marker.AddToWorld())
                            {
                                _boundaryMarkers.Add(marker);
                                markersForRealm++;
                            }
                            else
                            {
                                log.Warn($"[PREDATOR] Failed to add {realm} boundary marker on {edge.edgeName}");
                            }
                        }
                        catch (Exception ex)
                        {
                            log.Error($"[PREDATOR] Error creating {realm} boundary marker on {edge.edgeName}: {ex.Message}", ex);
                        }
                    }
                }

                totalMarkersCreated += markersForRealm;
                log.Info($"[PREDATOR] Created {markersForRealm} boundary markers for {realm}");
            }

            log.Info($"[PREDATOR] Successfully created {totalMarkersCreated} total boundary markers across all realms");
        }

        /// <summary>
        /// Destroys all boundary marker NPCs.
        /// Called when Taskmaster despawns or when recreating markers.
        /// </summary>
        public static void DestroyBoundaryMarkers()
        {
            if (_boundaryMarkers.Count == 0)
                return;

            log.Info($"[PREDATOR] Destroying {_boundaryMarkers.Count} boundary markers");

            foreach (var marker in _boundaryMarkers.ToList())
            {
                try
                {
                    if (marker != null)
                    {
                        marker.RemoveFromWorld();
                        marker.Delete();
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"[PREDATOR] Error destroying boundary marker: {ex.Message}", ex);
                }
            }

            _boundaryMarkers.Clear();
            log.Info("[PREDATOR] All boundary markers destroyed");
        }
    }

    public class PredatorBounty
    {
        public GamePlayer Predator;
        public GamePlayer Prey;
        public int Reward;
        public eRealm PrimaryRealm => Predator.Realm;
        public long HuntStartTime { get; private set; }
        public long PreyAssignedTime { get; private set; }

        // Pause state - hunter is alive but temporarily inactive (death/respawn)
        public bool IsPaused = false;
        public long PauseStartTime = 0;
        public long LastPauseNotificationTime = 0;

        // Out-of-bounds tracking fields for tiered violation system
        public int ViolationCount = 0;
        public int TotalOutOfBoundsTime = 0; // Cumulative seconds across entire hunt session
        public long CurrentViolationStartTime = 0; // GameLoopTime when current violation began
        public OutOfBoundsSeverity CurrentSeverity = OutOfBoundsSeverity.Moderate;
        public bool InGracePeriod = false;

        // Portal zone tracking - prevents timeout when players first port into enemy frontier
        public bool HasLeftPortalZone = false; // Tracks if player has left the portal zone since hunt started

        public PredatorBounty(GamePlayer predator, GamePlayer prey)
        {
            Predator = predator;
            Prey = prey;
            Reward = Properties.PREDATOR_BASE_REWARD;
            HuntStartTime = GameLoop.GameLoopTime;
            PreyAssignedTime = prey != null ? GameLoop.GameLoopTime : 0;
        }

        public void AssignPrey(GamePlayer newPrey)
        {
            Prey = newPrey;
            PreyAssignedTime = GameLoop.GameLoopTime;
        }

        public TimeSpan GetHuntDuration()
        {
            return TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - HuntStartTime);
        }

        public TimeSpan GetPreyTrackingDuration()
        {
            if (PreyAssignedTime == 0) return TimeSpan.Zero;
            return TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - PreyAssignedTime);
        }

        public TrackingStage GetCurrentTrackingStage()
        {
            var duration = GetPreyTrackingDuration();

            if (duration.TotalMinutes < 3) return TrackingStage.Initial;
            if (duration.TotalMinutes < 10) return TrackingStage.Active;
            return TrackingStage.ClosingIn;
        }
    }

    public enum TrackingStage
    {
        Initial, // 0-3 minutes: Zone and compass only
        Active, // 3-10 minutes: Landmark tracking begins
        ClosingIn // 10+ minutes: Landmark tracking + distance qualifier
    }

    public enum OutOfBoundsSeverity
    {
        Critical,  // Instant disqualification (Darkness Falls)
        Severe,    // Short grace + timeout (keep camping)
        Moderate   // Extended grace + timeout (general out of RvR)
    }

    public class PredatorDeathLocation
    {
        public string ID { get; set; }
        public string HunterName { get; set; }
        public eRealm HunterRealm { get; set; }
        public string VictimName { get; set; }
        public eRealm VictimRealm { get; set; }
        public string Message { get; set; }
        public Point3D Location { get; set; }
        public ushort ZoneID { get; set; }
        public ushort RegionID { get; set; }
        public long CreatedTime { get; set; }
        public string HunterTitle { get; set; }
        public int HunterRank { get; set; }
        
        // Decorative objects
        public PredatorSkeletonObject SkeletonObject { get; set; }
        public PredatorOrbNPC OrbNPC { get; set; }

        public PredatorDeathLocation(string hunterName, eRealm hunterRealm, string victimName, eRealm victimRealm,
                          string message, Point3D location, ushort zoneID, ushort regionID, string hunterTitle, int hunterRank)
        {
            ID = $"{hunterName}_{victimName}_{GameLoop.GameLoopTime}_{Util.Random(1000)}";
            HunterName = hunterName;
            HunterRealm = hunterRealm;
            VictimName = victimName;
            VictimRealm = victimRealm;
            Message = message;
            Location = location;
            ZoneID = zoneID;
            RegionID = regionID;
            CreatedTime = GameLoop.GameLoopTime;
            HunterTitle = hunterTitle;
            HunterRank = hunterRank;
        }

        public bool IsExpired()
        {
            // Death locations last 2 hours
            return GameLoop.GameLoopTime - CreatedTime > 2 * 60 * 60 * 1000;
        }

        public string GetBriefSummary()
        {
            return $"{HunterTitle} ({HunterRank}) {HunterName} -> {VictimName}";
        }
        
        public string GetDisplayMessage()
        {
            var timeAgo = TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - CreatedTime);
            var timeDesc = timeAgo.TotalHours >= 1
                ? $"{timeAgo.Hours}h {timeAgo.Minutes}m ago"
                : $"{timeAgo.Minutes}m ago";

            return $"{HunterTitle} ({HunterRank}) {HunterName} ({PredatorService.GetRealmDisplayName(HunterRealm)}) claimed {VictimName} ({PredatorService.GetRealmDisplayName(VictimRealm)}) {timeDesc}\n\"{Message}\"";
        }
        
        public void SpawnDecorativeObjects()
        {
            try
            {
                var log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
                
                // Get the region first to ensure it exists
                var region = WorldMgr.GetRegion(RegionID);
                if (region == null)
                {
                    log.Warn($"[PREDATOR] Cannot find region {RegionID} for death location {ID}");
                    return;
                }
                
                // Create skeleton prop (permanent marker) - following object fastcreate pattern
                SkeletonObject = new PredatorSkeletonObject(this);
                SkeletonObject.LoadedFromScript = true;
                SkeletonObject.X = Location.X;
                SkeletonObject.Y = Location.Y;
                SkeletonObject.Z = Location.Z;
                SkeletonObject.CurrentRegion = region;
                SkeletonObject.Heading = 0;
                SkeletonObject.Name = "Remains";
                SkeletonObject.Model = 3536; // Skeleton Prop
                SkeletonObject.Emblem = 0;
                SkeletonObject.Realm = eRealm.None;
                SkeletonObject.AddToWorld();
                //SkeletonObject.SaveIntoDatabase();
                
                log.Debug($"[PREDATOR] Created skeleton object for death location {ID} at {Location.X},{Location.Y},{Location.Z} in region {ZoneID}");
                
                // Create realm-specific floating orb NPC (interactive object) - following NPC creation pattern
                OrbNPC = new PredatorOrbNPC(this);
                OrbNPC.X = Location.X;
                OrbNPC.Y = Location.Y;
                OrbNPC.Z = Location.Z + 1; // Floating above skeleton
                OrbNPC.CurrentRegion = region;
                OrbNPC.Heading = 0;
                OrbNPC.AddToWorld();
                
                log.Debug($"[PREDATOR] Created orb NPC for death location {ID} at {Location.X},{Location.Y},{Location.Z + 20} in region {ZoneID}");
            }
            catch (Exception ex)
            {
                // Log error but don't break death location creation
                var log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
                log.Error($"[PREDATOR] Failed to create decorative objects for death location {ID}: {ex.Message}");
                
                // Clean up any partially created objects
                if (SkeletonObject != null)
                {
                    try { SkeletonObject.RemoveFromWorld(); } catch { }
                    SkeletonObject = null;
                }
                if (OrbNPC != null)
                {
                    try { OrbNPC.RemoveFromWorld(); } catch { }
                    OrbNPC = null;
                }
            }
        }
        

        
        public void DestroyDecorativeObjects()
        {
            try
            {
                if (SkeletonObject != null)
                {
                    if (SkeletonObject.ObjectState == GameObject.eObjectState.Active)
                    {
                        SkeletonObject.RemoveFromWorld();
                    }
                    SkeletonObject = null;
                }
                
                if (OrbNPC != null)
                {
                    if (OrbNPC.ObjectState == GameObject.eObjectState.Active)
                    {
                        OrbNPC.RemoveFromWorld();
                    }
                    OrbNPC = null;
                }
            }
            catch (Exception ex)
            {
                var log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
                log.Warn($"[PREDATOR] Failed to destroy decorative objects for death location {ID}: {ex.Message}");
                
                // Force cleanup even if RemoveFromWorld failed
                SkeletonObject = null;
                OrbNPC = null;
            }
        }
    }

    /// <summary>
    /// Skeleton object that serves as a permanent marker, visible only to active predator players and admins
    /// </summary>
    public class PredatorSkeletonObject : GameStaticItem
    {
        private PredatorDeathLocation _parentLocation;
        
        public PredatorSkeletonObject(PredatorDeathLocation parentLocation)
        {
            _parentLocation = parentLocation;
        }
        
        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Skeleton is visible to everyone - permanent marker
            return checkObject is GamePlayer playerCheck && (PredatorService.PlayerIsActive(playerCheck) || playerCheck.Client.Account.PrivLevel > 1);
        }
    }

    /// <summary>
    /// Floating orb NPC that handles proximity detection and messaging
    /// </summary>
    public class PredatorOrbNPC : GameNPC
    {
        private PredatorDeathLocation _parentLocation;
        private HashSet<string> _discoveredPlayers = new HashSet<string>(); // Track players who discovered this orb
        private ECSGameTimer _proximityTimer;
        
        public PredatorOrbNPC(PredatorDeathLocation parentLocation)
        {
            _parentLocation = parentLocation;
            
            // Set NPC properties following the mob command pattern
            Name = GetOrbObjectName();
            Model = GetOrbObjectModel();
            Size = 40; // Smaller size for floating orb
            Level = 90;
            Realm = eRealm.None;
            MaxSpeedBase = 0; // Stationary
            Flags = eFlags.PEACE | eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.FLYING;
            LoadedFromScript = true; // Don't save to database
        }
        
        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;
                
            // Start proximity checking timer
            _proximityTimer = new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(CheckProximity), 1000);
            return true;
        }
        
        public override bool RemoveFromWorld()
        {
            // Stop the proximity timer
            if (_proximityTimer != null)
            {
                _proximityTimer.Stop();
                _proximityTimer = null;
            }
            
            return base.RemoveFromWorld();
        }
        
        private int CheckProximity(ECSGameTimer timer)
        {
            var log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
            
            // Check for nearby players
            foreach (GamePlayer player in GetPlayersInRadius(150)) // 150 unit trigger range
            {
                if (player == null || !player.IsAlive)
                    continue;
                    
                // Only allow discovery by active predator players or admins
                if (!PredatorService.PlayerIsActive(player) && player.Client.Account.PrivLevel <= 1)
                    continue;
                    
                // Skip if this player already discovered this orb
                string playerKey = $"{player.Name}_{player.Realm}";
                if (_discoveredPlayers.Contains(playerKey))
                    continue;
                    
                // Trigger the discovery for this player
                TriggerDiscovery(player);
            }
            
            return 1500; // Continue checking every 1.5 seconds
        }
        
        private void TriggerDiscovery(GamePlayer player)
        {
            // Mark this player as having discovered this orb
            string playerKey = $"{player.Name}_{player.Realm}";
            _discoveredPlayers.Add(playerKey);
            
            // Record this discovery in the session tracking system
            PredatorService.RecordCardDiscovery(player, _parentLocation);
            
            // Send the calling card message
            var timeAgo = TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - _parentLocation.CreatedTime);
            var timeDesc = timeAgo.TotalHours >= 1 
                ? $"{timeAgo.Hours}h {timeAgo.Minutes}m ago"
                : $"{timeAgo.Minutes}m ago";
                
            string discoveryMessage = $"You discover the lingering essence of a hunt... {_parentLocation.HunterTitle} {_parentLocation.HunterName} claimed {_parentLocation.VictimName} here {timeDesc}.\n\"{_parentLocation.Message}\"";
            
            player.Out.SendMessage(discoveryMessage, eChatType.CT_ScreenCenterSmaller_And_CT_System, eChatLoc.CL_SystemWindow);
            
            // Hide the NPC from this specific player now that they've discovered it
            // Use the proper NPC removal method for immediate effect
            player.Out.SendObjectRemove(this);
            
            // Force immediate removal from the player's NPC cache to prevent re-appearance
            lock (player.PlayerObjectCache.NpcUpdateCacheLock)
            {
                player.PlayerObjectCache.NpcUpdateCache.Remove(this, out _);
            }
            
            var log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
            log.Info($"[PREDATOR] Player {player.Name} discovered death location: {_parentLocation.HunterName} -> {_parentLocation.VictimName}");
        }
        
        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Only show to GamePlayer objects
            if (!(checkObject is GamePlayer player))
                return false;
                
            // Always show to admins
            if (player.Client.Account.PrivLevel > 1)
                return true;
                
            // Hide from players who have already discovered this orb
            string playerKey = $"{player.Name}_{player.Realm}";
            if (_discoveredPlayers.Contains(playerKey))
                return false;
                
            // Show to active players who haven't discovered it yet
            return PredatorService.PlayerIsActive(player);
        }
        
        public bool HasPlayerDiscovered(GamePlayer player)
        {
            string playerKey = $"{player.Name}_{player.Realm}";
            return _discoveredPlayers.Contains(playerKey);
        }
        
        private ushort GetOrbObjectModel()
        {
            return _parentLocation.HunterRealm switch
            {
                eRealm.Hibernia => 909, // hibernia killer
                eRealm.Albion => 908,   // albion killer
                eRealm.Midgard => 907,  // midgard killer
                _ => 911 // fallback to hibernia
                //2273 - scary wind face screaming
                //2054 - green poison cloud
                //2117 - cool red spirit
                //2074 - flame patch
            };
        }
        
        private string GetOrbObjectName()
        {
            return _parentLocation.HunterRealm switch
            {
                eRealm.Hibernia => "Hibernian Spirit",
                eRealm.Albion => "Albion Spirit",
                eRealm.Midgard => "Midgard Spirit",
                _ => "Ancient Spirit"
            };
        }
    }

    public class TestCardResults
    {
        public int CardsCreated { get; set; }
        public string ExampleCard { get; set; }
    }
    
    public class DiscoveredCard
    {
        public string HunterName { get; set; }
        public string HunterTitle { get; set; }
        public string VictimName { get; set; }
        public string Message { get; set; }
        public long DiscoveryTime { get; set; }
        public long OriginalCreationTime { get; set; }
    }

    /// <summary>
    /// Represents a landmark in a hunting zone for prey tracking
    /// </summary>
    public class HuntLandmark
    {
        public string Name { get; set; }
        public Point3D Location { get; set; }
        public ushort ZoneID { get; set; }

        public HuntLandmark(string name, int x, int y, int z, ushort zoneID)
        {
            Name = name;
            Location = new Point3D(x, y, z);
            ZoneID = zoneID;
        }

        public double GetDistanceTo(GamePlayer player)
        {
            return player.GetDistanceTo(Location);
        }

        public double GetDistanceTo(Point3D position)
        {
            return Math.Sqrt(
                Math.Pow(Location.X - position.X, 2) +
                Math.Pow(Location.Y - position.Y, 2) +
                Math.Pow(Location.Z - position.Z, 2));
        }
    }

    /// <summary>
    /// Tracks individual player statistics for a 15-minute predator hunting cycle.
    /// Used for supplemental cycle-based rewards that complement per-kill RP awards.
    /// </summary>
    public class PredatorCycleStats
    {
        public string PlayerName { get; set; }
        public eRealm Realm { get; set; }
        public int KillsThisCycle { get; set; } // Wins only - used for top hunter pool distribution
        public int ValidParticipationsThisCycle { get; set; } // All valid 1v1s (wins AND losses) - used for base award
        public bool ParticipatedThisCycle { get; set; }

        public PredatorCycleStats(string playerName, eRealm realm)
        {
            PlayerName = playerName;
            Realm = realm;
            KillsThisCycle = 0;
            ValidParticipationsThisCycle = 0;
            ParticipatedThisCycle = false;
        }

        public void Reset()
        {
            KillsThisCycle = 0;
            ValidParticipationsThisCycle = 0;
            ParticipatedThisCycle = false;
        }

        public string GetStatsKey()
        {
            return $"{PlayerName}_{(int)Realm}";
        }
    }
}