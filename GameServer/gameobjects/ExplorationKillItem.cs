using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        private const string USAGE_COUNT_PREFIX = "ExplorationKillItemUsage_Level_";
        private const string BASE_TEMPLATE_ID = "exploration_kill_item_base";
        
        /// <summary>
        /// Cached base template to avoid repeated DB queries
        /// </summary>
        private static DbItemTemplate _cachedBaseTemplate;
        
        /// <summary>
        /// Cache of NPC template ID to ExplorationKillItem mapping
        /// Key: NPCTemplateID, Value: Cached ExplorationKillItem
        /// </summary>
        private static readonly Dictionary<int, ExplorationKillItem> _templateItemCache = new Dictionary<int, ExplorationKillItem>();
        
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
            // Check if we have a cached item for this NPC template
            if (_templateItemCache.TryGetValue(mob.NPCTemplate.TemplateId, out ExplorationKillItem cachedItem))
            {
                // Return a copy of the cached item
                return CreateCopyOfItem(cachedItem);
            }
            
            // Get the cached base template
            DbItemTemplate baseTemplate = GetBaseTemplate();
            if (baseTemplate == null)
            {
                return null;
            }
            
            // Find the highest level for this NPC template from the database
            var templateData = GetHighestLevelForTemplate(mob.NPCTemplate.TemplateId);
            if (templateData == null)
            {
                return null;
            }
            
            // Create item from the base template
            var item = GameInventoryItem.Create(baseTemplate) as ExplorationKillItem;
            if (item == null)
            {
                item = new ExplorationKillItem(baseTemplate);
            }
            
            // Customize the item based on the template's highest level variant
            string mobTypeName = GetNormalizedMobName(templateData.Name);
            item.Name = $"Proof of {mobTypeName}'s Defeat";
            item.Level = templateData.Level;
            item.Price = CalculatePrice(templateData.Level);
            item.Description = $"Evidence of your victory over {mobTypeName.ToLower()}. This can be consumed for experience.";
            
            // Set level requirements (can use from template level - 5 to template level + 10, clamped between 1-49)
            item.LevelRequirement = Math.Min(49, Math.Max(1, templateData.Level - 5));
            item.BonusLevel = templateData.Level + 10;
            
            // Cache this item for future use
            _templateItemCache[mob.NPCTemplate.TemplateId] = item;
            
            // Return a copy so the cached version isn't modified
            return CreateCopyOfItem(item);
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
        /// Create a copy of an existing ExplorationKillItem
        /// </summary>
        private static ExplorationKillItem CreateCopyOfItem(ExplorationKillItem original)
        {
            var copy = new ExplorationKillItem(original.Template)
            {
                Name = original.Name,
                Level = original.Level,
                Price = original.Price,
                Description = original.Description,
                LevelRequirement = original.LevelRequirement,
                BonusLevel = original.BonusLevel
            };
            
            return copy;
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
            }
        }
    }
} 