using System;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&explorationkill",
        ePrivLevel.GM,
        "Commands for managing the exploration kill system",
        "/explorationkill info - Show system status and curve",
        "/explorationkill reset <target> - Reset kill timer for targeted mob",
        "/explorationkill chance <target> - Show drop chance for targeted mob",
        "/explorationkill settime <target> <days> - Set kill time X days ago",
        "/explorationkill test <target> - Test exploration item generation",
        "/explorationkill curve - Show the complete probability curve")]
    public class ExplorationKillCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLower())
            {
                case "info":
                    ShowSystemInfo(client);
                    break;
                case "reset":
                    ResetMobTimer(client);
                    break;
                case "chance":
                    ShowDropChance(client);
                    break;
                case "settime":
                    if (args.Length < 3)
                    {
                        client.Out.SendMessage("Usage: /explorationkill settime <days_ago>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    SetMobKillTime(client, args[2]);
                    break;
                case "test":
                    TestExplorationGeneration(client);
                    break;
                case "curve":
                    ShowProbabilityCurve(client);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private void ShowSystemInfo(GameClient client)
        {
            client.Out.SendMessage("=== Exploration Kill System Status ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage(ExplorationKillTracker.GetDebugInfo(), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Scaling: 0% at spawn, 100% after 10 days", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("Curve: Weighted toward back half (days 5-10)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ShowProbabilityCurve(GameClient client)
        {
            client.Out.SendMessage("=== Exploration Drop Probability Curve ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            string curveInfo = ExplorationKillTracker.GetChanceCurveInfo();
            foreach (string line in curveInfo.Split('\n'))
            {
                if (!string.IsNullOrEmpty(line.Trim()))
                {
                    client.Out.SendMessage(line, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private void ResetMobTimer(GameClient client)
        {
            GameNPC targetMob = client.Player.TargetObject as GameNPC;
            if (targetMob == null)
            {
                client.Out.SendMessage("You must target a mob to reset its timer.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            DateTime? lastKill = ExplorationKillTracker.GetLastKillTime(targetMob);
            bool hadTimer = lastKill.HasValue;
            
            bool removed = ExplorationKillTracker.ResetMobKillTimer(targetMob);
            
            client.Out.SendMessage($"Target: {targetMob.Name} (Level {targetMob.Level})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (hadTimer)
            {
                double daysSince = (DateTime.UtcNow - lastKill.Value).TotalDays;
                client.Out.SendMessage($"Previous kill: {daysSince:F1} days ago", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                client.Out.SendMessage($"Previous drop chance: {ExplorationKillTracker.CalculateDropChance(targetMob):P1}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            
            if (removed)
            {
                client.Out.SendMessage("✓ Kill timer reset successfully", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                client.Out.SendMessage($"New drop chance: {ExplorationKillTracker.CalculateDropChance(targetMob):P1}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage("No timer was set for this mob", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void ShowDropChance(GameClient client)
        {
            GameNPC targetMob = client.Player.TargetObject as GameNPC;
            if (targetMob == null)
            {
                client.Out.SendMessage("You must target a mob to check its drop chance.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            double dropChance = ExplorationKillTracker.CalculateDropChance(targetMob);
            DateTime? lastKill = ExplorationKillTracker.GetLastKillTime(targetMob);
            
            client.Out.SendMessage($"=== {targetMob.Name} (Level {targetMob.Level}) ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Current drop chance: {dropChance:P1}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (lastKill.HasValue)
            {
                double daysSince = (DateTime.UtcNow - lastKill.Value).TotalDays;
                client.Out.SendMessage($"Last killed: {daysSince:F1} days ago", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                client.Out.SendMessage($"Kill time: {lastKill.Value:yyyy-MM-dd HH:mm} UTC", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage("Never been killed", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            
            if (dropChance <= 0.0)
            {
                if (targetMob.Level < 5)
                    client.Out.SendMessage("✗ Not eligible: Level too low", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else if (targetMob.Brain is IControlledBrain)
                    client.Out.SendMessage("✗ Not eligible: Player pet", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else if (string.IsNullOrEmpty(targetMob.Name))
                    client.Out.SendMessage("✗ Not eligible: No name", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else
                    client.Out.SendMessage("✗ Not eligible: Just spawned/killed", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage("✓ Eligible for exploration items", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void SetMobKillTime(GameClient client, string daysAgoStr)
        {
            GameNPC targetMob = client.Player.TargetObject as GameNPC;
            if (targetMob == null)
            {
                client.Out.SendMessage("You must target a mob.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!double.TryParse(daysAgoStr, out double daysAgo) || daysAgo < 0)
            {
                client.Out.SendMessage("Invalid number of days. Use a positive number.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            DateTime killTime = DateTime.UtcNow.AddDays(-daysAgo);
            ExplorationKillTracker.SetMobKillTime(targetMob, killTime);
            
            double newChance = ExplorationKillTracker.CalculateDropChance(targetMob);
            
            client.Out.SendMessage($"Set kill time for {targetMob.Name} to {daysAgo:F1} days ago", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Kill time: {killTime:yyyy-MM-dd HH:mm} UTC", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"New drop chance: {newChance:P1}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void TestExplorationGeneration(GameClient client)
        {
            GameNPC targetMob = client.Player.TargetObject as GameNPC;
            if (targetMob == null)
            {
                client.Out.SendMessage("You must target a mob to test exploration generation.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            double dropChance = ExplorationKillTracker.CalculateDropChance(targetMob);
            
            client.Out.SendMessage($"=== Testing Exploration Generation ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Target: {targetMob.Name} (Level {targetMob.Level})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Drop chance: {dropChance:P1}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            if (dropChance <= 0.0)
            {
                client.Out.SendMessage("✗ Cannot generate: No drop chance", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Test multiple rolls
            int successes = 0;
            int trials = 100;
            
            for (int i = 0; i < trials; i++)
            {
                if (ExplorationKillTracker.RollForExplorationDrop(targetMob))
                    successes++;
            }
            
            double actualRate = (double)successes / trials;
            client.Out.SendMessage($"Test rolls: {successes}/{trials} successes ({actualRate:P1})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            // Generate a test item
            ExplorationKillItem testItem = ExplorationKillItem.CreateFromMob(targetMob);
            if (testItem?.Template != null)
            {
                client.Out.SendMessage($"✓ Generated: {testItem.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                client.Out.SendMessage($"XP Value: {testItem.Template.Bonus}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                client.Out.SendMessage($"Level Range: {testItem.Template.LevelRequirement}-{testItem.Template.LevelRequirement + 10}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                client.Out.SendMessage("✗ Failed to generate exploration item", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
} 