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
        "/explorationkill chance <target> - Show drop chance for targeted mob", 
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
                case "chance":
                    ShowDropChance(client);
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
         
        private void ShowDropChance(GameClient client)
        {
            GameNPC targetMob = client.Player.TargetObject as GameNPC;
            if (targetMob == null)
            {
                client.Out.SendMessage("You must target a mob to check its drop chance.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            double dropChance = ExplorationKillTracker.CalculateDropChance(targetMob);
            
            client.Out.SendMessage($"=== {targetMob.Name} (Level {targetMob.Level}) ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage($"Current drop chance: {dropChance:P1}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            

            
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