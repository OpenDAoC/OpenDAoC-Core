using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.PacketHandler;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Landmark-based prey tracking and the progressive hunt messages built on it.
    /// </summary>
    public static class PredatorTracking
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // Landmark-based tracking system for hunt zones
        private static readonly Dictionary<ushort, List<HuntLandmark>> _huntLandmarks = new();

        static PredatorTracking()
        {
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
            AddLandmark("Jamtland Border", 652218, 624771, 5580, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("Bledmeer Crossroads", 646232, 612237, 5342, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("Bledmeer Faste", 647870, 589792, 5609, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("Hib Milegate", 624014, 584735, 5464, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("West of Hib Milegate", 607786, 592873, 4296, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("Bandit Camp", 626281, 610454, 6413, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("Milegate Crossroads", 636780, 601852, 5495, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("Alb Milegate", 622231, 601560, 5027, PredatorZones.ZONE_ODINS_GATE);
            AddLandmark("West of Alb Milegate", 607835, 618162, 6077, PredatorZones.ZONE_ODINS_GATE);

            // Jamtland Mountains (Zone 113 - Midgard Frontier)
            AddLandmark("Werewolf Hut", 715240, 640009, 4640, PredatorZones.ZONE_JAMTLAND);
            AddLandmark("Blendrake Faste", 704141, 629117, 3808, PredatorZones.ZONE_JAMTLAND);
            AddLandmark("Glenlock Faste", 705235, 657635, 4304, PredatorZones.ZONE_JAMTLAND);
            AddLandmark("Central Jamtland", 686304, 643580, 4031, PredatorZones.ZONE_JAMTLAND);
            AddLandmark("Hlidskialf Faste", 681291, 655735, 4408, PredatorZones.ZONE_JAMTLAND);
            AddLandmark("Nottmoor Faste", 678190, 628981, 4712, PredatorZones.ZONE_JAMTLAND);
            AddLandmark("Yggdra Border", 689953, 670342, 5698, PredatorZones.ZONE_JAMTLAND);
            AddLandmark("Odin's Border", 655455, 627453, 5465, PredatorZones.ZONE_JAMTLAND);

            // Hadrian's Wall (Zone 15 - Albion Frontier)
            AddLandmark("North of Mid Milegate", 643221, 308822, 2912, PredatorZones.ZONE_HADRIANS_WALL);
            AddLandmark("Mid Milegate", 652085, 320936, 4305, PredatorZones.ZONE_HADRIANS_WALL);
            AddLandmark("Stone Tower", 636133, 330133, 4894, PredatorZones.ZONE_HADRIANS_WALL);
            AddLandmark("Templar Ruins", 607084, 329026, 4200, PredatorZones.ZONE_HADRIANS_WALL);
            AddLandmark("Hib Milegate", 610042, 319127, 3872, PredatorZones.ZONE_HADRIANS_WALL);
            AddLandmark("North of Hib Milegate", 622170, 305330, 3872, PredatorZones.ZONE_HADRIANS_WALL);
            AddLandmark("Benowyc Crossroads", 625971, 342004, 4168, PredatorZones.ZONE_HADRIANS_WALL);
            AddLandmark("Pennine Border", 610226, 351578, 4439, PredatorZones.ZONE_HADRIANS_WALL);

            // Pennine Mountains (Zone 14 - Albion Frontier)
            AddLandmark("Hadrian's Border", 609075, 354273, 4202, PredatorZones.ZONE_PENNINE);
            AddLandmark("Caer Erasleigh", 620249, 368365, 4768, PredatorZones.ZONE_PENNINE);
            AddLandmark("Caer Sursbrooke", 581624, 367709, 4728, PredatorZones.ZONE_PENNINE);
            AddLandmark("Caer Berkstead", 585145, 391875, 4744, PredatorZones.ZONE_PENNINE);
            AddLandmark("Central Pennine", 603736, 388525, 5110, PredatorZones.ZONE_PENNINE);
            AddLandmark("Caer Boldiam", 623067, 406378, 4208, PredatorZones.ZONE_PENNINE);
            AddLandmark("Forest Sauvage Border", 596813, 416631, 5166, PredatorZones.ZONE_PENNINE);
            AddLandmark("Snowdonia Border", 566559, 361666, 2552, PredatorZones.ZONE_PENNINE);

            // Breifine (Zone 212 - Hibernia Frontier)
            AddLandmark("Crauchon Border", 386838, 373330, 2984, PredatorZones.ZONE_BREIFINE);
            AddLandmark("Dun Bolg", 402920, 369448, 3872, PredatorZones.ZONE_BREIFINE);
            AddLandmark("Dun nGed", 399018, 399605, 3472, PredatorZones.ZONE_BREIFINE);
            AddLandmark("Dun da Behn", 430934, 402321, 4296, PredatorZones.ZONE_BREIFINE);
            AddLandmark("Dun Crimthain", 435348, 367522, 3184, PredatorZones.ZONE_BREIFINE);
            AddLandmark("Central Briefine", 416741, 388320, 2505, PredatorZones.ZONE_BREIFINE);
            AddLandmark("Mt Collory Border", 405831, 414675, 1991, PredatorZones.ZONE_BREIFINE);
            AddLandmark("Emain Border", 438334, 355920, 2615, PredatorZones.ZONE_BREIFINE);

            // Emain Macha (Zone 214 - Hibernia Frontier)
            AddLandmark("Briefine Border", 439538, 350933, 2642, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("Stone Tower", 440477, 337749, 3960, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("Alb Milegate", 448779, 340593, 3456, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("East of Alb Milegate", 463473, 336596, 1107, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("Broken Tower", 426970, 338132, 5662, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("Crauchon Crossroads", 439400, 316673, 3791, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("Mid Milegate", 448519, 298613, 4256, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("Northwest Lake", 432400, 297698, 4331, PredatorZones.ZONE_EMAIN_MACHA);
            AddLandmark("East of Mid Milegate", 465075, 308999, 3369, PredatorZones.ZONE_EMAIN_MACHA);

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

        internal static void BroadcastPreyMessage(PredatorBounty activeBounty)
        {
            if (activeBounty == null) return;
            if (activeBounty.PreyUnit == null) return;

            GamePlayer hunter = PredatorService.GetAnchor(activeBounty);
            if (hunter == null) return;

            GamePlayer preyLeader = PredatorService.GetNearestLivingMember(activeBounty.PreyUnit, hunter) ?? PredatorService.GetAnchor(activeBounty.PreyUnit);
            if (preyLeader == null || !preyLeader.IsAlive) return;

            // Skip if both players are in combat with each other
            if (hunter.InCombat && preyLeader.InCombat) return;

            var trackingStage = activeBounty.GetCurrentTrackingStage();
            var message = GetProgressiveTrackingMessage(activeBounty, trackingStage, hunter, preyLeader);

            if (!string.IsNullOrEmpty(message))
            {
                PredatorMessages.MessageUnit(activeBounty, message, eChatType.CT_ScreenCenterSmaller);

                            // Send counter-message to prey if appropriate
            var preyMessage = GetPreyCounterMessage(activeBounty, trackingStage, hunter, preyLeader);
            if (!string.IsNullOrEmpty(preyMessage))
            {
                PredatorMessages.MessageUnit(activeBounty.PreyUnit, preyMessage, eChatType.CT_ScreenCenterSmaller);
            }
            }
        }

        private static string GetProgressiveTrackingMessage(PredatorBounty bounty, TrackingStage stage, GamePlayer predator, GamePlayer prey)
        {
            bool sameZone = predator.CurrentZone == prey.CurrentZone;
            bool inVisibilityRange = sameZone && predator.GetDistanceTo(prey) <= WorldMgr.VISIBILITY_DISTANCE;

            switch (stage)
            {
                case TrackingStage.Initial:
                    return GetInitialTrackingMessage(predator, prey, sameZone);

                case TrackingStage.Active:
                    return GetActiveTrackingMessage(predator, prey, sameZone);

                case TrackingStage.ClosingIn:
                    return GetClosingInTrackingMessage(predator, prey, sameZone, inVisibilityRange);

                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Stage 1: Initial (0-30 seconds) - Zone and compass only
        /// </summary>
        private static string GetInitialTrackingMessage(GamePlayer predator, GamePlayer prey, bool sameZone)
        {
            if (!sameZone)
                return $"Your prey lurks somewhere in {prey.CurrentZone.Description}";

            // Same zone - just compass direction
            return $"You sense your prey to the {GetCardinalDirection(prey.GetHeading(predator))}";
        }

        /// <summary>
        /// Stage 2: Active (30s-2 minutes) - Landmark tracking begins
        /// </summary>
        private static string GetActiveTrackingMessage(GamePlayer predator, GamePlayer prey, bool sameZone)
        {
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
        /// Stage 3: ClosingIn (2+ minutes) - Landmark tracking + distance qualifier
        /// </summary>
        private static string GetClosingInTrackingMessage(GamePlayer predator, GamePlayer prey, bool sameZone, bool inVisibilityRange)
        {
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
        private static string GetPreyCounterMessage(PredatorBounty bounty, TrackingStage stage, GamePlayer predator, GamePlayer prey)
        {
            bool sameZone = predator.CurrentZone == prey.CurrentZone;
            bool inVisibilityRange = sameZone && predator.GetDistanceTo(prey) <= WorldMgr.VISIBILITY_DISTANCE;

            // Don't warn mutual hunters
            if (PredatorHuntState.IsHunting(bounty.PreyUnit, bounty))
                return string.Empty;

            // Warnings only trigger when within visibility range or during ClosingIn stage
            if (inVisibilityRange)
                return "You sense eyes upon you!";

            // Stage-based warnings for same zone proximity
            if (sameZone && stage == TrackingStage.ClosingIn)
                return "You sense danger nearby...";

            return string.Empty;
        }

        internal static long GetTrackingMessageCooldown(TrackingStage stage)
        {
            return stage switch
            {
                TrackingStage.Initial => 60, // 60 seconds - sparse for organic discovery
                TrackingStage.Active => 45, // 45 seconds - regular updates
                TrackingStage.ClosingIn => 30, // 30 seconds - frequent updates to build tension
                _ => 45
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

        internal static string GetTrackingStageDescription(TrackingStage stage)
        {
            return stage switch
            {
                TrackingStage.Initial => "",
                TrackingStage.Active => "",
                TrackingStage.ClosingIn => "",
                _ => "Unknown"
            };
        }

        internal static string GetDetailedTrackingInfo(PredatorBounty bounty, GamePlayer predator, GamePlayer prey)
        {
            var stage = bounty.GetCurrentTrackingStage();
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
}
