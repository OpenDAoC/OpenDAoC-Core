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
        private const int MAX_USES_PER_LEVEL = 15;
        private const string BASE_TEMPLATE_ID = "exploration_kill_item_base";
        
        /// <summary>
        /// Cached base template to avoid repeated DB queries
        /// </summary>
        private static DbItemTemplate _cachedBaseTemplate;
        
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
            // Get the cached base template
            DbItemTemplate baseTemplate = GetBaseTemplate();
            if (baseTemplate == null)
            {
                // Fallback if template not found - this shouldn't happen if SQL was run
                return null;
            }
            
            // Create item from the base template
            var item = GameInventoryItem.Create(baseTemplate) as ExplorationKillItem;
            if (item == null)
            {
                // Fallback if the cast fails
                item = new ExplorationKillItem(baseTemplate);
            }
            
            // Customize the item for this specific mob
            item.Name = $"{mob.Name}'s Ear";
            item.Level = mob.Level;
            item.Price = CalculatePrice(mob.Level);
            item.Description = $"A trophy taken from {mob.Name}. This can be consumed for experience.";
            
           // Set level requirements (can use from mob level - 5 to mob level + 10, clamped between 1-49)
            item.LevelRequirement = Math.Min(49, Math.Max(1, mob.Level - 5));
            item.BonusLevel = mob.Level + 10;
            
            return item;
        }

        /// <summary>
        /// Get the cached base template for exploration kill items
        /// </summary>
        private static DbItemTemplate GetBaseTemplate()
        {
            if (_cachedBaseTemplate == null)
            {
                _cachedBaseTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(BASE_TEMPLATE_ID);
            }
            
            return _cachedBaseTemplate;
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
            int levelToUse = Math.Min(mobLevel, playerLevel);

            // Base XP is equivalent to killing a mob of the same level
            long baseXP = GameServer.ServerRules.GetExperienceForLiving(levelToUse); 
            
            return (int)(baseXP); 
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
            {
                player.Out.SendMessage($"This item is too powerful for you to consume right now", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return false;
            }
                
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