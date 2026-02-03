using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;
using static DOL.GS.EchoService;

namespace Blackthorn.GS
{
    public class EchoCampNPC : GameNPC
    {
        public ushort AliveModel { get; set; }
        public EchoCamp Camp { get; set; }
        public GameNPC VisualMob { get; set; }

        // Track players who already received a blessing
        private readonly HashSet<string> m_BlessedPlayers = new();
        public bool DebugMode { get; set; } = false;
        public byte? DebugCampLevel { get; set; }

        private byte ScalingLevel => DebugCampLevel ?? Level;

        private static EchoService.EchoCamp CreateDebugCamp(byte level)
        {
            return new EchoService.EchoCamp(
                name: "[DEBUG CAMP]",
                members: new List<GameNPC>(),
                type: EchoCampType.PowerOverMana
            );
        }

        [CmdAttribute(
            "&echo",
            ePrivLevel.GM,
            "Echo Camp debugging commands",
            "/echo [command] - Use '/echo' to see all available commands")]
        public class EchoDebugCommand : ICommandHandler
        {
            public void OnCommand(GameClient client, string[] args)
            {
                var player = client.Player;

                // No subcommand - show help
                if (args.Length < 2)
                {
                    ShowHelp(player);
                    return;
                }

                string subCommand = args[1].ToLower();

                switch (subCommand)
                {
                    case "jump":
                        JumpToNearestCamp(player);
                        break;

                    case "jumpto":
                        JumpToCampByIndex(player, args);
                        break;

                    case "list":
                        ListActiveCamps(player);
                        break;

                    case "spawn":
                        SpawnDebugLostSoul(player, args);
                        break;

                    case "rotate":
                        HandleRotateCommand(player, args);
                        break;

                    case "reset":
                        ResetTargetedCamp(player);
                        break;

                    case "help":
                    default:
                        ShowHelp(player);
                        break;
                }
            }

            private void ShowHelp(GamePlayer player)
            {
                player.Out.SendMessage("═══════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Echo Camp Debug Commands:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("═══════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo - Shows this help menu", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo jump - Lists all active camps across ALL realms with detailed info", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo jumpto <index> - Teleports to a camp by its index from the jump list", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo list - Lists all active echo camps in your current region", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo spawn [level] - Spawns a debug Lost Soul at your location (optional level)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo rotate - Shows rotation command options", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo reset - Resets the kill progression of your targeted camp", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("═══════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            private void HandleRotateCommand(GamePlayer player, string[] args)
            {
                // If no subcommand, show rotate help
                if (args.Length < 3)
                {
                    ShowRotateHelp(player);
                    return;
                }

                string rotateTarget = args[2].ToLower();

                switch (rotateTarget)
                {
                    case "zone":
                        RotateCurrentZone(player);
                        break;

                    case "all":
                        RotateAllCamps(player);
                        break;

                    case "alb":
                    case "albion":
                        RotateRealmCamps(player, eRealm.Albion);
                        break;

                    case "mid":
                    case "midgard":
                        RotateRealmCamps(player, eRealm.Midgard);
                        break;

                    case "hib":
                    case "hibernia":
                        RotateRealmCamps(player, eRealm.Hibernia);
                        break;

                    default:
                        ShowRotateHelp(player);
                        break;
                }
            }

            private void ShowRotateHelp(GamePlayer player)
            {
                player.Out.SendMessage("╔═══════════════════════════════════════╗", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Echo Camp Rotation Commands:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("╚═══════════════════════════════════════╝", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo rotate zone - Rotates camps in your current zone", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo rotate all - Rotates all camps in all zones and regions", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo rotate alb - Rotates all camps in Albion", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo rotate mid - Rotates all camps in Midgard", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("/echo rotate hib - Rotates all camps in Hibernia", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("╚═══════════════════════════════════════╝", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            private void RotateAllCamps(GamePlayer player)
            {
                player.Out.SendMessage("Rotating ALL echo camps in all zones...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                int totalRemoved = 0;
                int totalSpawned = 0;
                int zonesProcessed = 0;

                // Get all zones with camps
                var zonesToProcess = EchoService.Instance.ZoneCamps.Keys.ToList();

                foreach (var zoneId in zonesToProcess)
                {
                    // Remove existing camps
                    if (EchoService.Instance.EchoedCamps.TryGetValue(zoneId, out var camps))
                    {
                        int removed = camps.Count;
                        var campsToRemove = camps.ToList();

                        foreach (var camp in campsToRemove)
                        {
                            EchoService.Instance.DespawnCamp(zoneId, camp);
                        }

                        totalRemoved += removed;
                    }

                    // Spawn new camps
                    int beforeCount = EchoService.Instance.EchoedCamps.TryGetValue(zoneId, out var newCamps) ? newCamps.Count : 0;
                    EchoService.Instance.RotateSingleZone(zoneId);
                    int afterCount = EchoService.Instance.EchoedCamps.TryGetValue(zoneId, out newCamps) ? newCamps.Count : 0;

                    totalSpawned += afterCount;
                    zonesProcessed++;
                }

                player.Out.SendMessage($"Rotation complete: Processed {zonesProcessed} zones, removed {totalRemoved} camps, spawned {totalSpawned} new camps", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            private void RotateRealmCamps(GamePlayer player, eRealm realm)
            {
                string realmName = realm.ToString();
                player.Out.SendMessage($"Rotating all {realmName} echo camps...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                int totalRemoved = 0;
                int totalSpawned = 0;
                int zonesProcessed = 0;

                // Get all zones with camps
                var zonesToProcess = EchoService.Instance.ZoneCamps.Keys.ToList();

                foreach (var zoneId in zonesToProcess)
                {
                    var zone = WorldMgr.GetZone(zoneId);
                    if (zone == null) continue;

                    // Check if this zone belongs to the target realm
                    eRealm zoneRealm = BTUtils.GetRealmFromRegionId(zone.ZoneRegion.ID);
                    if (zoneRealm != realm) continue;

                    // Remove existing camps
                    if (EchoService.Instance.EchoedCamps.TryGetValue(zoneId, out var camps))
                    {
                        int removed = camps.Count;
                        var campsToRemove = camps.ToList();

                        foreach (var camp in campsToRemove)
                        {
                            EchoService.Instance.DespawnCamp(zoneId, camp);
                        }

                        totalRemoved += removed;
                    }

                    // Spawn new camps
                    int beforeCount = EchoService.Instance.EchoedCamps.TryGetValue(zoneId, out var newCamps) ? newCamps.Count : 0;
                    EchoService.Instance.RotateSingleZone(zoneId);
                    int afterCount = EchoService.Instance.EchoedCamps.TryGetValue(zoneId, out newCamps) ? newCamps.Count : 0;

                    totalSpawned += afterCount;
                    zonesProcessed++;
                }

                player.Out.SendMessage($"{realmName} rotation complete: Processed {zonesProcessed} zones, removed {totalRemoved} camps, spawned {totalSpawned} new camps", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            private void JumpToNearestCamp(GamePlayer player)
            {
                // Collect all active camps from ALL zones across ALL regions
                var allCamps = new List<dynamic>();

                // Iterate through all regions
                foreach (var region in WorldMgr.GetAllRegions())
                {
                    if (region == null || region.Zones == null)
                        continue;

                    foreach (var zone in region.Zones)
                    {
                        if (!EchoService.Instance.EchoedCamps.TryGetValue(zone.ID, out var camps) || camps.Count == 0)
                            continue;

                        foreach (var camp in camps)
                        {
                            if (camp.NPC == null || camp.NPC.ObjectState != GameObject.eObjectState.Active)
                                continue;

                            // Calculate remaining lifespan
                            long currentTime = DOL.GS.GameLoop.GameLoopTime;
                            long timeSinceSpawn = currentTime - camp.SpawnTime;
                            long baseExpiry = camp.SpawnTime + (30 * 60 * 1000); // 30 min base
                            long maxExpiry = camp.SpawnTime + (45 * 60 * 1000); // 45 min max
                            long combatExtendedExpiry = camp.LastActivityTime + (5 * 60 * 1000); // 5 min extension
                            long effectiveExpiry = Math.Min(maxExpiry, Math.Max(baseExpiry, combatExtendedExpiry));
                            long remainingMs = effectiveExpiry - currentTime;
                            int remainingMinutes = Math.Max(0, (int)(remainingMs / 1000 / 60));

                            // Determine if camp is active or stale
                            bool isInCombat = IsCampInActiveCombat(camp);
                            bool isStale = remainingMinutes <= 5 && !isInCombat;
                            string status = camp.IsCleared() ? "CLEARED" :
                                           isInCombat ? "COMBAT" :
                                           isStale ? "STALE" : "ACTIVE";

                            // Get mob level (from first member)
                            byte mobLevel = camp.Members.Count > 0 ? camp.Members[0].Level : (byte)0;

                            // Get realm name from the NPC
                            string realmName = camp.NPC.Realm switch
                            {
                                eRealm.Albion => "ALB",
                                eRealm.Midgard => "MID",
                                eRealm.Hibernia => "HIB",
                                _ => "NONE"
                            };

                            allCamps.Add(new
                            {
                                Camp = camp,
                                Zone = zone,
                                Region = region,
                                Distance = player.GetDistanceTo(camp.NPC),
                                MobLevel = mobLevel,
                                RemainingMinutes = remainingMinutes,
                                Status = status,
                                IsCleared = camp.IsCleared(),
                                Realm = realmName
                            });
                        }
                    }
                }

                if (allCamps.Count == 0)
                {
                    player.Out.SendMessage("No active echo camps found in any realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Sort by: Realm, then cleared last, then by distance
                allCamps = allCamps.OrderBy(c => c.Realm).ThenBy(c => c.IsCleared ? 1 : 0).ThenBy(c => c.Distance).ToList();

                // Store camp list in temp properties for jump functionality
                player.TempProperties.SetProperty("EchoCampJumpList", allCamps);

                // Display header
                player.Out.SendMessage("═══════════════════════════════════════════════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Active Echo Camps Across All Realms:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("═══════════════════════════════════════════════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                // Display each camp with clickable [JUMP] link
                string currentRealm = "";
                for (int i = 0; i < allCamps.Count; i++)
                {
                    var campInfo = allCamps[i];
                    var camp = campInfo.Camp;
                    var zone = campInfo.Zone;
                    var region = campInfo.Region;

                    // Show realm header when it changes
                    if (currentRealm != campInfo.Realm)
                    {
                        currentRealm = campInfo.Realm;
                        player.Out.SendMessage($"", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        player.Out.SendMessage($"─── {currentRealm} - {region.Description} ───", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }

                    int progress = camp.GetKillProgress();
                    int total = camp.Members.Count;
                    int distance = (int)campInfo.Distance;

                    string progressStr = campInfo.IsCleared ? "CLEARED" : $"{progress}/{total}";

                    // Create camp display line with index
                    string campLine = $"  [{i}] [{campInfo.Status}] {camp.Name} (Lv{campInfo.MobLevel}) - {progressStr} - {campInfo.RemainingMinutes}m left - {distance}u - {zone.Description}";

                    player.Out.SendMessage(campLine, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                player.Out.SendMessage("═══════════════════════════════════════════════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Total: {allCamps.Count} active camp(s) across all realms.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Use '/echo jumpto <number>' to teleport to any camp.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Example: /echo jumpto 0 (teleports to the first camp in the list)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            private bool IsCampInActiveCombat(EchoCamp camp)
            {
                // Check if any camp members are currently in combat
                foreach (var mob in camp.Members)
                {
                    if (mob != null && mob.IsAlive && mob.InCombat)
                    {
                        return true;
                    }
                }
                return false;
            }

            private void JumpToCampByIndex(GamePlayer player, string[] args)
            {
                if (args.Length < 3)
                {
                    player.Out.SendMessage("Usage: /echo jumpto <index>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage("Use '/echo jump' first to see the list of camps with their indices.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (!int.TryParse(args[2], out int index))
                {
                    player.Out.SendMessage("Invalid index. Please provide a number.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var allCamps = player.TempProperties.GetProperty<List<dynamic>>("EchoCampJumpList");

                if (allCamps == null)
                {
                    player.Out.SendMessage("No camp list found. Use '/echo jump' first to see available camps.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (index < 0 || index >= allCamps.Count)
                {
                    player.Out.SendMessage($"Invalid camp index. Please choose a number between 0 and {allCamps.Count - 1}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var selectedCampInfo = allCamps[index];
                var camp = selectedCampInfo.Camp;

                // Teleport player to the selected camp
                player.MoveTo(camp.NPC.CurrentRegionID, camp.NPC.X, camp.NPC.Y, camp.NPC.Z, camp.NPC.Heading);
                player.Out.SendMessage($"Teleported to camp '{camp.Name}' ({camp.GetKillProgress()}/{camp.Members.Count} cleared)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            private void OnCampSelectionResponse(GamePlayer player, byte response)
            {
                // Response is the index of the selected option (0-based)
                var allCamps = player.TempProperties.GetProperty<List<dynamic>>("EchoCampJumpList");

                if (allCamps == null || response >= allCamps.Count)
                {
                    player.Out.SendMessage("Invalid camp selection.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var selectedCampInfo = allCamps[response];
                var camp = selectedCampInfo.Camp;

                // Teleport player to the selected camp
                player.MoveTo(camp.NPC.CurrentRegionID, camp.NPC.X, camp.NPC.Y, camp.NPC.Z, camp.NPC.Heading);
                player.Out.SendMessage($"Teleported to camp '{camp.Name}' ({camp.GetKillProgress()}/{camp.Members.Count} cleared)", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                // Clean up temp property
                player.TempProperties.RemoveProperty("EchoCampJumpList");
            }

            private void ListActiveCamps(GamePlayer player)
            {
                var region = player.CurrentRegion;
                if (region == null)
                {
                    player.Out.SendMessage("Error: Could not determine your current region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                player.Out.SendMessage($"═══════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Active Echo Camps in Region {region.ID} ({region.Description}):", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"═══════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                int totalCamps = 0;
                foreach (var zone in region.Zones)
                {
                    if (!EchoService.Instance.EchoedCamps.TryGetValue(zone.ID, out var camps) || camps.Count == 0)
                        continue;

                    var activeCamps = camps.Where(c => c.NPC != null && c.NPC.ObjectState == GameObject.eObjectState.Active).ToList();

                    if (activeCamps.Count == 0)
                        continue;

                    player.Out.SendMessage($"Zone {zone.ID} ({zone.Description}): {activeCamps.Count} camp(s)", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    foreach (var camp in activeCamps)
                    {
                        int progress = camp.GetKillProgress();
                        int total = camp.Members.Count;
                        string status = camp.IsCleared() ? "CLEARED" : $"{progress}/{total}";
                        int distance = (int)player.GetDistanceTo(camp.NPC);

                        player.Out.SendMessage($"  - {camp.Name} [{status}] - {distance} units away - Type: {camp.Type}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }

                    totalCamps += activeCamps.Count;
                }

                if (totalCamps == 0)
                {
                    player.Out.SendMessage("No active echo camps found in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"═══════════════════════════════════════", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"Total: {totalCamps} active camp(s)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            private void SpawnDebugLostSoul(GamePlayer player, string[] args)
            {
                byte level = player.Level;
                if (args.Length > 2 && byte.TryParse(args[2], out var parsed))
                    level = parsed;

                var npc = new EchoCampNPC
                {
                    Name = "[DEBUG] Lost Soul",
                    Model = 822,
                    AliveModel = 48,
                    Level = level,
                    DebugMode = true,
                    DebugCampLevel = level,
                    Camp = CreateDebugCamp(level),

                    CurrentRegionID = player.CurrentRegionID,
                    X = player.X,
                    Y = player.Y,
                    Z = player.Z,
                    Heading = player.Heading,
                    Realm = player.Realm,
                    Flags = GameNPC.eFlags.PEACE
                };

                npc.SetOwnBrain(new EchoCampNPC.EchoCampNPCBrain());
                npc.AddToWorld();

                player.Out.SendMessage($"Spawned debug Echo NPC at level {level}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            private void RotateCurrentZone(GamePlayer player)
            {
                var zone = player.CurrentZone;
                if (zone == null)
                {
                    player.Out.SendMessage("Error: Could not determine your current zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Check if this zone is valid for camps (was included in ScanForCamps)
                if (!EchoService.Instance.ZoneCamps.ContainsKey(zone.ID))
                {
                    player.Out.SendMessage($"Zone {zone.ID} ({zone.Description}) is not configured for echo camps (dungeon, battleground, or no valid camps found).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Remove all camps in this zone
                if (EchoService.Instance.EchoedCamps.TryGetValue(zone.ID, out var camps))
                {
                    int removedCount = camps.Count;
                    var campsToRemove = camps.ToList(); // Create a copy to avoid modification during iteration

                    foreach (var camp in campsToRemove)
                    {
                        EchoService.Instance.DespawnCamp(zone.ID, camp);
                    }

                    player.Out.SendMessage($"Removed {removedCount} camp(s) from zone {zone.ID} ({zone.Description})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"No camps found in zone {zone.ID} ({zone.Description})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                // Force a rotation to spawn new camps ONLY in this zone
                player.Out.SendMessage("Forcing camp rotation for current zone...", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                EchoService.Instance.RotateSingleZone(zone.ID);

                // Check results
                if (EchoService.Instance.EchoedCamps.TryGetValue(zone.ID, out var newCamps))
                {
                    player.Out.SendMessage($"Spawned {newCamps.Count} new camp(s) in zone {zone.ID}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"No new camps spawned in zone {zone.ID}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            private void ResetTargetedCamp(GamePlayer player)
            {
                if (player.TargetObject is not EchoCampNPC npc)
                {
                    player.Out.SendMessage("You must target a Lost Soul NPC to reset its camp.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (npc.Camp == null)
                {
                    player.Out.SendMessage("This NPC has no associated camp.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                var camp = npc.Camp;
                int previousProgress = camp.GetKillProgress();

                // Reset the camp progression
                camp.KilledMobIds.Clear();
                camp.UpdateActivityTime();
                camp.CompletedAndAwaitingRemoval = false; // Reset the removal flag

                // Reset NPC model if it was cleared
                if (npc.Model == npc.AliveModel)
                {
                    npc.Model = 822; // Reset to ghost form
                    foreach (GamePlayer pl in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        pl.Out.SendModelChange(npc, npc.Model);
                    }
                }

                player.Out.SendMessage($"Reset camp '{camp.Name}' (was {previousProgress}/{camp.Members.Count}, now 0/{camp.Members.Count})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        // Keep the old echospawn command for backwards compatibility
        [CmdAttribute(
            "&echospawn",
            ePrivLevel.GM,
            "Spawn a debug Echo NPC (legacy - use /echo spawn instead)",
            "/echospawn <level>")]
        public class EchoSpawnCommand : ICommandHandler
        {
            public void OnCommand(GameClient client, string[] args)
            {
                var player = client.Player;

                byte level = player.Level;
                if (args.Length > 1 && byte.TryParse(args[1], out var parsed))
                    level = parsed;

                var npc = new EchoCampNPC
                {
                    Name = "[DEBUG] Lost Soul",
                    Model = 822,
                    AliveModel = 48,
                    Level = level,
                    DebugMode = true,
                    DebugCampLevel = level,
                    Camp = CreateDebugCamp(level),

                    CurrentRegionID = player.CurrentRegionID,
                    X = player.X,
                    Y = player.Y,
                    Z = player.Z,
                    Heading = player.Heading,
                    Realm = player.Realm,
                    Flags = GameNPC.eFlags.PEACE
                };

                npc.SetOwnBrain(new EchoCampNPC.EchoCampNPCBrain());
                npc.AddToWorld();

                player.Out.SendMessage(
                    $"Spawned debug Echo NPC at camp level {level}.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }
        }

        public override bool Interact(GamePlayer player)
        {
            if (Camp != null)
            {
                Camp.UpdateActivityTime();
            }

            if (DebugMode)
            {
                Model = AliveModel; // force "cleared" state
            }

            // SAFETY CHECK
            if (Camp == null || Camp.Members == null)
            {
                player.Out.SendMessage(
                    "The lost soul seems confused and does not respond.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return true;
            }

            // CAMP NOT CLEARED YET
            if (Model != AliveModel)
            {
                int killCount = Camp.GetKillProgress();
                int size = Camp.Members.Count;

                if (Camp.IsCleared())
                {
                    NotifyItsOver();
                }
                else
                {
                    string mobName = Camp.Name;

                    player.Out.SendMessage(
                        $"The haunting power of the curse continues to have a hold over me: {mobName} ({killCount} / {size})",
                        eChatType.CT_ScreenCenter_And_CT_System,
                        eChatLoc.CL_SystemWindow);
                }

                // Count remaining alive mobs for the walk behavior
                int aliveCount = Camp.Members.Count(m => m.IsAlive);
                if (aliveCount < 3)
                {
                    foreach (GameNPC onpc in Camp.Members)
                    {
                        if (onpc.IsAlive)
                            onpc.WalkTo(this, onpc.MaxSpeedBase);
                    }
                }

                return true;
            }

            // CAMP CLEARED Ã¯Â¿Â½ OFFER BLESSING OPTIONS
            if (!DebugMode && m_BlessedPlayers.Contains(player.InternalID))
            {
                SayTo(player, "I have already given you my blessing. May it serve you well.");
                return true;
            }

            player.Out.SendMessage(
                "My soul is free, thanks to you.\n" +
                "Please, take one of my blessings:\n\n" +
                "[Echo's Serenity] Power Regeneration.\n" +
                "[Echo's Emendation] Health Regeneration.\n" +
                "[Echo's Fury] Additional Melee Damage.\n" +
                "[Echo's Thorn] Damage Shield\n" +
                "[Echo's Siphon] Lifetap Proc.\n" +
                "[Echo's Ruin] Direct Damage Proc.\n\n",

                eChatType.CT_Say,
                eChatLoc.CL_PopupWindow);

            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player)
                return false;

            TurnTo(player.X, player.Y);

            if (Camp != null)
            {
                Camp.UpdateActivityTime();
            }

            if (!DebugMode && m_BlessedPlayers.Contains(player.InternalID))
            {
                SayTo(player, "I have already given you my blessing.");
                return true;
            }

            if (text == "jump" && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                var alive = Camp.Members.Where(a => a.IsAlive).ToList();
                SayTo(player, $"There are {Camp.Members.Count} monsters inside this camp, {alive.Count} are alive. Porting you to a random one");
                if (alive.Count == 0)
                {
                    SayTo(player, $"There are none alive!");
                }
                else
                {
                    var rnd = alive[Util.Random(0, alive.Count - 1)];
                    player.MoveTo(rnd.CurrentRegionID, rnd.X, rnd.Y, rnd.Z, rnd.Heading);
                }
            }

            TargetObject = player;

            Spell chosenSpell = null;

            switch (text)
            {
                case "Echo's Serenity":
                    SayTo(player, "May your power never wane.");
                    chosenSpell = EchosSerenity(player);
                    break;

                case "Echo's Fury":
                    SayTo(player, "Strike true, with my gratitude.");
                    chosenSpell = EchosFury(player);
                    break;

                case "Echo's Emendation":
                    SayTo(player, "May your wounds fade like my sorrow.");
                    chosenSpell = EchosEmendation(player);
                    break;

                case "Echo's Thorn":
                    SayTo(player, "Let your enemies cruelty turn upon them.");
                    chosenSpell = EchosThorn(player);
                    break;

                case "Echo's Siphon":
                    chosenSpell = EchosSiphon(player);
                    if (chosenSpell == null)
                    {
                        // NPC is too weak to cast Echo's Siphon (below level 10)
                        SayTo(player, "I am too weak to give you this blessing, please choose another.");
                        return true; // Exit early without flagging player as blessed
                    }
                    SayTo(player, "Steal thy essence.");
                    break;

                case "Echo's Ruin":
                    SayTo(player, "May your weapons cause ruin");
                    chosenSpell = EchosRuin(player);
                    break;


            }

            // Cast on player
            CastSpell(chosenSpell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));

            // Cast on pet if one exists
            ApplyBuffToPet(player, chosenSpell);

            // Lock player out after choice
            if (!DebugMode)
            {
                m_BlessedPlayers.Add(player.InternalID);
            }

            // Mark camp for removal - 30 seconds after last player interaction
            if (Camp != null && !DebugMode)
            {
                Camp.CompletedAndAwaitingRemoval = true;
                Camp.UpdateActivityTime(); // Update to track when the last interaction happened
            }

            return true;
        }

        private void ApplyBuffToPet(GamePlayer player, Spell spell)
        {
            if (player.ControlledBrain?.Body is GameLiving pet && pet.IsAlive)
            {
                TargetObject = pet;
                CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));
            }
        }

        public override void Delete()
        {
            if (VisualMob != null && VisualMob.ObjectState == eObjectState.Active)
            {
                VisualMob.RemoveFromWorld();
                VisualMob = null;
            }

            //Clean up event handlers
            if (Camp != null)
            {
                foreach (var mob in Camp.Members)
                {
                    GameEventMgr.RemoveHandler(mob, GameLivingEvent.Dying, new DOLEventHandler(EchoService.Instance.OnCampMobDying));
                }
            }

            Camp = null;
            base.Delete();
        }

        // ================= SPELLS =================
        private Spell EchosSerenity(GamePlayer player)
        {
            byte camplevel = ScalingLevel;

            // Define level thresholds and corresponding spell IDs for Echo's Fury
            int spellID;
            if (camplevel >= 45)
                spellID = 700025;
            else if (camplevel >= 35)
                spellID = 700024;
            else if (camplevel >= 25)
                spellID = 700023;
            else if (camplevel >= 15)
                spellID = 700022;
            else // (camplevel >= 5)
                spellID = 700021;

            // Load the spell from the database
            var dbSpell = GameServer.Database.SelectObject<DbSpell>(DB.Column("SpellID").IsEqualTo(spellID));
            if (dbSpell == null)
            {
                Console.WriteLine($"ERROR: Echo's Serenity spell ID {spellID} not found in database for level {camplevel}");
                return null;
            }

            Spell spell = new Spell(dbSpell, 50);
            return spell;
        }

        private Spell EchosEmendation(GamePlayer player)
        {
            byte camplevel = ScalingLevel;

            // Define level thresholds and corresponding spell IDs for Echo's Fury
            int spellID;
            if (camplevel >= 45)
                spellID = 700030;
            else if (camplevel >= 35)
                spellID = 700029;
            else if (camplevel >= 25)
                spellID = 700028;
            else if (camplevel >= 15)
                spellID = 700027;
            else // (camplevel >= 5)
                spellID = 700026;

            // Load the spell from the database
            var dbSpell = GameServer.Database.SelectObject<DbSpell>(DB.Column("SpellID").IsEqualTo(spellID));
            if (dbSpell == null)
            {
                Console.WriteLine($"ERROR: Echo's Emendation spell ID {spellID} not found in database for level {camplevel}");
                return null;
            }

            Spell spell = new Spell(dbSpell, 50);
            return spell;
        }

        private Spell EchosFury(GamePlayer player)
        {
            byte camplevel = ScalingLevel;

            // Define level thresholds and corresponding spell IDs for Echo's Fury
            int spellID;
            if (camplevel >= 44)
                spellID = 700020;
            else if (camplevel >= 36)
                spellID = 700019;
            else if (camplevel >= 28)
                spellID = 700018;
            else if (camplevel >= 20)
                spellID = 700017;
            else if (camplevel >= 15)
                spellID = 700016;
            else if (camplevel >= 12)
                spellID = 700015;
            else if (camplevel >= 8)
                spellID = 700014;
            else // camplevel >= 5
                spellID = 700013;

            // Load the spell from the database
            var dbSpell = GameServer.Database.SelectObject<DbSpell>(DB.Column("SpellID").IsEqualTo(spellID));
            if (dbSpell == null)
            {
                Console.WriteLine($"ERROR: Echo's Fury spell ID {spellID} not found in database for level {camplevel}");
                return null;
            }

            Spell spell = new Spell(dbSpell, 50);
            return spell;
        }

        private Spell EchosThorn(GamePlayer player)
        {
            byte camplevel = ScalingLevel;

            // Define level thresholds and corresponding spell IDs for Echo's Fury
            int spellID;
            if (camplevel >= 45)
                spellID = 700035;
            else if (camplevel >= 35)
                spellID = 700034;
            else if (camplevel >= 25)
                spellID = 700033;
            else if (camplevel >= 15)
                spellID = 700032;
            else // camplevel >= 5
                spellID = 700031;

            // Load the spell from the database
            var dbSpell = GameServer.Database.SelectObject<DbSpell>(DB.Column("SpellID").IsEqualTo(spellID));
            if (dbSpell == null)
            {
                Console.WriteLine($"ERROR: Echo's Thorn spell ID {spellID} not found in database for level {camplevel}");
                return null;
            }

            Spell spell = new Spell(dbSpell, 50);
            return spell;
        }

        private Spell EchosRuin(GamePlayer player)
        {
            byte camplevel = ScalingLevel;

            // Define level thresholds and corresponding spell IDs for Echo's Ruin
            int spellID;
            if (camplevel >= 44)
                spellID = 700012;
            else if (camplevel >= 38)
                spellID = 700011;
            else if (camplevel >= 32)
                spellID = 700010;
            else if (camplevel >= 24)
                spellID = 700009;
            else if (camplevel >= 18)
                spellID = 700008;
            else if (camplevel >= 12)
                spellID = 700007;
            else // camplevel >= 5
                spellID = 700006;

            // Load the spell from the database
            var dbSpell = GameServer.Database.SelectObject<DbSpell>(DB.Column("SpellID").IsEqualTo(spellID));
            if (dbSpell == null)
            {
                Console.WriteLine($"ERROR: Echo's Ruin spell ID {spellID} not found in database for level {camplevel}");
                return null;
            }

            Spell spell = new Spell(dbSpell, 50);
            return spell;
        }

        private Spell EchosSiphon(GamePlayer player)
        {
            byte camplevel = ScalingLevel;

            // Echo's Siphon is only available at level 10+
            if (camplevel < 10)
                return null;

            // Define level thresholds and corresponding spell IDs for Echo's Siphon
            int spellID;
            if (camplevel >= 48)
                spellID = 700005;
            else if (camplevel >= 40)
                spellID = 700004;
            else if (camplevel >= 30)
                spellID = 700003;
            else if (camplevel >= 20)
                spellID = 700002;
            else // camplevel >= 10
                spellID = 700001;

            // Load the spell from the database
            var dbSpell = GameServer.Database.SelectObject<DbSpell>(DB.Column("SpellID").IsEqualTo(spellID));
            if (dbSpell == null)
            {
                Console.WriteLine($"ERROR: Echo's Siphon spell ID {spellID} not found in database for level {camplevel}");
                return null;
            }

            Spell spell = new Spell(dbSpell, 50);
            return spell;
        }

        // ================= CAMP END =================


        public void NotifyItsOver()
        {
            foreach (GamePlayer pl in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                pl.Out.SendSpellEffectAnimation(this, this, 1315, 0, false, 1);
                pl.Out.SendMessage(
                    $"{Name} yells, The curse is lifted! My soul is my own again!",
                    eChatType.CT_System,
                    eChatLoc.CL_ChatWindow);
            }

            // Broadcast to entire zone
            try
            {
                BroadcastCampCleared();
            }
            catch (Exception ex)
            {
                // Log error but don't let it break the camp completion
                Console.WriteLine($"Error broadcasting camp cleared: {ex.Message}");
            }

            Model = AliveModel;

            // Remove visual corpse immediately
            if (VisualMob != null && VisualMob.ObjectState == eObjectState.Active)
            {
                VisualMob.RemoveFromWorld();
                VisualMob = null;
            }

            // Note: Camp will now despawn 30 seconds after the last player interaction
            // This is handled by the CheckInactiveCamps method in EchoService
        }

        private void BroadcastCampCleared()
        {
            if (Camp?.Members == null || Camp.Members.Count == 0)
                return;

            var zone = CurrentZone;
            if (zone == null)
                return;

            var players = zone.GetPlayersOfZone();
            if (players.Count == 0)
                return;

            const int BROADCAST_RADIUS = 45000; // Only notify players within 15000 units

            string msg = "A curse has been lifted, a Lost Soul has been set free!";

            foreach (var player in players)
            {
                // Check if player is in the same zone
                if (player.CurrentZone?.ID != zone.ID)
                    continue;

                // Check if player is within broadcast radius of the camp
                double distance = player.GetDistanceTo(this);
                if (distance > BROADCAST_RADIUS)
                    continue;

                // Player is close enough - send the message
                player.Out.SendMessage(msg, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(msg, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
            }
        }

        public class EchoCampNPCBrain : StandardMobBrain { }
    }
}