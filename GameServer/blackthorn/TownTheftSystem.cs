using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;
using System;

namespace Blackthorn.GS
{
    /// <summary>
    /// System for handling theft attempts in towns
    /// </summary>
    public static class TownTheftSystem
    {
        /// <summary>
        /// Temporary property key for tracking players who have recently failed theft
        /// </summary>
        public const string THEFT_FAILED_PROPERTY = "TheftFailedTimestamp";
        private static readonly Random random = new Random();

        /// <summary>
        /// Types of theft that can be attempted
        /// </summary>
        public enum TheftType
        {
            Pickpocket,    // Stealing money from an NPC
            ShoplifterItem, // Stealing an item from a merchant
            Burglary       // Breaking into a building
        }

        /// <summary>
        /// Difficulty levels for theft attempts
        /// </summary>
        public enum TheftDifficulty
        {
            Easy,
            Medium,
            Hard,
            VeryHard
        }

        /// <summary>
        /// Attempts a theft action against an NPC
        /// </summary>
        /// <param name="player">The player attempting the theft</param>
        /// <param name="npc">The target NPC</param>
        /// <param name="theftType">The type of theft being attempted</param>
        /// <param name="difficulty">The difficulty of the theft attempt</param>
        /// <returns>True if the theft was processed, false otherwise</returns>
        public static bool AttemptTheft(BTPlayer player, GameNPC npc, TheftType theftType, TheftDifficulty difficulty)
        {
            // Find the town for this NPC
            NPCArea_TownInfluence town = FindTownForNPC(npc);
            if (town == null)
                return false;

            // Get player's influence with this town
            int influence = player.GetEntityInfluence(town.Name);

            // Calculate base success chance based on difficulty
            int baseSuccessChance = GetBaseSuccessChance(difficulty);

            // Apply influence modifier - lower influence makes theft harder
            int influenceModifier = CalculateInfluenceModifier(player, town.Name);
            
            // Apply theft type modifier
            int typeModifier = GetTheftTypeModifier(theftType, npc);
            
            // Final success chance
            int successChance = Math.Clamp(baseSuccessChance + influenceModifier + typeModifier, 5, 95);
            
            // Roll for success
            bool success = random.Next(100) < successChance;
            
            // Process the theft attempt
            if (success)
            {
                // Theft was successful
                ProcessSuccessfulTheft(player, npc, town, theftType, difficulty);
            }
            else
            {
                // Theft was caught
                ProcessFailedTheft(player, npc, town, theftType, difficulty);
            }
            
            return true;
        }

        /// <summary>
        /// Finds the town influence controller for an NPC
        /// </summary>
        /// <param name="npc">The NPC to find the town for</param>
        /// <returns>The town influence controller, or null if not found</returns>
        private static NPCArea_TownInfluence FindTownForNPC(GameNPC npc)
        {
            GameNPC townController = DOL.GS.DynamicQuestGenService.FindTownInfluenceController(
                npc.CurrentRegionID, npc.X, npc.Y, npc.Z);

            return townController as NPCArea_TownInfluence;
        }

        /// <summary>
        /// Gets the base success chance for a theft attempt based on difficulty
        /// </summary>
        private static int GetBaseSuccessChance(TheftDifficulty difficulty)
        {
            switch (difficulty)
            {
                case TheftDifficulty.Easy:
                    return 70;
                case TheftDifficulty.Medium:
                    return 50;
                case TheftDifficulty.Hard:
                    return 30;
                case TheftDifficulty.VeryHard:
                    return 15;
                default:
                    return 50;
            }
        }

        /// <summary>
        /// Calculates a modifier to theft success chance based on player influence
        /// </summary>
        private static int CalculateInfluenceModifier(BTPlayer player, string entityName)
        {
            TownReputationTier tier = TownInfluenceInteractions.GetPlayerReputationTier(player, entityName);
            // Negative influence makes theft harder (guards are more alert)
            // Positive influence makes theft slightly easier (less suspicion)
            switch (tier)
            {
                case TownReputationTier.Outlaw:
                    // Very hostile - guards are watching closely
                    return -20;
                case TownReputationTier.Stranger:
                    // Somewhat hostile
                    return -10;
                case TownReputationTier.Adventurer:
                    return 0;
                case TownReputationTier.Steward:
                    return 5;
                case TownReputationTier.Patron:
                    return 10;
                case TownReputationTier.Noble:
                    return 15;
                case TownReputationTier.LordProtector:
                    return 20;
            }
            return 0;
        }

        /// <summary>
        /// Gets a modifier to theft success chance based on theft type and target NPC
        /// </summary>
        private static int GetTheftTypeModifier(TheftType theftType, GameNPC npc)
        {
            switch (theftType)
            {
                case TheftType.Pickpocket:
                    // Pickpocketing guards is harder
                    if (npc.Name.ToLower().Contains("guard"))
                        return -15;
                    return 0;
                
                case TheftType.ShoplifterItem:
                    // Can only shoplift from merchants
                    if (npc is GameMerchant)
                        return 0;
                    return -50; // Huge penalty if trying to shoplift from non-merchants
                
                case TheftType.Burglary:
                    // Burglary is always difficult
                    return -10;
                
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Processes a successful theft attempt
        /// </summary>
        private static void ProcessSuccessfulTheft(BTPlayer player, GameNPC npc, NPCArea_TownInfluence town, TheftType theftType, TheftDifficulty difficulty)
        {
            // Decrease influence with the town
            int influenceLoss = CalculateInfluenceLoss(theftType, difficulty);
            player.IncreaseEntityInfluence(town.Name, -influenceLoss);
            
            // Process rewards based on theft type
            switch (theftType)
            {
                case TheftType.Pickpocket:
                    ProcessSuccessfulPickpocket(player, npc, difficulty);
                    break;
                
                case TheftType.ShoplifterItem:
                    ProcessSuccessfulShoplifting(player, npc, difficulty);
                    break;
                
                case TheftType.Burglary:
                    ProcessSuccessfulBurglary(player, npc, difficulty);
                    break;
            }
            
            // Notify player
            player.Out.SendMessage("Your theft was successful and unnoticed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Processes a failed theft attempt
        /// </summary>
        private static void ProcessFailedTheft(BTPlayer player, GameNPC npc, NPCArea_TownInfluence town, TheftType theftType, TheftDifficulty difficulty)
        {
            // Decrease influence with the town significantly
            int influenceLoss = CalculateInfluenceLoss(theftType, difficulty) * 2;
            player.IncreaseEntityInfluence(town.Name, -influenceLoss);
            
            // Add a bounty to the player in this town
           // AddBounty(player, town, theftType, difficulty);
            
            // NPC reacts to the theft attempt
            npc.SayTo(player, "Thief! Guards! Help!");
            
            // Alert town guards to attack the player
            TownInfluenceInteractions.AlertTownGuards(player, town);
            
            // Mark the player as having failed theft for 60 seconds
            player.TempProperties.SetProperty(THEFT_FAILED_PROPERTY, GameLoop.GameLoopTime);
            
            // Set up a timer to remove the property after 60 seconds
            player.Out.SendMessage("The guards will pursue you for 60 seconds!", 
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
            // Schedule the guard pursuit to end after 60 seconds
            new ECSGameTimer(player, new ECSGameTimer.ECSTimerCallback(EndGuardPursuit), 60000);
            
            // Notify player
            player.Out.SendMessage("Your theft attempt was caught! The guards have been alerted!", 
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Ends the guard pursuit after the timeout period
        /// </summary>
        /// <param name="timer">The ECSGameTimer that triggered this callback</param>
        /// <returns>False to not repeat the timer</returns>
        private static int EndGuardPursuit(ECSGameTimer timer)
        {
            if (timer.Owner is BTPlayer player)
            {
                // Remove the theft failed property
                player.TempProperties.RemoveProperty(THEFT_FAILED_PROPERTY);
                
                // Find nearby guards and make them stop pursuing
                foreach (GameNPC npc in player.GetNPCsInRadius(1000))
                {
                    if (npc is GameGuard guard && guard.Brain is StandardMobBrain brain && brain.HasAggro)
                    {
                        // Check if this guard is targeting the player
                        if (brain.GetBaseAggroAmount(player) > 0)
                        {
                            // Remove the player from aggro list
                            brain.RemoveFromAggroList(player);
                            
                            // Make the guard say something about giving up
                            guard.Say("I've lost track of the thief. They must have escaped!");
                        }
                    }
                }
                
                player.Out.SendMessage("The guards have given up their pursuit!", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            
            return 0; // Don't repeat the timer
        }

        /// <summary>
        /// Calculates influence loss for a theft attempt
        /// </summary>
        private static int CalculateInfluenceLoss(TheftType theftType, TheftDifficulty difficulty)
        {
            int baseInfluenceLoss = 0;
            
            // Base loss by theft type
            switch (theftType)
            {
                case TheftType.Pickpocket:
                    baseInfluenceLoss = 5;
                    break;
                case TheftType.ShoplifterItem:
                    baseInfluenceLoss = 10;
                    break;
                case TheftType.Burglary:
                    baseInfluenceLoss = 15;
                    break;
            }
            
            // Multiplier based on difficulty
            float difficultyMultiplier = 1.0f;
            switch (difficulty)
            {
                case TheftDifficulty.Easy:
                    difficultyMultiplier = 1.0f;
                    break;
                case TheftDifficulty.Medium:
                    difficultyMultiplier = 1.5f;
                    break;
                case TheftDifficulty.Hard:
                    difficultyMultiplier = 2.0f;
                    break;
                case TheftDifficulty.VeryHard:
                    difficultyMultiplier = 3.0f;
                    break;
            }
            
            return (int)(baseInfluenceLoss * difficultyMultiplier);
        }

        /// <summary>
        /// Adds a bounty to a player in a town
        /// </summary>
        private static void AddBounty(BTPlayer player, NPCArea_TownInfluence town, TheftType theftType, TheftDifficulty difficulty)
        {
            // Calculate bounty amount based on theft type and difficulty
            int baseBounty = 0;
            switch (theftType)
            {
                case TheftType.Pickpocket:
                    baseBounty = 50;
                    break;
                case TheftType.ShoplifterItem:
                    baseBounty = 100;
                    break;
                case TheftType.Burglary:
                    baseBounty = 200;
                    break;
            }
            
            // Apply difficulty multiplier
            float difficultyMultiplier = 1.0f;
            switch (difficulty)
            {
                case TheftDifficulty.Easy:
                    difficultyMultiplier = 1.0f;
                    break;
                case TheftDifficulty.Medium:
                    difficultyMultiplier = 1.5f;
                    break;
                case TheftDifficulty.Hard:
                    difficultyMultiplier = 2.0f;
                    break;
                case TheftDifficulty.VeryHard:
                    difficultyMultiplier = 3.0f;
                    break;
            }
            
            int bountyAmount = (int)(baseBounty * difficultyMultiplier);
            
            // Get current bounty and add to it
            const string TOWN_BOUNTY_PREFIX = "TOWN_BOUNTY_";
            int currentBounty = player.TempProperties.GetProperty<int>($"{TOWN_BOUNTY_PREFIX}{town.Name}");
            int newBounty = currentBounty + bountyAmount;
            
            // Set the new bounty
            player.TempProperties.SetProperty($"{TOWN_BOUNTY_PREFIX}{town.Name}", newBounty);
            
            // Notify player
            player.Out.SendMessage($"You now have a bounty of {newBounty} in {town.Name}!", 
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Processes a successful pickpocket attempt
        /// </summary>
        private static void ProcessSuccessfulPickpocket(BTPlayer player, GameNPC npc, TheftDifficulty difficulty)
        {
            // Calculate money stolen based on difficulty

            int theftLevel = Math.Min((byte)player.Level, (byte)npc.Level);
            int lvl = theftLevel + 1;
            if (lvl < 1) lvl = 1;
            int minLoot = 2 + ((lvl * lvl * lvl) >> 3);

            long moneyCount = minLoot + Util.Random(minLoot >> 1);
            moneyCount = (long)((double)moneyCount * DOL.GS.ServerProperties.Properties.MONEY_DROP);

            int multiplier = 10;
            switch (difficulty)
            {
                case TheftDifficulty.Easy:
                    multiplier = 1;
                    break;
                case TheftDifficulty.Medium:
                    multiplier = 2;
                    break;
                case TheftDifficulty.Hard:
                    multiplier = 3;
                    break;
                case TheftDifficulty.VeryHard:
                    multiplier = 5;
                    break;
            }
            moneyCount *= multiplier;
             
            
            // Add money to player
            player.AddMoney(EMoneySource.Unknown, moneyCount, $"You successfully pickpocketed {Money.GetString(moneyCount)}");
             
        }
            
        /// <summary>
        /// Processes a successful shoplifting attempt
        /// </summary>
        private static void ProcessSuccessfulShoplifting(BTPlayer player, GameNPC npc, TheftDifficulty difficulty)
        {
            // Only works on merchants
            if (!(npc is GameMerchant))
            {
                player.Out.SendMessage("There's nothing to shoplift here.", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            
            // For now, just give the player some money representing the value of stolen goods
            // In a full implementation, this would actually give specific items
            int baseValue = 0;
            switch (difficulty)
            {
                case TheftDifficulty.Easy:
                    baseValue = 20 + random.Next(30);
                    break;
                case TheftDifficulty.Medium:
                    baseValue = 40 + random.Next(40);
                    break;
                case TheftDifficulty.Hard:
                    baseValue = 70 + random.Next(50);
                    break;
                case TheftDifficulty.VeryHard:
                    baseValue = 100 + random.Next(100);
                    break;
            }
            
            // Add money to player (representing item value)
            player.AddMoney(EMoneySource.Unknown, baseValue, $"You successfully shoplifted items worth {0}");
            
            // Notify player
            player.Out.SendMessage($"You successfully shoplifted items worth {baseValue} coins!", 
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Processes a successful burglary attempt
        /// </summary>
        private static void ProcessSuccessfulBurglary(BTPlayer player, GameNPC npc, TheftDifficulty difficulty)
        {
            // Calculate loot value based on difficulty
            int baseValue = 0;
            switch (difficulty)
            {
                case TheftDifficulty.Easy:
                    baseValue = 50 + random.Next(50);
                    break;
                case TheftDifficulty.Medium:
                    baseValue = 100 + random.Next(100);
                    break;
                case TheftDifficulty.Hard:
                    baseValue = 200 + random.Next(150);
                    break;
                case TheftDifficulty.VeryHard:
                    baseValue = 300 + random.Next(300);
                    break;
            }
            
            // Add money to player
            player.AddMoney(EMoneySource.Unknown, baseValue, $"You successfully burgled valuables worth {0}");
            
            // Notify player
            player.Out.SendMessage($"You successfully burgled valuables worth {baseValue} coins!", 
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
