using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&mobstats",
        ePrivLevel.GM,
        "Commands for monitoring mob death analytics",
        "/mobstats stats - Show system statistics",
        "/mobstats zone <id> - Show rare mobs in zone",
        "/mobstats check <name> - Check if mob is rare",
        "/mobstats refresh - Force cache refresh",
        "/mobstats clear - Clear all tracking data")]
    public class MobStatsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (!Properties.MOB_DEATH_TRACKING_ENABLED)
            {
                client.Out.SendMessage("Mob death tracking is disabled. Enable MOB_DEATH_TRACKING_ENABLED to use this command.", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            
            if (!MobDeathTrackingService.IsInitialized)
            {
                client.Out.SendMessage("Mob death tracking service is not initialized.", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLower())
            {
                case "stats":
                    ShowStatistics(client);
                    break;
                case "zone":
                    ShowZoneRareMobs(client, args);
                    break;
                case "check":
                    CheckMobRarity(client, args);
                    break;
                case "refresh":
                    ForceRefresh(client);
                    break;
                case "clear":
                    ClearTrackingData(client);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private void ShowStatistics(GameClient client)
        {
            client.Out.SendMessage("=== Mob Death Tracking Statistics ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            string stats = MobDeathTrackingService.GetStatistics();
            client.Out.SendMessage(stats, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            client.Out.SendMessage($"Rolling Window: {Properties.MOB_DEATH_WINDOW_DAYS} days", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Rare Mob Percentile: Bottom {Properties.EXPLORATION_RARE_MOB_PERCENTILE}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Exploration Drops: {(Properties.EXPLORATION_RARE_MOB_ONLY ? "Rare mobs only" : "All mobs")}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            DateTime windowStart = MobDeathTrackingService.TrackingWindowStart;
            client.Out.SendMessage($"Window Start: {windowStart:yyyy-MM-dd} (tracking last {Properties.MOB_DEATH_WINDOW_DAYS} days)", 
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ShowZoneRareMobs(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                // If no zone ID provided, try to use player's current zone
                if (client.Player.CurrentZone != null)
                {
                    ShowZoneMobs(client, client.Player.CurrentZone.ID);
                }
                else
                {
                    client.Out.SendMessage("Usage: /mobstats zone <id> or be in a zone", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                return;
            }

            if (ushort.TryParse(args[2], out ushort zoneId))
            {
                ShowZoneMobs(client, zoneId);
            }
            else
            {
                client.Out.SendMessage("Invalid zone ID. Please provide a numeric zone ID.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void ShowZoneMobs(GameClient client, ushort zoneId)
        {
            var rareMobs = MobDeathTrackingService.GetRareMobsInZone(zoneId);
            
            client.Out.SendMessage($"=== Rare Mobs in Zone {zoneId} ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (rareMobs.Count == 0)
            {
                client.Out.SendMessage("No rare mobs identified in this zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage($"Found {rareMobs.Count} rare mob types:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                int count = 0;
                foreach (string mobName in rareMobs)
                {
                    count++;
                    client.Out.SendMessage($"  {count}. {mobName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    
                    // Limit output to prevent spam
                    if (count >= 20)
                    {
                        client.Out.SendMessage($"  ... and {rareMobs.Count - count} more", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        break;
                    }
                }
            }
        }

        private void CheckMobRarity(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                // Check targeted mob if no name provided
                GameNPC targetMob = client.Player.TargetObject as GameNPC;
                if (targetMob != null && targetMob.CurrentZone != null)
                {
                    CheckMob(client, targetMob.Name, targetMob.CurrentZone.ID);
                }
                else
                {
                    client.Out.SendMessage("Usage: /mobstats check <name> or target a mob", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                return;
            }

            // Get mob name from remaining args
            string mobName = string.Join(" ", args, 2, args.Length - 2);
            
            // Try to find the mob in the player's current zone
            if (client.Player.CurrentZone != null)
            {
                CheckMob(client, mobName, client.Player.CurrentZone.ID);
            }
            else
            {
                client.Out.SendMessage("Cannot determine zone. Please be in a valid zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void CheckMob(GameClient client, string mobName, ushort zoneId)
        {
            bool isRare = MobDeathTrackingService.IsRareMob(zoneId, mobName);
            
            client.Out.SendMessage($"=== Mob Rarity Check ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Mob: {mobName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Zone: {zoneId}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (Properties.EXPLORATION_RARE_MOB_ONLY)
            {
                if (isRare)
                {
                    client.Out.SendMessage("✓ This mob is RARE and CAN drop exploration items", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    client.Out.SendMessage("✗ This mob is COMMON and CANNOT drop exploration items", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                client.Out.SendMessage($"Status: {(isRare ? "Rare" : "Common")} (exploration drops not restricted)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void ForceRefresh(GameClient client)
        {
            client.Out.SendMessage("Forcing rare mob cache refresh...", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            MobDeathTrackingService.ForceRefreshCache();
            client.Out.SendMessage("✓ Cache refreshed. Cache auto-refreshes every 15 minutes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ClearTrackingData(GameClient client)
        {
            // Only allow admins to clear data
            if (client.Account.PrivLevel < (uint)ePrivLevel.Admin)
            {
                client.Out.SendMessage("Only administrators can clear tracking data.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage("To clear tracking data:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("1. Stop the server", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("2. Clear the MobDeathStats database table", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("3. Restart the server", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Note: Daily buckets will be rebuilt from fresh data", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}