using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&siegepool",
        ePrivLevel.GM,
        "Test and manage keep siege pool system",
        "/siegepool status - Show pool status for nearby keep",
        "/siegepool add <amount> - Add RP to nearby keep pool",
        "/siegepool tick - Force defender tick for nearby keep",
        "/siegepool activity <kills> <assists> <damage> <healing> <deaths> - Simulate defender activity",
        "/siegepool reset - Clear pool for nearby keep",
        "/siegepool list - List all active siege pools")]
    public class SiegePoolCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            // Find nearby keep
            AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(
                client.Player.CurrentRegionID,
                client.Player,
                10000
            );

            string subcommand = args[1].ToLower();

            switch (subcommand)
            {
                case "status":
                    ShowPoolStatus(client, keep);
                    break;

                case "add":
                    if (args.Length < 3 || !int.TryParse(args[2], out int amount))
                    {
                        client.Out.SendMessage("Usage: /siegepool add <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    AddToPool(client, keep, amount);
                    break;

                case "tick":
                    ForceTick(client, keep);
                    break;

                case "activity":
                    if (args.Length < 7)
                    {
                        client.Out.SendMessage("Usage: /siegepool activity <kills> <assists> <damage> <healing> <deaths>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    SimulateActivity(client, keep, args);
                    break;

                case "reset":
                    ResetPool(client, keep);
                    break;

                case "list":
                    ListAllPools(client);
                    break;

                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private void ShowPoolStatus(GameClient client, AbstractGameKeep keep)
        {
            if (keep == null)
            {
                client.Out.SendMessage("No keep found nearby!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var pool = KeepSiegeService.GetPoolByKeepID(keep.KeepID);
            if (pool == null)
            {
                client.Out.SendMessage($"No active siege pool for {keep.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            TimeSpan duration = DateTime.UtcNow - pool.SiegeStartTime;
            TimeSpan timeSinceKill = DateTime.UtcNow - pool.LastKillTime;

            int tickIntervalMinutes = DOL.GS.ServerProperties.Properties.KEEP_SIEGE_DEFENDER_TICK_INTERVAL_MINUTES;
            DateTime nextTickTime = pool.LastDefenderTickTime.AddMinutes(tickIntervalMinutes);
            TimeSpan timeUntilTick = nextTickTime - DateTime.UtcNow;

            client.Out.SendMessage("=== Siege Pool Status ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Keep: {keep.Name} (ID: {keep.KeepID})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Defending Realm: {pool.DefendingRealm}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Current Pool: {pool.CurrentPool} RP", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Peak Pool: {pool.PeakPool} RP", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Pool Cap: {pool.GetPoolCap()} RP ({pool.GetTotalParticipants()} participants)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Siege Duration: {duration.TotalMinutes:F1} minutes", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Time Since Last Kill: {timeSinceKill.TotalMinutes:F1} minutes", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (timeUntilTick.TotalSeconds > 0)
                client.Out.SendMessage($"Next Defender Tick: {timeUntilTick.Minutes}m {timeUntilTick.Seconds}s", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else
                client.Out.SendMessage($"Next Defender Tick: OVERDUE by {Math.Abs(timeUntilTick.Minutes)}m {Math.Abs(timeUntilTick.Seconds)}s", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            foreach (var kvp in pool.AttackersByRealm)
            {
                client.Out.SendMessage($"{kvp.Key} Attackers: {kvp.Value.Count}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            client.Out.SendMessage($"Defenders: {pool.DefenderParticipants.Count}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void AddToPool(GameClient client, AbstractGameKeep keep, int amount)
        {
            if (keep == null)
            {
                client.Out.SendMessage("No keep found nearby!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            KeepSiegeService.AddToPool(keep.KeepID, keep.Realm, amount, client.Player);

            var pool = KeepSiegeService.GetPoolByKeepID(keep.KeepID);
            if (pool != null)
            {
                client.Out.SendMessage($"Added {amount} RP to pool. Current: {pool.CurrentPool} / {pool.GetPoolCap()} RP ({pool.GetTotalParticipants()} participants)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void ForceTick(GameClient client, AbstractGameKeep keep)
        {
            if (keep == null)
            {
                client.Out.SendMessage("No keep found nearby!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var pool = KeepSiegeService.GetPoolByKeepID(keep.KeepID);
            if (pool == null)
            {
                client.Out.SendMessage($"No active siege pool for {keep.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            KeepSiegeService.ForceTick(keep.KeepID);
            client.Out.SendMessage($"Forced defender tick for {keep.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void SimulateActivity(GameClient client, AbstractGameKeep keep, string[] args)
        {
            if (keep == null)
            {
                client.Out.SendMessage("No keep found nearby!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!int.TryParse(args[2], out int kills) ||
                !int.TryParse(args[3], out int assists) ||
                !int.TryParse(args[4], out int damage) ||
                !int.TryParse(args[5], out int healing) ||
                !int.TryParse(args[6], out int deaths))
            {
                client.Out.SendMessage("Invalid numbers!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var pool = KeepSiegeService.GetPoolByKeepID(keep.KeepID);
            if (pool == null)
            {
                client.Out.SendMessage($"No active siege pool for {keep.Name}. Create one first with /siegepool add.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Create activity for player
            var activity = new DefenderActivity
            {
                Kills = kills,
                Assists = assists,
                TotalDamage = damage,
                TotalHealing = healing,
                Deaths = deaths
            };

            pool.DefenderActivityThisTick[client.Player.ObjectId] = activity;
            pool.DefenderParticipants.Add(client.Player.ObjectId);

            double score = activity.CalculateScore();
            client.Out.SendMessage($"Simulated activity - Score: {score:F2}x", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Details: {kills}K, {assists}A, {damage}D, {healing}H, {deaths} deaths", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ResetPool(GameClient client, AbstractGameKeep keep)
        {
            if (keep == null)
            {
                client.Out.SendMessage("No keep found nearby!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var pool = KeepSiegeService.GetPoolByKeepID(keep.KeepID);
            if (pool != null)
            {
                KeepSiegeService.ClearPool(keep.KeepID);
                client.Out.SendMessage($"Cleared siege pool for {keep.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage($"No siege pool for {keep.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void ListAllPools(GameClient client)
        {
            var pools = KeepSiegeService.GetAllActivePools();

            if (pools.Count == 0)
            {
                client.Out.SendMessage("No active siege pools", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage($"=== Active Siege Pools ({pools.Count}) ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            foreach (var pool in pools)
            {
                var keepObj = GameServer.KeepManager.GetKeepByID(pool.KeepID);
                string keepName = keepObj?.Name ?? $"Keep {pool.KeepID}";

                TimeSpan duration = DateTime.UtcNow - pool.SiegeStartTime;
                client.Out.SendMessage($"{keepName}: {pool.CurrentPool} RP, {pool.GetTotalParticipants()} participants, {duration.TotalMinutes:F1}m", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
