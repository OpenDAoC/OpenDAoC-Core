using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace DOL.GS
{
    /// <summary>
    /// Exploration kill item that grants experience based on zone where mob was killed
    /// </summary>
    public class ExplorationKillItem : GameInventoryItem
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        private const string BASE_TEMPLATE_ID = "exploration_kill_item_base";
        private const string EXPLORATION_ITEM_CLASS_TYPE = "DOL.GS.ExplorationKillItem";
        
        /// <summary>
        /// Cached base template to avoid repeated DB queries
        /// </summary>
        private static DbItemTemplate _cachedBaseTemplate;
        
        /// <summary>
        /// Cache of Zone ID to zone-specific DbItemTemplate mapping
        /// Key: ZoneID, Value: Cached zone-specific DbItemTemplate
        /// </summary>
        private static readonly Dictionary<int, DbItemTemplate> _zoneTemplateCache = new Dictionary<int, DbItemTemplate>();
        
        /// <summary>
        /// List of newly created templates that need to be saved to database
        /// </summary>
        private static readonly List<DbItemTemplate> _pendingTemplateSaves = new List<DbItemTemplate>();
        
        /// <summary>
        /// Lock for thread-safe access to pending saves list
        /// </summary>
        private static readonly object _saveLock = new object();
        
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
        /// Initialize on server startup - load all existing zone XP templates into memory
        /// </summary>
        [ScriptLoadedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("[ExplorationKillItem] ========== INITIALIZATION START ==========");
            log.Info("[ExplorationKillItem] Loading zone exploration item templates into cache...");
            
            // Load all exploration zone templates from database
            var templates = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsLike("exploration_zone_%"));
            
            if (templates != null && templates.Count > 0)
            {
                log.Debug($"[ExplorationKillItem] Found {templates.Count} exploration_zone_* templates in database");
                
                foreach (var template in templates)
                {
                    // Parse zone ID from template ID (exploration_zone_XXX)
                    string idPart = template.Id_nb.Replace("exploration_zone_", "");
                    if (int.TryParse(idPart, out int zoneId))
                    {
                        if (template.ClassType != EXPLORATION_ITEM_CLASS_TYPE)
                            template.ClassType = EXPLORATION_ITEM_CLASS_TYPE;
                        _zoneTemplateCache[zoneId] = template;
                        //log.Debug($"[ExplorationKillItem] Cached template for Zone {zoneId}: '{template.Name}' (Level {template.Level}, Req: {template.LevelRequirement}-{template.BonusLevel})");
                    }
                    else
                    {
                        log.Warn($"[ExplorationKillItem] Failed to parse zone ID from template: {template.Id_nb}");
                    }
                }
                
                log.Info($"[ExplorationKillItem] Successfully loaded {_zoneTemplateCache.Count} zone exploration templates into cache");
            }
            else
            {
                log.Info("[ExplorationKillItem] No existing exploration_zone_* templates found in database (this is normal for first run)");
            }
            
            // Also cache the base template
            _cachedBaseTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(BASE_TEMPLATE_ID);
            if (_cachedBaseTemplate == null)
            {
                log.Warn($"[ExplorationKillItem] Base template '{BASE_TEMPLATE_ID}' not found in database - zone items may not generate properly!");
            }
            else
            {
                log.Info($"[ExplorationKillItem] Base template '{BASE_TEMPLATE_ID}' loaded successfully");
            }
            
            log.Info("[ExplorationKillItem] ========== INITIALIZATION COMPLETE ==========");
        }

        /// <summary>
        /// Create an exploration kill item based on a mob's zone
        /// </summary>
        public static ExplorationKillItem CreateFromMob(GameNPC mob)
        {
            // Get the zone the mob is in
            Zone zone = mob.CurrentZone;
            if (zone == null)
            {
                log.Warn($"[ExplorationKillItem] Mob '{mob.Name}' (Level {mob.Level}) has no zone, cannot create exploration item");
                return null;
            }
            
           // log.Debug($"[ExplorationKillItem] Creating item for mob '{mob.Name}' (Level {mob.Level}) in Zone {zone.ID} ({zone.Description})");
            
            // Get or create the zone-specific template
            DbItemTemplate zoneSpecificTemplate = GetOrCreateZoneSpecificTemplate(zone, mob.Level);
            if (zoneSpecificTemplate == null)
            {
                log.Error($"[ExplorationKillItem] Failed to get/create template for Zone {zone.ID}");
                return null;
            }
            
            // Create item from the zone-specific template
            var item = GameInventoryItem.Create(zoneSpecificTemplate) as ExplorationKillItem;
            if (item == null)
            {
                item = new ExplorationKillItem(zoneSpecificTemplate);
            }
            
            //log.Debug($"[ExplorationKillItem] Successfully created '{item.Name}' for Zone {zone.ID}");
            return item;
        }

        /// <summary>
        /// Get or create a zone-specific template (pure memory operation, no database access)
        /// </summary>
        private static DbItemTemplate GetOrCreateZoneSpecificTemplate(Zone zone, int mobLevel)
        {
            // Check cache first - this is the only lookup needed
            if (_zoneTemplateCache.TryGetValue(zone.ID, out DbItemTemplate cachedTemplate))
            {
                if (cachedTemplate.ClassType != EXPLORATION_ITEM_CLASS_TYPE)
                    cachedTemplate.ClassType = EXPLORATION_ITEM_CLASS_TYPE;
                //log.Debug($"[ExplorationKillItem] Found cached template for Zone {zone.ID}: '{cachedTemplate.Name}'");
                return cachedTemplate;
            }
            
            //log.Info($"[ExplorationKillItem] No cached template for Zone {zone.ID} ({zone.Description}), creating new template...");
            
            // Template doesn't exist, create it in memory only
            DbItemTemplate baseTemplate = GetBaseTemplate();
            if (baseTemplate == null)
            {
                log.Error($"[ExplorationKillItem] Cannot create template for Zone {zone.ID} - base template is null!");
                return null;
            }
            
            // Generate template ID for this specific zone
            string zoneSpecificTemplateId = $"exploration_zone_{zone.ID}";
            
            // Get a clean zone name
            string zoneName = GetNormalizedZoneName(zone.Description);
            
            // Determine the level range for this zone from QuestGenZone settings
            int minLevel = 1;
            int maxLevel = 50;
            
            // Look up zone level range from QuestGenZone data
            var questGenZone = QuestGenTimer.QuestGenZones.FirstOrDefault(z => z.ZoneID == zone.ID);
            if (questGenZone != null)
            {
                minLevel = questGenZone.MinLevel;
                maxLevel = questGenZone.MaxLevel + 5;
                //log.Debug($"[ExplorationKillItem] Using QuestGenZone levels for Zone {zone.ID}: {minLevel}-{maxLevel}");
            }
            else
            {
                // Fallback to using mob level as approximation if zone not in QuestGenZones
                minLevel = Math.Max(1, mobLevel - 5);
                maxLevel = Math.Min(50, mobLevel + 5);
                log.Debug($"[ExplorationKillItem] Zone {zone.ID} not in QuestGenZones, using mob level fallback: {minLevel}-{maxLevel} (based on mob level {mobLevel})");
            }
            
            // Create the zone-specific template in memory
            DbItemTemplate zoneTemplate = new DbItemTemplate()
            {
                Id_nb = zoneSpecificTemplateId,
                Name = $"Echo of {zoneName}",
                Level = minLevel,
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
                Price = CalculatePrice(minLevel),
                Quality = baseTemplate.Quality,
                Bonus = baseTemplate.Bonus,
                Description = $"An echo of your adventures in {zoneName}. This can be consumed for experience.",
                ClassType = EXPLORATION_ITEM_CLASS_TYPE,
                LevelRequirement = Math.Min(49, Math.Max(1, minLevel)),
                BonusLevel = Math.Min(50, maxLevel),
                SpellID = 63333,
                Charges = 1,
                MaxCharges = 1
            };
            
            // Add to cache immediately
            _zoneTemplateCache[zone.ID] = zoneTemplate;
            //log.Debug($"[ExplorationKillItem] Added template to cache for Zone {zone.ID}");
            
            // Add to pending saves list (will be saved during next server save cycle)
            lock (_saveLock)
            {
                _pendingTemplateSaves.Add(zoneTemplate);
                log.Debug($"[ExplorationKillItem] Added template to pending saves list (now {_pendingTemplateSaves.Count} pending)");
            }
            
            //log.Info($"[ExplorationKillItem] Created new template: '{zoneTemplate.Name}' for Zone {zone.ID} ({zoneName}) [Levels {minLevel}-{maxLevel}, Item Level {zoneLevel}]");
            
            return zoneTemplate;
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
        /// Normalize zone name for consistent item naming
        /// </summary>
        private static string GetNormalizedZoneName(string zoneName)
        {
            if (string.IsNullOrEmpty(zoneName))
                return "Unknown Lands";

            string normalized = zoneName.Trim();
            
            // Remove common articles if present
            if (normalized.StartsWith("the ", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(4);
            
            // Ensure proper capitalization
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
        /// Calculate XP value based on player level using configurable number of yellow con kills
        /// </summary>
        private int CalculateXPValue(GamePlayer player)
        {
            // Calculate XP for configured number of yellow con kills (same as TaskmasterService)
            long xpPerYellowKill = GameServer.ServerRules.GetExperienceForLiving(player.Level);
            return (int)(xpPerYellowKill * Properties.EXPLORATION_KILLS_PER_ITEM);
        }

        /// <summary>
        /// Check if player can use this item (within level range and XP limits)
        /// </summary>
        public bool CheckUsability(GamePlayer player)
        {
            // Check level requirements
            if (player.Level < LevelRequirement)
            {
                player.Out.SendMessage($"This item is too powerful for you to consume right now.", eChatType.CT_SpellResisted, eChatLoc.CL_ChatWindow);
                return false;
            }

            if (BonusLevel > 0 && player.Level > BonusLevel)
            {
                player.Out.SendMessage($"This item is too weak to be of any use to you.", eChatType.CT_SpellResisted, eChatLoc.CL_ChatWindow);
                return false;
            }
                

            // Check item usage limit for this level
            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.Settings != null)
            {
                int currentItemsUsed = btPlayer.Settings.ExplorationItemsUsedThisLevel;
                int maxItemsPerLevel = Properties.EXPLORATION_ITEMS_PER_LEVEL;

                if (currentItemsUsed >= maxItemsPerLevel)
                {
                    player.Out.SendMessage($"You have already used the maximum number of exploration items this level ({currentItemsUsed}/{maxItemsPerLevel}).", eChatType.CT_System, eChatLoc.CL_ChatWindow);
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
            if (player.IsSitting)
            {
                player.Out.SendMessage("You can't use an item while sitting!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.Settings == null)
            {
                player.Out.SendMessage("Unable to use this item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            if (!CheckUsability(player))
                return true;

            int stackCount = Count;
            int itemsUsed = 0;
            int totalXPGained = 0;
            int xpValue = CalculateXPValue(player);

            // Use items one by one until we hit our limit or run out
            for (int i = 0; i < stackCount; i++)
            {
                // Check if this item would exceed our item usage limit
                int currentItemsUsed = btPlayer.Settings.ExplorationItemsUsedThisLevel;
                int maxItemsPerLevel = Properties.EXPLORATION_ITEMS_PER_LEVEL;

                if (currentItemsUsed >= maxItemsPerLevel)
                {
                    // Hit the limit, stop here
                    if (itemsUsed == 0)
                    {
                        player.Out.SendMessage($"You have already used the maximum number of exploration items this level ({currentItemsUsed}/{maxItemsPerLevel}).", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        return true;
                    }
                    break;
                }

                // Check other validity conditions (level requirements, etc.)
                if (player.Level < LevelRequirement)
                {
                    if (itemsUsed == 0)
                    {
                        player.Out.SendMessage($"This item is too powerful for you to consume right now", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        return true;
                    }
                    break;
                }

                if (BonusLevel > 0 && player.Level > BonusLevel)
                {
                    if (itemsUsed == 0)
                    {
                        player.Out.SendMessage("You cannot use this item right now.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return true;
                    }
                    break;
                }

                // Use this item
                btPlayer.Settings.ExplorationItemsUsedThisLevel += 1;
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

            return true;
        }

        /// <summary>
        /// Override CheckValid to provide custom con color information
        /// Items appear yellow (usable), gray (too low), or red (too high) based on player level
        /// </summary>
        public override bool CheckValid(GamePlayer player)
        {
            if (!base.CheckValid(player))
                return false;
            
            // The con color is based on the item's Level property
            // We can't directly change it, but we can set the item's display level
            // to match what we want the player to see
            
            // Note: Since we can't directly override con color display without modifying
            // packet handlers, we'll provide clear feedback in the item description
            // and delve information instead
            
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
                delve.Add($"Experience Value: {CalculateXPValue(player):N0} XP");
                delve.Add($"Usable by levels {LevelRequirement} to {Math.Min(49, BonusLevel)}");
                
                // Show current usage for BTPlayers
                BTPlayer btPlayer = player as BTPlayer;
                if (btPlayer?.Settings != null && btPlayer.Level < 50)
                {
                    int currentItemsUsed = btPlayer.Settings.ExplorationItemsUsedThisLevel;
                    int maxItemsPerLevel = Properties.EXPLORATION_ITEMS_PER_LEVEL;
                    int remainingItems = maxItemsPerLevel - currentItemsUsed;

                    delve.Add($"Items remaining this level: {remainingItems}/{maxItemsPerLevel}");
                }
            }
        }
        
        /// <summary>
        /// Save all pending zone templates to database (called by server save timer)
        /// </summary>
        public static int SavePendingTemplates()
        {
            lock (_saveLock)
            {
                if (_pendingTemplateSaves.Count == 0)
                {
                    log.Debug("[ExplorationKillItem] SavePendingTemplates called - no templates to save");
                    return 0;
                }
                
                log.Info($"[ExplorationKillItem] Starting batch save of {_pendingTemplateSaves.Count} pending templates...");
                int savedCount = 0;
                List<string> savedTemplates = new List<string>();
                
                try
                {
                    // Try batch save first for better performance
                    bool batchSuccess = false;
                    try
                    {
                        batchSuccess = GameServer.Database.AddObject(_pendingTemplateSaves);
                        if (batchSuccess)
                        {
                            savedCount = _pendingTemplateSaves.Count;
                            log.Info($"[ExplorationKillItem] Successfully batch saved {savedCount} templates to database");
                            
                            // Log first few template names for verification
                            if (savedCount <= 5)
                            {
                                foreach (var template in _pendingTemplateSaves)
                                {
                                    log.Info($"[ExplorationKillItem]   - {template.Id_nb} ('{template.Name}')");
                                }
                            }
                            else
                            {
                                // Just log the first 3 if there are many
                                for (int i = 0; i < Math.Min(3, _pendingTemplateSaves.Count); i++)
                                {
                                    var template = _pendingTemplateSaves[i];
                                    log.Info($"[ExplorationKillItem]   - {template.Id_nb} ('{template.Name}')");
                                }
                                log.Info($"[ExplorationKillItem]   ... and {savedCount - 3} more");
                            }
                        }
                        else
                        {
                            log.Warn("[ExplorationKillItem] Batch save returned false, falling back to individual saves");
                        }
                    }
                    catch (Exception batchEx)
                    {
                        log.Error("[ExplorationKillItem] Batch save failed, falling back to individual saves", batchEx);
                    }
                    
                    // Fall back to individual saves if batch failed
                    if (!batchSuccess)
                    {
                        foreach (var template in _pendingTemplateSaves)
                        {
                            try
                            {
                                if (GameServer.Database.AddObject(template))
                                {
                                    savedCount++;
                                    savedTemplates.Add($"{template.Id_nb} ('{template.Name}')");
                                    log.Debug($"[ExplorationKillItem] Saved template: {template.Id_nb} - '{template.Name}'");
                                }
                                else
                                {
                                    log.Error($"[ExplorationKillItem] FAILED to save template: {template.Id_nb} - '{template.Name}'");
                                }
                            }
                            catch (Exception ex)
                            {
                                log.Error($"[ExplorationKillItem] Exception saving template: {template.Id_nb} - '{template.Name}'", ex);
                            }
                        }
                        
                        if (savedCount > 0)
                        {
                            log.Info($"[ExplorationKillItem] Individually saved {savedCount}/{_pendingTemplateSaves.Count} templates to database");
                            if (savedCount < 5)
                            {
                                // Log individual templates if there aren't too many
                                foreach (var saved in savedTemplates)
                                {
                                    log.Info($"[ExplorationKillItem]   - {saved}");
                                }
                            }
                        }
                    }
                    
                    // Clear the pending list after saving
                    _pendingTemplateSaves.Clear();
                    log.Debug("[ExplorationKillItem] Cleared pending saves list");
                }
                catch (Exception ex)
                {
                    log.Error("[ExplorationKillItem] ERROR during save of exploration templates", ex);
                }
                
                log.Info($"[ExplorationKillItem] Finished save of exploration templates - {savedCount} saved, {_pendingTemplateSaves.Count} remaining");
                
                return savedCount;
            }
        }
    }
} 
