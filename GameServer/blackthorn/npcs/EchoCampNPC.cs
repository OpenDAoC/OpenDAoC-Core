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
                player.Out.SendMessage("/echo jump - Teleports you to the nearest active camp in your zone", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                var zone = player.CurrentZone;
                if (zone == null)
                {
                    player.Out.SendMessage("Error: Could not determine your current zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Get all active camps in this zone
                if (!EchoService.Instance.EchoedCamps.TryGetValue(zone.ID, out var camps) || camps.Count == 0)
                {
                    player.Out.SendMessage("No active echo camps found in your current zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                // Find the nearest camp with a valid NPC
                EchoCamp nearestCamp = null;
                double nearestDistance = double.MaxValue;

                foreach (var camp in camps)
                {
                    if (camp.NPC != null && camp.NPC.ObjectState == GameObject.eObjectState.Active)
                    {
                        double distance = player.GetDistanceTo(camp.NPC);
                        if (distance < nearestDistance)
                        {
                            nearestDistance = distance;
                            nearestCamp = camp;
                        }
                    }
                }

                if (nearestCamp == null)
                {
                    player.Out.SendMessage("No valid camp NPCs found in your zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                player.MoveTo(nearestCamp.NPC.CurrentRegionID, nearestCamp.NPC.X, nearestCamp.NPC.Y, nearestCamp.NPC.Z, nearestCamp.NPC.Heading);
                player.Out.SendMessage($"Teleported to camp '{nearestCamp.Name}' ({nearestCamp.GetKillProgress()}/{nearestCamp.Members.Count} cleared)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                    chosenSpell = PowerRegenBuff(player);
                    break;

                case "Echo's Fury":
                    SayTo(player, "Strike true, with my gratitude.");
                    chosenSpell = DamageAddBuff(player);
                    break;

                case "Echo's Emendation":
                    SayTo(player, "May your wounds fade like my sorrow.");
                    chosenSpell = HealthRegenBuff(player);
                    break;

                case "Echo's Thorn":
                    SayTo(player, "Let your enemies cruelty turn upon them.");
                    chosenSpell = DamageShieldBuff(player);
                    break;

                case "Echo's Siphon":
                    SayTo(player, "May your enemies life sustain you.");
                    chosenSpell = LifetapProcBuff(player);
                    break;

                case "Echo's Ruin":
                    SayTo(player, "All things must end.");
                    chosenSpell = DirectDamageProcBuff(player);
                    break;

                default:
                    return false;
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

        /// <summary>
        /// Generates a safe, unique SpellID by checking if the ID is already in use.
        /// If collision detected, increments until a free ID is found.
        /// </summary>
        private int GenerateSafeSpellID(int baseID, byte level, string spellName)
        {
            int dynamicSpellID = baseID + (level * 100);
            int attempts = 0;
            const int MAX_ATTEMPTS = 100;

            // Check if this SpellID already exists
            while (attempts < MAX_ATTEMPTS)
            {
                var existingSpell = SkillBase.GetSpellByID(dynamicSpellID);

                if (existingSpell == null)
                {
                    // ID is available
                    if (attempts > 0)
                    {
                        // Log if we had to increment to find a free ID
                        Console.WriteLine($"Echo Camp: SpellID collision detected for {spellName} at level {level}. Using ID {dynamicSpellID} instead of {baseID + (level * 100)}");
                    }
                    return dynamicSpellID;
                }

                // Check if the existing spell is one of ours (same name and level)
                if (existingSpell.Name == spellName && existingSpell.Level == level)
                {
                    // This is our spell from a previous creation, safe to reuse
                    return dynamicSpellID;
                }

                // Collision with a different spell, try next ID
                dynamicSpellID++;
                attempts++;
            }

            // Fallback: use a high range to avoid most conflicts
            int fallbackID = 99900 + (level * 100) + (baseID % 10);
            Console.WriteLine($"Echo Camp WARNING: Could not find safe SpellID for {spellName} level {level} after {MAX_ATTEMPTS} attempts. Using fallback ID {fallbackID}");
            return fallbackID;
        }

        private readonly Dictionary<byte, Spell> m_PowerRegenBuffs = new();
        private Spell PowerRegenBuff(GamePlayer player)

        {
            byte camplevel = ScalingLevel;

            if (m_PowerRegenBuffs.TryGetValue(camplevel, out var s))
                return s;

            // Generate safe unique SpellID
            int dynamicSpellID = GenerateSafeSpellID(99002, camplevel, "Echo's Vigor");

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(1, camplevel / 10),
                ClientEffect = 980,
                Icon = 980,
                Name = "Echo's Vigor",
                Range = 1500,
                SpellID = dynamicSpellID,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.PowerRegenBuff.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            Spell pom = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, pom);
            return m_PowerRegenBuffs[camplevel] = pom;
        }

        private readonly Dictionary<byte, Spell> m_damageAddBuffs = new();
        private Spell DamageAddBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_damageAddBuffs.TryGetValue(camplevel, out var s))
                return s;

            int dynamicSpellID = GenerateSafeSpellID(99001, camplevel, "Echo's Fury");

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Damage = Math.Max(2, camplevel / 5),
                ClientEffect = 18,
                Icon = 18,
                Name = "Echo's Fury",
                Range = 1500,
                SpellID = dynamicSpellID,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.DamageAdd.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell dab = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, dab);
            return m_damageAddBuffs[camplevel] = dab;
        }

        private readonly Dictionary<byte, Spell> m_HealthRegenBuffs = new();
        private Spell HealthRegenBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_HealthRegenBuffs.TryGetValue(camplevel, out var s))
                return s;

            int dynamicSpellID = GenerateSafeSpellID(99003, camplevel, "Echo's Emendation");

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(2, camplevel / 3),
                Frequency = 20,
                ClientEffect = 4915,
                Icon = 4915,
                Name = "Echo's Emendation",
                Range = 1500,
                SpellID = dynamicSpellID,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.HealthRegenBuff.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            Spell hot = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, hot);
            return m_HealthRegenBuffs[camplevel] = hot;
        }

        private readonly Dictionary<byte, Spell> m_lifetapProcBuff = new();
        private Spell LifetapProcBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_lifetapProcBuff.TryGetValue(camplevel, out var s))
                return s;
            Spell procSpell = LifetapProcSpell(player);

            int dynamicSpellID = GenerateSafeSpellID(99004, camplevel, "Echo's Siphon");

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Frequency = 30,             //proc chance %
                Value = procSpell.ID,       //hook to proc spell
                ClientEffect = 9626,
                Icon = 9626,
                Name = "Echo's Siphon",
                Range = 1500,
                SpellID = dynamicSpellID,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.OffensiveProc.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell ltb = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, ltb);
            return m_lifetapProcBuff[camplevel] = ltb;
        }

        private readonly Dictionary<byte, Spell> m_lifetapProcSpell = new();
        private Spell LifetapProcSpell(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_lifetapProcSpell.TryGetValue(camplevel, out var s))
                return s;

            int dynamicSpellID = GenerateSafeSpellID(99005, camplevel, "Echo's Siphon Proc");

            // Calculate damage: minimum 5, scales from 5 at level 5 to 78 at level 50
            // Formula: 5 + ((level - 5) * (73 / 45))
            // Level 5: 5 damage
            // Level 10: 5 + (5 * 1.622) = ~13 damage
            // Level 25: 5 + (20 * 1.622) = ~37 damage
            // Level 50: 5 + (45 * 1.622) = 78 damage
            double baseDamage = 5;
            if (camplevel > 5)
            {
                baseDamage = 5 + ((camplevel - 5) * (73.0 / 45.0));
            }
            double finalDamage = Math.Max(5, baseDamage);

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 0,
                Damage = finalDamage,
                Value = -100,
                ClientEffect = 10081,
                Icon = 10081,
                Name = "Echo's Siphon Proc",
                Range = 300,
                SpellID = dynamicSpellID,
                LifeDrainReturn = 50,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.Lifedrain.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell ltp = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, ltp);
            return m_lifetapProcSpell[camplevel] = ltp;
        }

        private readonly Dictionary<byte, Spell> m_damageShieldBuffs = new();
        private Spell DamageShieldBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_damageShieldBuffs.TryGetValue(camplevel, out var s))
                return s;

            int dynamicSpellID = GenerateSafeSpellID(99006, camplevel, "Echo's Thorn");

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Damage = Math.Max(0.1, (camplevel - 5) / 45.0) * 12.8,
                ClientEffect = 5277,
                Icon = 5277,
                Name = "Echo's Thorn",
                SpellID = dynamicSpellID,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.DamageShield.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell dsb = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, dsb);
            return m_damageShieldBuffs[camplevel] = dsb; // Fixed: was m_damageAddBuffs
        }

        private readonly Dictionary<byte, Spell> m_DirectDamageProcBuff = new();
        private Spell DirectDamageProcBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_DirectDamageProcBuff.TryGetValue(camplevel, out var s))
                return s;
            Spell procSpellDD = DirectDamageProcSpell(player);

            int dynamicSpellID = GenerateSafeSpellID(99007, camplevel, "Echo's Ruin");

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Frequency = 25,             //proc chance %
                Value = procSpellDD.ID,       //hook to proc spell
                ClientEffect = 1568,
                Icon = 14877,
                Name = "Echo's Ruin",
                Range = 1500,
                SpellID = dynamicSpellID,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.OffensiveProc.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell dds = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, dds);
            return m_DirectDamageProcBuff[camplevel] = dds; // Fixed: was m_damageAddBuffs
        }

        private readonly Dictionary<byte, Spell> m_DirectDamageProcSpell = new();
        private Spell DirectDamageProcSpell(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_DirectDamageProcSpell.TryGetValue(camplevel, out var s))
                return s;

            int dynamicSpellID = GenerateSafeSpellID(99008, camplevel, "Echo's Ruin Proc");

            // Calculate damage: minimum 5, scales from 5 at level 1 to 120 at level 50
            // For levels 1-5: 5 damage
            // For levels 6-50: scales from ~7 to 120
            double baseDamage = 5;
            if (camplevel > 5)
            {
                baseDamage = 5 + ((camplevel - 5) * (115.0 / 45.0));
            }
            double finalDamage = Math.Max(5, baseDamage);

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 3,
                Duration = 0,
                Damage = finalDamage,
                Range = 300,
                ClientEffect = 7509,
                Icon = 7509,
                Name = "Echo's Ruin Proc",
                SpellID = dynamicSpellID,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.DirectDamage.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell ddp = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, ddp);
            return m_DirectDamageProcSpell[camplevel] = ddp;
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

            const int BROADCAST_RADIUS = 15000; // Only notify players within 15000 units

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