using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Death locations left behind by successful hunts and the calling card messages attached to them.
    /// </summary>
    public static class ContenderCallingCards
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // Death Location Tracking System
        private static readonly List<ContenderDeathLocation> _deathLocations = new();
        private static readonly Lock _deathLocationsLock = new();

        // Session-based discovery tracking - tracks cards discovered by each player this session
        private static readonly Dictionary<string, List<DiscoveredCard>> _sessionDiscoveries = new();

        internal static void ClearSession(GamePlayer player)
        {
            string playerKey = $"{player.Name}_{player.Realm}";
            _sessionDiscoveries.Remove(playerKey);
        }

        internal static void CreateDeathLocation(GamePlayer hunter, GamePlayer victim, Point3D location, ushort zoneID, ushort regionID)
        {
            var reputation = ContenderReputation.GetOrCreateReputation(hunter);
            var unlockedCards = reputation.GetUnlockedCallingCards();
            string selectedMessage = reputation.SelectedCallingCard ?? unlockedCards.FirstOrDefault() ?? "The hunt continues.";
            string rankTitle = reputation.GetRankTitle();
            int rank = (int)reputation.GetCurrentRank();

            var deathLocation = new ContenderDeathLocation(hunter.Name, hunter.Realm, victim.Name, victim.Realm,
                selectedMessage, location, zoneID, regionID, rankTitle, rank);

            lock (_deathLocationsLock)
            {
                _deathLocations.Add(deathLocation);
            }

            // Spawn decorative objects at death location
            deathLocation.SpawnDecorativeObjects();

            // Broadcast the kill to all active hunters remains the same...

            log.Info($"[CONTENDER] Death location created: {hunter.Name} -> {victim.Name} in zone {zoneID} with message: '{selectedMessage}'");
        }

        internal static void CleanupExpiredDeathLocations()
        {
            List<ContenderDeathLocation> expiredLocations;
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
                log.Debug($"[CONTENDER] Removed expired death location {expiredLocation.ID}");
            }
        }

        /// <summary>
        /// Get death locations near a game object within specified radius
        /// Optimized to calculate distance only once per location
        /// </summary>
        public static List<ContenderDeathLocation> GetNearbyDeathLocations(GameObject source, int radius = 2000)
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
            if (!ContenderHuntState.PlayerIsActive(player) && !ContenderHuntState.IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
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
                    var heading = ContenderTracking.GetCardinalDirection(location.Location.GetHeading(player));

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

        private static List<ContenderDeathLocation> GetUndiscoveredCardsInZone(GamePlayer player)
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

        private static bool IsCardDiscoveredByPlayer(GamePlayer player, ContenderDeathLocation location)
        {
            // Check if the orb NPC has marked this player as discovered
            if (location.OrbNPC != null)
            {
                return location.OrbNPC.HasPlayerDiscovered(player);
            }
            return false;
        }

        public static void RecordCardDiscovery(GamePlayer player, ContenderDeathLocation location)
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

        public static bool SelectCallingCardTemplate(GamePlayer player, int templateNumber)
        {
            // Permission check for non-admin players
            if (!ContenderHuntState.PlayerIsActive(player) && !ContenderHuntState.IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
            {
                return false;
            }

            var reputation = ContenderReputation.GetOrCreateReputation(player);
            var unlockedCards = reputation.GetUnlockedCallingCards();

            if (templateNumber < 1 || templateNumber > unlockedCards.Count)
                return false;

            reputation.SelectedCallingCard = unlockedCards[templateNumber - 1];
            log.Info($"[CONTENDER] {player.Name} selected template #{templateNumber}: '{reputation.SelectedCallingCard}'");
            return true;
        }

        public static IList<string> GetCallingCardOptions(GamePlayer player)
        {
            var result = new List<string>();

            // Permission check for non-admin players
            if (!ContenderHuntState.PlayerIsActive(player) && !ContenderHuntState.IsPlayerQueued(player) && player.Client.Account.PrivLevel <= 1)
            {
                result.Add("You must be participating in the hunt to manage calling card messages.");
                return result;
            }

            var reputation = ContenderReputation.GetOrCreateReputation(player);
            var unlockedCards = reputation.GetUnlockedCallingCards();

            result.Add("AVAILABLE CALLING CARD MESSAGES:");
            result.Add("");
            result.Add("Use '/contender message #<number>' to select your calling card:");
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
                "Veteran Stalker", "Master Hunter", "Apex Contender"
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
                log.Info($"[CONTENDER] No suitable NPCs found in range 2000-9000 units from {admin.Name}, using fallback positioning");
                // Fallback: create cards at random positions within the specified range
                for (int i = 0; i < count; i++)
                {
                    CreateTestCardAtRandomLocation(adminLocation, i);
                }
            }
            else
            {
                log.Info($"[CONTENDER] Found {suitableNPCs.Count} suitable NPC locations for calling card placement (range: 2000-9000 units)");

                for (int i = 0; i < count && i < suitableNPCs.Count; i++)
                {
                    var npc = suitableNPCs[i];
                    var npcLocation = new Point3D(npc.X, npc.Y, npc.Z);
                    var distance = admin.GetDistanceTo(npcLocation);

                    log.Info($"[CONTENDER] Using NPC location at {distance:N0} units from admin for test card #{i + 1}");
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
                var deathLocation = new ContenderDeathLocation(hunterName, hunterRealm, victimName, victimRealm,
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
                log.Info($"[CONTENDER] Test calling card created by {admin.Name}: {hunterName} -> {victimName} at distance {distanceFromAdmin:N0} from admin");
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
                var deathLocation = new ContenderDeathLocation(hunterName, hunterRealm, victimName, victimRealm,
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
                log.Info($"[CONTENDER] Test calling card created at random location: {hunterName} ({hunterRealm}) -> {victimName} ({victimRealm}) at distance {admin.GetDistanceTo(cardLocation):N0}");
            }

            // No longer needed - death locations handle their own visibility automatically

            return new TestCardResults
            {
                CardsCreated = cardsCreated,
                ExampleCard = exampleCard
            };
        }
    }
}
