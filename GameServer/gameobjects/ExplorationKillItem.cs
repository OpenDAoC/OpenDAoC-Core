using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS
{
    /// <summary>
    /// Exploration kill item that grants experience based on mob kills that haven't been killed recently
    /// </summary>
    public class ExplorationKillItem : GameInventoryItem
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        private const string BASE_TEMPLATE_ID = "exploration_kill_item_base";
        
        /// <summary>
        /// Cached base template to avoid repeated DB queries
        /// </summary>
        private static DbItemTemplate _cachedBaseTemplate;
        
        /// <summary>
        /// Cache of NPC template ID to mob-specific DbItemTemplate mapping
        /// Key: NPCTemplateID, Value: Cached mob-specific DbItemTemplate
        /// </summary>
        private static readonly Dictionary<int, DbItemTemplate> _mobTemplateCache = new Dictionary<int, DbItemTemplate>();
        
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
            // Get or create the mob-specific template
            DbItemTemplate mobSpecificTemplate = GetOrCreateMobSpecificTemplate(mob);
            if (mobSpecificTemplate == null)
            {
                return null;
            }
            
            // Create item from the mob-specific template
            var item = GameInventoryItem.Create(mobSpecificTemplate) as ExplorationKillItem;
            if (item == null)
            {
                item = new ExplorationKillItem(mobSpecificTemplate);
            }
            
            return item;
        }

        /// <summary>
        /// Get or create a mob-specific template that will persist in the database
        /// </summary>
        private static DbItemTemplate GetOrCreateMobSpecificTemplate(GameNPC mob)
        {
            // Check cache first
            if (_mobTemplateCache.TryGetValue(mob.NPCTemplate.TemplateId, out DbItemTemplate cachedTemplate))
            {
                return cachedTemplate;
            }
            
            // Find the highest level for this NPC template from the database
            var templateData = GetHighestLevelForTemplate(mob.NPCTemplate.TemplateId);
            if (templateData == null)
            {
                return null;
            }
            
            // Generate template ID for this specific mob type
            string mobTypeName = GetNormalizedMobName(templateData.Name);
            string mobSpecificTemplateId = $"exploration_kill_{mobTypeName.ToLower().Replace(" ", "_")}";
            
            // Try to find existing mob-specific template in database
            DbItemTemplate mobTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(mobSpecificTemplateId);
            
            if (mobTemplate == null)
            {
                // Create new mob-specific template based on base template
                DbItemTemplate baseTemplate = GetBaseTemplate();
                if (baseTemplate == null)
                {
                    return null;
                }
                
                // Create the mob-specific template
                mobTemplate = new DbItemTemplate()
                {
                    Id_nb = mobSpecificTemplateId,
                    Name = $"Proof of {mobTypeName}'s Defeat",
                    Level = templateData.Level,
                    Item_Type = baseTemplate.Item_Type,
                    Object_Type = baseTemplate.Object_Type,
                    Weight = baseTemplate.Weight,
                    Model = baseTemplate.Model,
                    IsDropable = baseTemplate.IsDropable,
                    IsPickable = baseTemplate.IsPickable,
                    IsTradable = baseTemplate.IsTradable,
                    IsIndestructible = baseTemplate.IsIndestructible,
                    CanDropAsLoot = baseTemplate.CanDropAsLoot,
                    MaxCount = baseTemplate.MaxCount,
                    PackSize = baseTemplate.PackSize,
                    Price = CalculatePrice(templateData.Level),
                    Quality = baseTemplate.Quality,
                    Bonus = baseTemplate.Bonus,
                    Description = $"Evidence of your victory over {mobTypeName.ToLower()}. This can be consumed for experience.",
                    ClassType = baseTemplate.ClassType,
                    LevelRequirement = Math.Min(49, Math.Max(1, templateData.Level - 5)),
                    BonusLevel = templateData.Level + 10
                };
                
                // Save the new template to database
                GameServer.Database.AddObject(mobTemplate);
                log.Info($"Created new exploration item template: {mobSpecificTemplateId} for mob type: {mobTypeName}");
            }
            
            // Cache the template
            _mobTemplateCache[mob.NPCTemplate.TemplateId] = mobTemplate;
            
            return mobTemplate;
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
        /// Get the highest level variant for an NPC template
        /// </summary>
        private static DbMob GetHighestLevelForTemplate(int templateId)
        {
            try
            {
                // Query database for all mobs with this template ID, ordered by level descending
                var mobs = GameServer.Database.SelectObjects<DbMob>(DB.Column("NPCTemplateID").IsEqualTo(templateId));
                return mobs?.OrderByDescending(m => m.Level).FirstOrDefault();
            }
            catch (Exception ex)
            {
                // Log error and return null
                log.Error($"Error getting highest level for template {templateId}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Normalize mob name for consistent item naming (remove articles, capitalize)
        /// </summary>
        private static string GetNormalizedMobName(string mobName)
        {
            if (string.IsNullOrEmpty(mobName))
                return "Unknown";

            string normalized = mobName.Trim();
            
            // Remove common articles
            if (normalized.StartsWith("a ", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(2);
            else if (normalized.StartsWith("an ", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(3);
            else if (normalized.StartsWith("the ", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(4);
            
            // Capitalize first letter
            if (normalized.Length > 0)
                normalized = char.ToUpper(normalized[0]) + normalized.Substring(1);
            
            return normalized;
        }


        /// <summary>
        /// Calculate the price of the item based on mob level
        /// </summary>
        private static long CalculatePrice(int mobLevel)
        {
            return mobLevel * mobLevel * 10;
        }

        /// <summary>
        /// Calculate XP value based on player level using configurable fraction
        /// </summary>
        private int CalculateXPValue(GamePlayer player)
        {
            // Calculate XP needed for next level using the player's method
            long xpNeededForNextLevel = player.GetExperienceNeededForLevel(player.Level + 1) - player.GetExperienceNeededForLevel(player.Level);
            
            // Return configured fraction of a full level's XP
            return (int)(xpNeededForNextLevel * Properties.EXPLORATION_ITEM_XP_VALUE);
        }

        /// <summary>
        /// Check if player can use this item (within level range and XP limits)
        /// </summary>
        public bool CheckUsability(GamePlayer player)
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

            // Check XP usage limit for this level
            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.Settings != null)
            {
                long xpNeededForNextLevel = btPlayer.GetExperienceNeededForLevel(player.Level + 1) - btPlayer.GetExperienceNeededForLevel(player.Level);
                long maxXPFromItems = (long)(xpNeededForNextLevel * Properties.EXPLORATION_ITEM_MAX_XP_PER_LEVEL);
                long currentXPFromItems = btPlayer.Settings.ExplorationItemExpThisLevel;
                
                int thisItemXP = CalculateXPValue(player);
                
                if (currentXPFromItems + thisItemXP > maxXPFromItems)
                {
                    player.Out.SendMessage($"You have already gained enough experience from exploration items this level ({currentXPFromItems:N0}/{maxXPFromItems:N0}).", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Use the exploration kill item to gain experience
        /// </summary>
        public override bool Use(GamePlayer player)
        {
            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.Settings == null)
            {
                player.Out.SendMessage("Unable to use this item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (!CheckUsability(player))
                return false;

            int stackCount = Count;
            int itemsUsed = 0;
            int totalXPGained = 0;
            int xpValue = CalculateXPValue(player);

            // Use items one by one until we hit our limit or run out
            for (int i = 0; i < stackCount; i++)
            {
                // Check if this item would exceed our XP limit
                long xpNeededForNextLevel = btPlayer.GetExperienceNeededForLevel(player.Level + 1) - btPlayer.GetExperienceNeededForLevel(player.Level);
                long maxXPFromItems = (long)(xpNeededForNextLevel * Properties.EXPLORATION_ITEM_MAX_XP_PER_LEVEL);
                long currentXPFromItems = btPlayer.Settings.ExplorationItemExpThisLevel;

                if (currentXPFromItems + xpValue > maxXPFromItems)
                {
                    // Hit the limit, stop here
                    if (itemsUsed == 0)
                    {
                        player.Out.SendMessage($"You have already gained enough experience from exploration items this level ({currentXPFromItems:N0}/{maxXPFromItems:N0}).", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        return false;
                    }
                    break;
                }

                // Check other validity conditions (level requirements, etc.)
                if (player.Level < LevelRequirement)
                {
                    if (itemsUsed == 0)
                    {
                        player.Out.SendMessage($"This item is too powerful for you to consume right now", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        return false;
                    }
                    break;
                }

                if (BonusLevel > 0 && player.Level > BonusLevel)
                {
                    if (itemsUsed == 0)
                    {
                        player.Out.SendMessage("You cannot use this item right now.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    break;
                }

                // Use this item
                btPlayer.Settings.ExplorationItemExpThisLevel += xpValue;
                btPlayer.Settings.Dirty = true;
                player.GainExperience(eXPSource.XPItem, xpValue);
                itemsUsed++;
                totalXPGained += xpValue;
            }

            if (itemsUsed > 0)
            {
                // Remove the used items from the stack
                player.Inventory.RemoveCountFromStack(this, itemsUsed);
                
                // Send appropriate message
                if (itemsUsed == 1)
                {
                    player.Out.SendMessage($"You consume {Name} and gain {totalXPGained:N0} experience from your exploration!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"You consume {itemsUsed} {Name} and gain {totalXPGained:N0} experience from your exploration!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                
                return true;
            }

            return false;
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
                delve.Add($"Experience Value: {CalculateXPValue(player):N0} XP");
                delve.Add($"Usable by levels {LevelRequirement} to {Math.Min(49, BonusLevel)}");
                
                // Show current usage for BTPlayers
                BTPlayer btPlayer = player as BTPlayer;
                if (btPlayer?.Settings != null && btPlayer.Level < 50)
                {
                    long xpNeededForNextLevel = btPlayer.GetExperienceNeededForLevel(player.Level + 1) - btPlayer.GetExperienceNeededForLevel(player.Level);
                    long maxXPFromItems = (long)(xpNeededForNextLevel * Properties.EXPLORATION_ITEM_MAX_XP_PER_LEVEL);
                    long currentXPFromItems = btPlayer.Settings.ExplorationItemExpThisLevel;
                    
                    long remainingXP = maxXPFromItems - currentXPFromItems;
                    int thisItemXP = CalculateXPValue(player);
                    int remainingItems = thisItemXP > 0 ? (int)(remainingXP / thisItemXP) : 0;
                    delve.Add($"XP items remaining this level: {remainingItems}");
                }
            }
        }
    }
} 