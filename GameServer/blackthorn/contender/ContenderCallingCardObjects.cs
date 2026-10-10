using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.GS.PacketHandler;
using log4net;

namespace DOL.GS
{
    public class ContenderDeathLocation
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
        public ContenderSkeletonObject SkeletonObject { get; set; }
        public ContenderOrbNPC OrbNPC { get; set; }

        public ContenderDeathLocation(string hunterName, eRealm hunterRealm, string victimName, eRealm victimRealm,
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

            return $"{HunterTitle} ({HunterRank}) {HunterName} ({ContenderMessages.GetRealmDisplayName(HunterRealm)}) claimed {VictimName} ({ContenderMessages.GetRealmDisplayName(VictimRealm)}) {timeDesc}\n\"{Message}\"";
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
                    log.Warn($"[CONTENDER] Cannot find region {RegionID} for death location {ID}");
                    return;
                }

                // Create skeleton prop (permanent marker) - following object fastcreate pattern
                SkeletonObject = new ContenderSkeletonObject(this);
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

                log.Debug($"[CONTENDER] Created skeleton object for death location {ID} at {Location.X},{Location.Y},{Location.Z} in region {ZoneID}");

                // Create realm-specific floating orb NPC (interactive object) - following NPC creation pattern
                OrbNPC = new ContenderOrbNPC(this);
                OrbNPC.X = Location.X;
                OrbNPC.Y = Location.Y;
                OrbNPC.Z = Location.Z + 1; // Floating above skeleton
                OrbNPC.CurrentRegion = region;
                OrbNPC.Heading = 0;
                OrbNPC.AddToWorld();

                log.Debug($"[CONTENDER] Created orb NPC for death location {ID} at {Location.X},{Location.Y},{Location.Z + 20} in region {ZoneID}");
            }
            catch (Exception ex)
            {
                // Log error but don't break death location creation
                var log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
                log.Error($"[CONTENDER] Failed to create decorative objects for death location {ID}: {ex.Message}");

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
                log.Warn($"[CONTENDER] Failed to destroy decorative objects for death location {ID}: {ex.Message}");

                // Force cleanup even if RemoveFromWorld failed
                SkeletonObject = null;
                OrbNPC = null;
            }
        }
    }

    /// <summary>
    /// Skeleton object that serves as a permanent marker, visible only to active contender players and admins
    /// </summary>
    public class ContenderSkeletonObject : GameStaticItem
    {
        private ContenderDeathLocation _parentLocation;

        public ContenderSkeletonObject(ContenderDeathLocation parentLocation)
        {
            _parentLocation = parentLocation;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Skeleton is visible to everyone - permanent marker
            return checkObject is GamePlayer playerCheck && (ContenderHuntState.PlayerIsActive(playerCheck) || playerCheck.Client.Account.PrivLevel > 1);
        }
    }

    /// <summary>
    /// Floating orb NPC that handles proximity detection and messaging
    /// </summary>
    public class ContenderOrbNPC : GameNPC
    {
        private ContenderDeathLocation _parentLocation;
        private HashSet<string> _discoveredPlayers = new HashSet<string>(); // Track players who discovered this orb
        private ECSGameTimer _proximityTimer;

        public ContenderOrbNPC(ContenderDeathLocation parentLocation)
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

                // Only allow discovery by active contender players or admins
                if (!ContenderHuntState.PlayerIsActive(player) && player.Client.Account.PrivLevel <= 1)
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
            ContenderCallingCards.RecordCardDiscovery(player, _parentLocation);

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
            log.Info($"[CONTENDER] Player {player.Name} discovered death location: {_parentLocation.HunterName} -> {_parentLocation.VictimName}");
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
            return ContenderHuntState.PlayerIsActive(player);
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
}
