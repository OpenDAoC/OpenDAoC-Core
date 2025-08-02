using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    /// <summary>
    /// Exploration kill item that grants experience based on mob kills that haven't been killed recently
    /// </summary>
    public class ExplorationKillItem : GameInventoryItem
    {
        private const string USAGE_COUNT_PREFIX = "ExplorationKillItemUsage_Level_";
        private const int MAX_USES_PER_LEVEL = 5;
        
        public ExplorationKillItem() : base()
        {
        }

        public ExplorationKillItem(DbItemTemplate template) : base(template)
        {
        }
        public ExplorationKillItem(DbInventoryItem item) : base(item)
        {
        }

        /// <summary>
        /// Create an exploration kill item based on a mob
        /// </summary>
        public static ExplorationKillItem CreateFromMob(GameNPC mob)
        {
            // Create a dynamic item template
            DbItemTemplate template = new DbItemTemplate()
            {
                Id_nb = $"exploration_kill_{mob.Name.ToLower().Replace(" ", "_")}_{mob.Level}",
                Name = $"{mob.Name}'s Ear",
                Level = mob.Level,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Object_Type = (int)eObjectType.Magical,
                Weight = 1,
                Model = 501, // Ear model
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                IsIndestructible = false,
                CanDropAsLoot = false,
                MaxCount = 50,
                PackSize = 1,
                Price = CalculatePrice(mob.Level),
                Quality = 100,
                Bonus = 35,
                Description = $"A trophy taken from {mob.Name}. This can be consumed for experience.",
                ClassType = typeof(ExplorationKillItem).FullName,
                
            };

            // Set level requirements (can use from mob level - 5 to mob level + 10)
            template.LevelRequirement = Math.Max(1, mob.Level - 5);
            template.BonusLevel = mob.Level + 10;
            
            return new ExplorationKillItem(template);
        }

        /// <summary>
        /// Calculate the price of the item based on mob level
        /// </summary>
        private static long CalculatePrice(int mobLevel)
        {
            return mobLevel * mobLevel * 10;
        }

        /// <summary>
        /// Calculate XP value based on mob level
        /// </summary>
        private int CalculateXPValue(int mobLevel, int playerLevel)
        {
            // Base XP is equivalent to killing a mob of the same level
            long baseXP = GameServer.ServerRules.GetExperienceForLiving(mobLevel);
            
            // Scale based on level difference
            double levelDifference = mobLevel - playerLevel;
            double scalingFactor = 1.0;
            
            if (levelDifference > 5)
                scalingFactor = 1.5; // Bonus for higher level mobs
            else if (levelDifference < -5)
                scalingFactor = 0.5; // Penalty for lower level mobs
            
            return (int)(baseXP * scalingFactor * 0.25); // 25% of regular XP
        }

        /// <summary>
        /// Check if player can use this item (within level range and usage limits)
        /// </summary>
        public override bool CheckValid(GamePlayer player)
        {
            if (!base.CheckValid(player))
                return false;

            // Check level requirements
            if (player.Level < LevelRequirement)
                return false;
                
            if (BonusLevel > 0 && player.Level > BonusLevel)
                return false;

            // Check usage limit for this level
            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.Settings != null)
            {
                string usageKey = USAGE_COUNT_PREFIX + player.Level;
                long currentUsage = btPlayer.TempProperties.GetProperty<long>(usageKey, 0);
                
                if (currentUsage >= MAX_USES_PER_LEVEL)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Use the exploration kill item to gain experience
        /// </summary>
        public override bool Use(GamePlayer player)
        {
            if (!CheckValid(player))
            {
                player.Out.SendMessage("You cannot use this item right now.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.Settings == null)
            {
                player.Out.SendMessage("Unable to use this item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Check usage limit again
            string usageKey = USAGE_COUNT_PREFIX + player.Level;
            long currentUsage = btPlayer.TempProperties.GetProperty<long>(usageKey, 0);
            
            if (currentUsage >= MAX_USES_PER_LEVEL)
            {
                player.Out.SendMessage($"You have already used {MAX_USES_PER_LEVEL} exploration items at this level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Calculate and grant experience
            int xpValue = CalculateXPValue(Level, player.Level);
            if (xpValue > 0)
            {
                player.GainExperience(eXPSource.Exploration, xpValue);
                player.Out.SendMessage($"You consume {Name} and gain experience from your exploration!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            // Increment usage count
            btPlayer.TempProperties.SetProperty(usageKey, currentUsage + 1);

            // Remove the item from inventory
            player.Inventory.RemoveItem(this);

            return true;
        }

        /// <summary>
        /// Provide detailed information about the item
        /// </summary>
        public override void Delve(List<string> delve, GamePlayer player)
        {
            base.Delve(delve, player);

            if (player != null)
            {
                delve.Add(" ");
                delve.Add("Exploration Trophy");
                delve.Add($"Experience Value: {CalculateXPValue(Level, player.Level):N0} XP");
                delve.Add($"Usable by levels {LevelRequirement} to {BonusLevel}");
                
                BTPlayer btPlayer = player as BTPlayer;
                if (btPlayer?.Settings != null)
                {
                    string usageKey = USAGE_COUNT_PREFIX + player.Level;
                    long currentUsage = btPlayer.TempProperties.GetProperty<long>(usageKey, 0);
                    delve.Add($"Usage this level: {currentUsage}/{MAX_USES_PER_LEVEL}");
                }
            }
        }
    }
} 