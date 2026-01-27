using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Commands;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.Logging;
using log4net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using static Blackthorn.GS.EchoCampNPC;

namespace DOL.GS
{
    public enum EchoCampType  : byte
    {
        PowerOverMana = 1,
        DamageAdd = 2,
        HealOverTime = 3,
       // DirectDamageProc = 4,
     //   LifedrainProc = 5,
    }

    public sealed class EchoService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public static EchoService Instance { get; }

        // Configuration
        private const int CAMP_RADIUS = 1800;
        private const int MIN_MOBS_PER_CAMP = 8;
        private const int MAX_MOBS_PER_CAMP = 16;
        private const int MIN_ECHOED_CAMPS_PER_ZONE = 2;
        private const int MAX_ECHOED_CAMPS_PER_ZONE = 3;
        private const int ROTATION_INTERVAL_MS = 2 * 60 * 1000; // 2 minutes
        private const int CAMP_INACTIVITY_TIMEOUT_MS = 10 * 60 * 1000; // 10 minutes of no activity

        // State
        private readonly Dictionary<ushort, List<EchoCamp>> _zoneCamps = new Dictionary<ushort, List<EchoCamp>>();
        private readonly Dictionary<ushort, List<EchoCamp>> _echoedCamps = new Dictionary<ushort, List<EchoCamp>>();
        private long _lastRotationTick = 0;
        private bool _initialized = false;

        static EchoService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            // Initialize on first tick
            if (!_initialized)
            {
                log.Info("ExplorationManager: Initializing..."); 
                _lastRotationTick = GameLoop.GameLoopTime;
                _initialized = true;
                log.Info("ExplorationManager: Initialized.");
                return;
            }
            CheckInactiveCamps();

            // Check if it's time to rotate camps
            if (_lastRotationTick + ROTATION_INTERVAL_MS <= GameLoop.GameLoopTime)
            {
                RotateEchoedCamps();
                _lastRotationTick = GameLoop.GameLoopTime;
            }
        }

        private void CheckInactiveCamps()
        {
            long currentTime = GameLoop.GameLoopTime;
            var campsToRemove = new List<(ushort zoneId, EchoCamp camp)>();

            foreach (var kvp in _echoedCamps)
            {
                ushort zoneId = kvp.Key;
                var camps = kvp.Value;

                foreach (var camp in camps)
                {
                    // Skip if camp is cleared
                    if (camp.IsCleared())
                        continue;

                    // Skip if NPC doesn't exist or is not active
                    if (camp.NPC == null || camp.NPC.ObjectState != GameObject.eObjectState.Active)
                        continue;

                    // Check if camp has been inactive for too long
                    long timeSinceActivity = currentTime - camp.LastActivityTime;
                    if (timeSinceActivity >= CAMP_INACTIVITY_TIMEOUT_MS)
                    {
                        // Check if any players are nearby (within visibility range)
                        var nearbyPlayers = camp.NPC.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE);

                        if (nearbyPlayers.Count == 0)
                        {
                            log.Info($"ExplorationManager: Camp '{camp.Name}' in zone {zoneId} has been inactive for {timeSinceActivity / 1000 / 60} minutes with no players nearby. Despawning...");
                            campsToRemove.Add((zoneId, camp));
                        }
                        else
                        {
                            // Players are nearby, give them more time
                            log.Debug($"ExplorationManager: Camp '{camp.Name}' in zone {zoneId} is inactive but has {nearbyPlayers.Count} nearby players. Extending timeout.");
                            camp.UpdateActivityTime(); // Reset the timer
                        }
                    }
                }
            }
            foreach (var (zoneId, camp) in campsToRemove)
            {
                DespawnCamp(zoneId, camp);
            }
        }

        private void DespawnCamp(ushort zoneId, EchoCamp camp)
        {
            // Remove event handlers from mobs
            foreach (var mob in camp.Members)
            {
                if (mob != null)
                {
                    mob.EchoCamp = null;
                    GameEventMgr.RemoveHandler(mob, GameLivingEvent.Dying, new DOLEventHandler(OnCampMobDying));
                }
            }

            // Remove the Lost Soul NPC
            if (camp.NPC != null && camp.NPC.ObjectState == GameObject.eObjectState.Active)
            {
                camp.NPC.RemoveFromWorld();
                camp.NPC.Delete();
            }

            // Remove from echoed camps list
            if (_echoedCamps.ContainsKey(zoneId))
            {
                _echoedCamps[zoneId].Remove(camp);
                log.Info($"ExplorationManager: Removed inactive camp '{camp.Name}' from zone {zoneId}. {_echoedCamps[zoneId].Count} camps remaining in zone.");
            }
        }

        public void ScanForCamps()
        {
            log.Info("ExplorationManager: Scanning for monster camps...");
            log.Info("ExplorationManager: Scanning for monster camps...");
            log.Info("ExplorationManager: Scanning for monster camps...");
            _zoneCamps.Clear();

            // Iterate over all regions and zones
            foreach (var region in WorldMgr.GetAllRegions())
            {
                foreach (var zone in region.Zones)
                {
                    if (zone.IsDungeon) continue;
                    if (zone.IsBG) continue;
                    if (zone.IsOF) continue;
                    var mobs = zone.GetNPCsOfZone(eRealm.None); // Get all mobs regardless of realm? Or maybe specific realms? Assuming all for now.

                    // Filter out non-monsters if necessary (e.g. merchants, guards might be excluded?)
                    // For now, we'll assume any GameNPC that isn't a pet/summon is fair game.
                    // But we should probably filter by Brain type or something to ensure they are "monsters".
                    // LootList usually checks if it's a monster.

                    var validMobs = mobs.Where
                    (
                         m => m.Realm == eRealm.None &&
                         m is GameKeepGuard == false &&
                         m is GameGuard == false &&
                         m.IsNamed == false &&
                         !m.Flags.HasFlag(GameNPC.eFlags.PEACE) &&
                         !m.Flags.HasFlag(GameNPC.eFlags.CANTTARGET) &&
                         !m.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME) &&
                         !m.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS) &&
                         m.Brain is not IControlledBrain)
                    .ToList();

                    var camps = IdentifyCamps(validMobs);
                    if (camps.Count > 0)
                    {
                        _zoneCamps[zone.ID] = camps;
                        log.Debug($"ExplorationManager: Found {camps.Count} camps in Zone {zone.ID} ({zone.Description}).");
                    } else
                    {

                        log.Info($"ExplorationManager: 0 camps in {zone.Description}");
                    }
                }
            }
            log.Info($"ExplorationManager: Scan complete. Found camps in {_zoneCamps.Count} zones.");
        }

        private List<EchoCamp> IdentifyCamps(List<GameNPC> mobs)
        {
            var camps = new List<EchoCamp>();
            // Group by mob name instead of model for better camp identification
            // var mobsByModel = mobs.GroupBy(m => m.Model);
            var mobsByName = mobs.GroupBy(m => m.Name);

            foreach (var group in mobsByName) 
            {
                var remaining = group.ToList();
                while (remaining.Count >= MIN_MOBS_PER_CAMP)
                {
                    var center = remaining[0];
                    var neighbors = remaining
                        .Where(m => m.IsWithinRadius(center, CAMP_RADIUS))
                        //.OrderBy(_ => Util.RandomDouble()) // randomize which mobs get picked
                        .Take(MAX_MOBS_PER_CAMP)
                        .ToList();

                    if (neighbors.Count >= MIN_MOBS_PER_CAMP)
                    {
                        // Randomly assign a camp type
                        var campTypes = Enum.GetValues(typeof(EchoCampType));
                        var randomType = (EchoCampType)campTypes.GetValue(Util.Random(campTypes.Length - 1));
                        
                        var camp = new EchoCamp(group.Key, neighbors, randomType);
                        camps.Add(camp);
                        log.Debug($"ExplorationManager: Identified camp of {neighbors.Count} '{group.Key}' at position ({center.X}, {center.Y}, {center.Z})");
                        foreach (var member in neighbors)
                        {
                            remaining.Remove(member);
                        }
                    }
                    else
                    {
                        remaining.Remove(center);
                    }
                }
            }
            return camps;
        }

        public void RotateEchoedCamps()
        {
            log.Info("ExplorationManager: Checking echo camp counts...");
            log.Info($"ExplorationManager: Processing {_zoneCamps.Count} zones");   

            foreach (var kvp in _zoneCamps)
            {
                var zoneId = kvp.Key;
                var camps = kvp.Value;

                if (camps.Count == 0) continue;

                // Initialize echoed camps list for this zone if needed
                if (!_echoedCamps.ContainsKey(zoneId))
                {
                    _echoedCamps[zoneId] = new List<EchoCamp>();
                }

                // Count currently active echo camps
                var activeEchoCamps = _echoedCamps[zoneId].Where(camp => 
                    camp.NPC != null && camp.NPC.ObjectState == GameObject.eObjectState.Active).ToList();

                int currentActiveCount = activeEchoCamps.Count;
                int neededCount = MAX_ECHOED_CAMPS_PER_ZONE - currentActiveCount;

                if (neededCount <= 0)
                {
                    log.Debug($"ExplorationManager: Zone {zoneId} has {currentActiveCount} active echo camps, no new camps needed");
                    continue;
                }
                
                if (currentActiveCount >= MAX_ECHOED_CAMPS_PER_ZONE)
                {
                    log.Debug($"ExplorationManager: Zone {zoneId} already has max echo camps ({currentActiveCount})");
                    continue;
                }
                log.Info($"ExplorationManager: Zone {zoneId} needs {neededCount} new echo camps (currently has {currentActiveCount})");

                // Get camps that are not already echoed
                var alreadyEchoedIds = new HashSet<string>(_echoedCamps[zoneId].Select(c => c.Id));
                var availableCamps = camps.Where(c => !alreadyEchoedIds.Contains(c.Id)).ToList();

                if (availableCamps.Count == 0)
                {
                    log.Warn($"ExplorationManager: Zone {zoneId} has no available camps to echo!");
                    continue;
                }

                // Select random camps from available ones
                int countToCreate = Math.Min(neededCount, availableCamps.Count);
                var newCamps = availableCamps.OrderBy(x => Util.RandomDouble()).Take(countToCreate).ToList();

                log.Info($"ExplorationManager: Creating {newCamps.Count} new echo camps in zone {zoneId}");

                foreach (var camp in newCamps)
                {
                    // Set echo camp reference on all mobs
                    foreach (var mob in camp.Members)
                    {
                        mob.EchoCamp = camp;
                        GameEventMgr.AddHandler(mob, GameLivingEvent.Dying, new DOLEventHandler(OnCampMobDying));
                    }

                    // Create the echo camp NPC
                    var reference = camp.Members[0];

                    GetOffsetPosition2D(reference, 300, out int x, out int y, out int z);

                    camp.NPC = new EchoCampNPC()
                    {
                        Name = "Lost Soul",
                        Model = 822,
                        CurrentRegionID = reference.CurrentRegionID,
                        X = x,
                        Y = y,
                        Z = z,
                        Flags = GameNPC.eFlags.PEACE,
                        Level = reference.Level,
                        Camp = camp
                    };

                    camp.NPC.SetOwnBrain(new EchoCampNPCBrain());

                    camp.NPC.Realm = BTUtils.GetRealmFromRegionId(camp.Members[0].CurrentRegionID);
                    switch (camp.NPC.Realm)
                    {
                        case eRealm.Albion:
                            camp.NPC.Model = 822;
                            camp.NPC.AliveModel = 48;
                            camp.NPC.Name = "Lost Soul";
                            break;
                        case eRealm.Midgard:
                            camp.NPC.Model = 822;
                            camp.NPC.AliveModel = 153;
                            camp.NPC.Name = "Lost Soul";
                            break;
                        case eRealm.Hibernia:
                            camp.NPC.Model = 822;
                            camp.NPC.AliveModel = 360;
                            camp.NPC.Name = "Lost Soul";
                            break;
                    }

                    camp.NPC.AddToWorld();
                    SpawnLostSoulVisual(camp.NPC); // Spawn visual companion mob at the same location
                    camp.NPC.Flags ^= GameNPC.eFlags.PEACE;
                    camp.NPC.Inventory = NGGCommandHandler.GiveCloak();
                    camp.NPC.BroadcastLivingEquipmentUpdate();

                    // Add to echoed camps list
                    _echoedCamps[zoneId].Add(camp);
                }

                // Broadcast the newly created camps
                BroadcastEchoedCamps(zoneId, newCamps);
                
                log.Info($"ExplorationManager: Zone {zoneId} now has {_echoedCamps[zoneId].Count} total echo camps ({newCamps.Count} newly created)");
            }
        }

        public void OnCampMobDying(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GameNPC mob && mob.EchoCamp != null)
            {
                mob.EchoCamp.RecordKill(mob);

                // Notify nearby players of progress
                if (mob.EchoCamp.NPC != null)
                {
                    int progress = mob.EchoCamp.GetKillProgress();
                    int total = mob.EchoCamp.Members.Count;

                    foreach (GamePlayer player in mob.EchoCamp.NPC.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        player.Out.SendMessage(
                            $"{progress}/{total} cursed creatures slain",
                            eChatType.CT_ScreenCenter,
                            eChatLoc.CL_SystemWindow);
                    }

                    // Auto-trigger completion when done
                    if (mob.EchoCamp.IsCleared())
                    {
                        mob.EchoCamp.NPC.NotifyItsOver();
                    }
                }
            }
        }

        private static void GetOffsetPosition2D(
            GameNPC reference,
            int distance,
            out int x,
            out int y,
            out int z)
        {
            // Random heading
            ushort heading = (ushort)Util.Random(0, 4096);
            double radians = heading * (Math.PI * 2 / 4096.0);

            x = reference.X + (int)(Math.Cos(radians) * distance);
            y = reference.Y + (int)(Math.Sin(radians) * distance);

            // IMPORTANT: keep Z unchanged
            z = reference.Z;
        }

        private void SpawnLostSoulVisual(EchoCampNPC lostSoul)
        {
            ushort model = 0;

            switch (lostSoul.Realm)
            {
                case eRealm.Albion:
                    model = 1947;
                    break;
                case eRealm.Midgard:
                    model = 1948;
                    break;
                case eRealm.Hibernia:
                    model = 1952;
                    break;
                default:
                    return;
            }

            var visual = new GameNPC
            {
                Name = "corpse",
                Model = model,
                CurrentRegionID = lostSoul.CurrentRegionID,
                X = lostSoul.X,
                Y = lostSoul.Y,
                Z = lostSoul.Z,
                Heading = lostSoul.Heading,
                Realm = eRealm.None,
                Flags =
                    GameNPC.eFlags.CANTTARGET |
                    GameNPC.eFlags.PEACE |
                    GameNPC.eFlags.DONTSHOWNAME
            };

            visual.AddToWorld();

            // Bind lifetime to Lost Soul
            lostSoul.VisualMob = visual;
        }

        public string GetDirectionFromHeading(ushort heading)
        {
            if (heading < 0)
                heading += 4096;
            if (heading >= 3840 || heading <= 256)
                return "South";
            else if (heading > 256 && heading < 768)
                return "South West";
            else if (heading >= 768 && heading <= 1280)
                return "West";
            else if (heading > 1280 && heading < 1792)
                return "North West";
            else if (heading >= 1792 && heading <= 2304)
                return "North";
            else if (heading > 2304 && heading < 2816)
                return "North East";
            else if (heading >= 2816 && heading <= 3328)
                return "East";
            else if (heading > 3328 && heading < 3840)
                return "South East";
            return string.Empty;
        }
        public void BroadcastEchoedCamps(ushort zoneId, List<EchoCamp> camps)
        {
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null) return;

            var players = zone.GetPlayersOfZone();
            if (players.Count == 0) return;

            foreach (var camp in camps)
            { 
                foreach (var player in players)
                {
                    ushort heading = player.GetHeading(camp.Members[0]);
                    string msg = $"You hear the cries of a lost soul from the {GetDirectionFromHeading(heading)}";
                    player.Out.SendMessage(msg, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage(msg, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
                  //  player.MoveTo(camp.Members[0].CurrentRegionID, camp.Members[0].X, camp.Members[0].Y, camp.Members[0].Z, camp.Members[0].Heading);
                }
            }
        }

        public bool IsEchoed(GameNPC mob)
        { 
            return mob.EchoCamp != null;
        }

        public class EchoCamp
        {
            public ushort Model { get; }
            public string Name { get; }
            public List<GameNPC> Members { get; }
            public string Id { get; }
            public EchoCampNPC NPC { get; set; }
            public EchoCampType Type { get; set; }

            // track mobs by kill instead of by alive.
            public HashSet<string> KilledMobIds { get; } = new HashSet<string>();
            public long LastActivityTime { get; set; }
            public long SpawnTime { get; set; }
            public EchoCamp(string name, List<GameNPC> members, EchoCampType type)
            {
                Name = name;
                Members = members;
                Type = type;
                SpawnTime = GameLoop.GameLoopTime;
                LastActivityTime = GameLoop.GameLoopTime;

                // Create a unique ID based on name and approximate location
                if (members.Count > 0)
                {
                    var center = members[0];
                    Id = $"{name}_{center.CurrentZone?.ID ?? 0}_{(int)center.X}_{(int)center.Y}";
                }
                else
                {
                    Id = $"{name}_unknown";
                }
            }

            public bool Contains(GameNPC mob)
            {
                return Members.Contains(mob);
            }

            public void RecordKill(GameNPC mob)
            {
                if (Members.Contains(mob))
                {
                    KilledMobIds.Add(mob.InternalID);
                    LastActivityTime = GameLoop.GameLoopTime;
                }
            }

            public int GetKillProgress()
            {
                return KilledMobIds.Count;
            }

            public bool IsCleared()
            {
                return KilledMobIds.Count >= Members.Count;
            }

            public void UpdateActivityTime()
            {
                LastActivityTime = GameLoop.GameLoopTime;
            }
        }
    }
}
