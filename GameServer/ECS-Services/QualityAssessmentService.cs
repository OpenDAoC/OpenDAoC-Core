using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using Blackthorn.GS;

namespace DOL.GS
{
    /// <summary>
    /// Service to handle quality assessment XP tracking for enhanced items
    /// </summary>
    public static class QualityAssessmentService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(typeof(QualityAssessmentService));

        /// <summary>
        /// Gets metadata for an item, creating default if none exists
        /// </summary>
        public static ItemMetadata GetItemMetadata(DbInventoryItem item)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData == null)
                return new ItemMetadata();

            var metadata = itemData.GetMetadata();
            
            // If metadata doesn't have current values set, use item's current values
            if (metadata.CurrentQuality == 0)
                metadata.CurrentQuality = item.Quality;
            if (metadata.CurrentLevel == 0)
                metadata.CurrentLevel = item.Level;

            return metadata;
        }

        /// <summary>
        /// Updates metadata for an item
        /// </summary>
        public static void UpdateItemMetadata(DbInventoryItem item, ItemMetadata metadata)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData == null)
            {
                // Create new item data if it doesn't exist
                itemData = new DbItemData
                {
                    Id_nb = item.Id_nb,
                    IsCrafted = item.IsCrafted,
                    CraftedBy = item.Creator
                };
                GameServer.Database.AddObject(itemData);
            }

            // Update current values from item
            metadata.CurrentQuality = item.Quality;
            metadata.CurrentLevel = item.Level;

            itemData.SetMetadata(metadata);
            GameServer.Database.SaveObject(itemData);
        }

        /// <summary>
        /// Gets the original item level from metadata, falling back to ItemLevelPreEnhancement
        /// </summary>
        public static int GetOriginalItemLevel(DbInventoryItem item)
        {
            var metadata = GetItemMetadata(item);
            if (metadata.OriginalLevel > 0)
                return metadata.OriginalLevel;

            // Fallback to existing ItemLevelPreEnhancement field
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData != null && itemData.ItemLevelPreEnhancement > 0)
                return itemData.ItemLevelPreEnhancement;

            return item.Level;
        }

        /// <summary>
        /// Gets the original item quality from metadata
        /// </summary>
        public static int GetOriginalItemQuality(DbInventoryItem item)
        {
            var metadata = GetItemMetadata(item);
            return metadata.OriginalQuality > 0 ? metadata.OriginalQuality : item.Quality;
        }

        /// <summary>
        /// Initializes the quality assessment service
        /// </summary>
        public static void Initialize()
        {
            if (log.IsInfoEnabled)
                log.Info("Quality Assessment Service initialized");
        }

        /// <summary>
        /// Gets both quality assessment and skill point thresholds based on item level
        /// </summary>
        /// <param name="itemLevel">The level of the item</param>
        /// <returns>A tuple containing (qualityAssessmentThreshold, skillPointThreshold)</returns>
        public static (int pointsNeeded, int rewardEvery, int levelAndQuality) GetItemThresholds(int itemLevel)
        {
            /*
             * if (enhancementType == eCraftingSkill.ArmorCrafting ||
                enhancementType == eCraftingSkill.Tailoring ||
                enhancementType == eCraftingSkill.Fletching ||
                enhancementType == eCraftingSkill.WeaponCrafting)
            {
                if (itemLevel < 10)
                    return 3;
                else if (itemLevel < 20)
                    return 4;
                else
                    return 5;
            }
            */
            return itemLevel switch
            {
                >= 1 and <= 5 => (6, 2, 3), //3 ticks (3 levels)
                >= 6 and <= 9 => (9, 3, 3), //3 ticks (3 levels)
                >= 10 and <= 19 => (20, 5, 4), //4 levels
                >= 20 and <= 29 => (28, 7, 4), //4 levels
                >= 30 and <= 39 => (45, 9, 5), //5 levels
                >= 40 => (60, 12, 5), //5 levels
                _ => (60, 12, 5),
            }; 
        }
         
        public static int GetPointsNeededForCompletion(int itemLevel)
        {
            return GetItemThresholds(itemLevel).pointsNeeded;
        }

        /// <summary>
        /// Handles mob kill events to track XP for quality assessment
        /// </summary>
        public static void HandleMobKill(BTPlayer player, GameNPC killedNpc)
        {
            if (player == null || killedNpc == null)
                return;

            // Only track XP for green mobs and higher (con level -2 and above)
            int conLevel = player.GetConLevel(killedNpc);
            if (conLevel < -2)
                return;

            // Check if player has enhanced items equipped that are eligible for quality assessment
            var enhancedItems = GetEquippedEnhancedItems(player);
            if (enhancedItems.Count == 0)
                return;

            // Calculate XP value based on mob color and experience value
            double xpValue = CalculateQualityAssessmentXP(player, killedNpc);

            // Update XP for all equipped enhanced items
            foreach (var item in enhancedItems)
            {
                UpdateQualityAssessmentXP(player, item, xpValue);
            }
        }

        /// <summary>
        /// Calculates quality assessment XP based on mob color and experience value
        /// </summary>
        private static double CalculateQualityAssessmentXP(BTPlayer player, GameNPC killedNpc)
        {
            int conLevel = player.GetConLevel(killedNpc);
            
            // Yellow mob (con level 0) = 1 point
            if (conLevel == 0)
                return 1.0;

            // Get the experience value of the killed NPC
            long npcExperienceValue = killedNpc.ExperienceValue;
            
            // Calculate the experience value of a yellow mob at the same level
            long yellowMobExperienceValue = GameServer.ServerRules.GetExperienceForLiving(player.Level);
            
            // Calculate ratio based on experience values
            if (yellowMobExperienceValue > 0)
            {
                return (double)npcExperienceValue / yellowMobExperienceValue;
            }
            
            // Fallback to 1 point if we can't calculate properly
            return 1.0;
        }

        /// <summary>
        /// Gets all equipped enhanced items that are eligible for quality assessment
        /// </summary>
        private static List<DbInventoryItem> GetEquippedEnhancedItems(GamePlayer player)
        {
            var enhancedItems = new List<DbInventoryItem>();

            foreach (var item in player.Inventory.EquippedItems)
            {

                if (item != null && IsEnhanced(item) && IsEligibleForQualityAssessment(item))
                {
                    enhancedItems.Add(item);
                }
            } 

            return enhancedItems;
        }

        /// <summary>
        /// Checks if an item is enhanced (primary or secondary)
        /// </summary>
        private static bool IsEnhanced(DbInventoryItem item)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            return itemData != null && (itemData.EnhancementType > 0 || itemData.SecondaryEnhancementType > 0);
        }

        /// <summary>
        /// Checks if an item is eligible for quality assessment (bought or crafted in town)
        /// </summary>
        private static bool IsEligibleForQualityAssessment(DbInventoryItem item)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData == null)
                return false;

            // Item must be either bought in town or crafted in town
            return !string.IsNullOrEmpty(itemData.BoughtInTown) || !string.IsNullOrEmpty(itemData.CraftedInTown);
        }

        /// <summary>
        /// Updates quality assessment XP for an item
        /// </summary>
        private static void UpdateQualityAssessmentXP(GamePlayer player, DbInventoryItem item, double xpValue)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData == null || (itemData.EnhancementType == 0 && itemData.SecondaryEnhancementType == 0))
                return;

            // Check if item has both primary and secondary enhancements - if so, halve XP
            bool hasBothEnhancements = itemData.EnhancementType > 0 && itemData.SecondaryEnhancementType > 0;
            double adjustedXpValue = hasBothEnhancements ? xpValue * 0.5 : xpValue;

            // Handle primary enhancement quality assessment
            if (itemData.EnhancementType > 0 && !itemData.QualityAssessmentCompleted)
            {
                // Store old exp value for skill point calculation
                double oldExp = itemData.QualityAssessmentXP / 100.0;

                // Add XP (halved if item has both enhancements)
                itemData.QualityAssessmentXP += (long)(adjustedXpValue * 100); // Store as integer with 2 decimal precision

                // Get the threshold for this item level
                int pointsNeeded = GetPointsNeededForCompletion(itemData.ItemLevelPreEnhancement) * 100; // Convert to same scale
                if (itemData.QualityAssessmentXP > pointsNeeded)
                {
                    itemData.QualityAssessmentXP = pointsNeeded;
                }
                // Check if quality assessment is completed
                CheckAndAwardSkillPoints(player, item, itemData, oldExp, true); // true = primary
                if (itemData.QualityAssessmentXP >= pointsNeeded)
                {
                    CompleteQualityAssessment(player as BTPlayer, item, itemData, true); // true = primary
                } 
            }

            // Handle secondary enhancement quality assessment
            if (itemData.SecondaryEnhancementType > 0 && !itemData.SecondaryQualityAssessmentCompleted)
            {
                // Store old exp value for skill point calculation
                double oldSecondaryExp = itemData.SecondaryQualityAssessmentXP / 100.0;

                // Add XP (halved if item has both enhancements)
                itemData.SecondaryQualityAssessmentXP += (long)(adjustedXpValue * 100); // Store as integer with 2 decimal precision

                // Get the threshold for this item level
                int pointsNeeded = GetPointsNeededForCompletion(itemData.ItemLevelPreEnhancement) * 100; // Convert to same scale

                CheckAndAwardSkillPoints(player, item, itemData, oldSecondaryExp, false); // false = secondary
                // Check if secondary quality assessment is completed
                if (itemData.SecondaryQualityAssessmentXP >= pointsNeeded)
                {
                    CompleteQualityAssessment(player as BTPlayer, item, itemData, false); // false = secondary
                } 
            }

            // Save changes
            GameServer.Database.SaveObject(itemData);
        }

        /// <summary>
        /// Awards town reputation during quality assessment period
        /// </summary>
        private static void AwardTownReputation(BTPlayer player, DbInventoryItem item, DbItemData itemData)
        {
            if (player == null)
                return;

            // Determine which town to award reputation to
            string townName = null;
            if (!string.IsNullOrEmpty(itemData.BoughtInTown))
                townName = itemData.BoughtInTown;
            else if (!string.IsNullOrEmpty(itemData.CraftedInTown))
                townName = itemData.CraftedInTown;

            if (string.IsNullOrEmpty(townName))
                return;

            // Award town reputation based on item level
            int reputationGain = Math.Max(1, item.Level / 10);
            player.IncreaseEntityInfluence(townName, reputationGain);
        }

        /// <summary>
        /// Applies gradual enhancement effects at each reward threshold
        /// </summary>
        private static void ApplyGradualEnhancementEffects(GamePlayer player, DbInventoryItem item, DbItemData itemData, int rewardsToGive, bool isPrimary)
        {
            eCraftingSkill enhancementType = isPrimary ? (eCraftingSkill)itemData.EnhancementType : (eCraftingSkill)itemData.SecondaryEnhancementType;
            
            // Use metadata to get the original item level for consistent calculations
            int preEnhancementLevel = GetOriginalItemLevel(item);
            (int pointsNeeded, int rewardEvery, int levelQualityIncrease) itemThresholds = GetItemThresholds(preEnhancementLevel);
            int totalRewards = itemThresholds.pointsNeeded / itemThresholds.rewardEvery;


            if (isPrimary && itemData.EnhancementType > 0)
            {
                // Apply gradual level increases for primary enhancements
                int totalLevelsToAdd = itemThresholds.levelQualityIncrease;
                int levelsPerReward = Math.Max(1, totalLevelsToAdd / totalRewards);
                int levelsToAddNow = Math.Min(rewardsToGive * levelsPerReward, totalLevelsToAdd);
                
                if (levelsToAddNow > 0)
                {
                    int originalLevel = item.Level;
                    item.Level = Math.Min(item.Level + levelsToAddNow, 50);
                    if (item.Level > originalLevel)
                    {
                        player.Out.SendMessage($"Your {item.Name} has gained {item.Level - originalLevel} level(s)! (Level {originalLevel} -> {item.Level})", 
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        
                        // Update metadata with new level
                        var metadata = GetItemMetadata(item);
                        UpdateItemMetadata(item, metadata);
                    }
                }

                // Apply gradual quality increases
                ApplyGradualQualityIncrease(enhancementType, player, item, rewardsToGive, totalRewards, itemThresholds);

                // Apply staff focus bonuses gradually for appropriate skills
                if (IsStaff(item) && ShouldApplyFocusBonus(enhancementType))
                {
                    ApplyGradualStaffFocusBonus(player, item, rewardsToGive, totalRewards, preEnhancementLevel, enhancementType, itemThresholds);
                }
            }
            else if (!isPrimary && itemData.SecondaryEnhancementType > 0)
            {
                // Apply gradual quality increases for secondary enhancements too
                ApplyGradualQualityIncrease(enhancementType, player, item, rewardsToGive, totalRewards, itemThresholds);
                
                // Apply gradual secondary enhancement effects
                ApplyGradualSecondaryEnhancementEffects(player, item, enhancementType, rewardsToGive, totalRewards, preEnhancementLevel);
            }

            // Update the item in the player's inventory
            player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
        }


        /// <summary>
        /// Applies gradual quality increases during quality assessment
        /// </summary>
        private static void ApplyGradualQualityIncrease(eCraftingSkill enhancementType, GamePlayer player, DbInventoryItem item, int rewardsToGive, int totalRewards, (int pointsNeeded, int rewardEvery, int levelQualityIncrease) itemThresholds)
        {
            // Get original quality from metadata
            int originalQuality = GetOriginalItemQuality(item); 
             
            int targetQuality = originalQuality + itemThresholds.levelQualityIncrease;
            if (targetQuality > 100)
            {
                targetQuality = 100;
            }
            // Calculate quality increase per reward
            int totalQualityToAdd = targetQuality - originalQuality;
            if (totalQualityToAdd <= 0)
                return; // Item is already at target quality
                
            int qualityPerReward = Math.Max(1, totalQualityToAdd / totalRewards);
            int qualityToAddNow = Math.Min(rewardsToGive * qualityPerReward, totalQualityToAdd);
            
            if (qualityToAddNow > 0)
            {
                int currentQuality = item.Quality;
                item.Quality = Math.Min(item.Quality + qualityToAddNow, targetQuality);
                
                if (item.Quality > currentQuality)
                {
                    player.Out.SendMessage($"Your {item.Name} quality has improved! ({currentQuality}% -> {item.Quality}%)", 
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        
                    // Update metadata with new quality
                    var metadata = GetItemMetadata(item);
                    UpdateItemMetadata(item, metadata);
                        
                    // Special message for reaching masterpiece quality
                    if (item.Quality == 100 && currentQuality < 100)
                    {
                        player.Out.SendMessage($"Your {item.Name} has achieved masterpiece quality!", 
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        player.Out.SendPlaySound(eSoundType.Craft, 0x04);
                    }
                }
            }
        }

        /// <summary>
        /// Applies gradual staff focus bonuses
        /// </summary>
        private static void ApplyGradualStaffFocusBonus(GamePlayer player, DbInventoryItem item, int rewardsToGive, int totalRewards, int preEnhancementLevel, eCraftingSkill enhancementType, (int pointsNeeded, int rewardEvery, int levelQualityIncrease) itemThresholds)
        {
            // Find existing focus slot or create new one
            int focusSlot = -1;
            
            // Check existing bonuses for AllFocusLevels
            for (int i = 1; i <= 10; i++)
            {
                eProperty bonusType = (eProperty)GetBonusType(item, i);
                if (bonusType == eProperty.AllFocusLevels)
                {
                    focusSlot = i;
                    break;
                }
            }
            
            // If no existing AllFocusLevels bonus, find first empty slot
            if (focusSlot == -1)
            {
                for (int i = 1; i <= 10; i++)
                {
                    eProperty bonusType = (eProperty)GetBonusType(item, i);
                    if (bonusType == eProperty.Undefined)
                    {
                        focusSlot = i;
                        SetBonusType(item, focusSlot, (int)eProperty.AllFocusLevels);
                        break;
                    }
                }
            }
            
            // Apply gradual focus bonus - target focus should be the final item level after all enhancements
            if (focusSlot != -1)
            {
                // Calculate target focus based on original level + total level increases from primary enhancement
                int totalLevelIncrease = itemThresholds.levelQualityIncrease;
                int targetFocusValue = Math.Min(preEnhancementLevel + totalLevelIncrease, 50);
                
                int focusPerReward = Math.Max(1, targetFocusValue / totalRewards);
                int focusToAddNow = rewardsToGive * focusPerReward;
                
                int currentFocusValue = GetBonus(item, focusSlot);
                int newFocusValue = Math.Min(currentFocusValue + focusToAddNow, targetFocusValue);
                
                if (newFocusValue > currentFocusValue)
                {
                    SetBonus(item, focusSlot, newFocusValue);
                    player.Out.SendMessage($"Your {item.Name} focus bonus increased to {newFocusValue}!", 
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
        }

        /// <summary>
        /// Applies gradual secondary enhancement effects
        /// </summary>
        private static void ApplyGradualSecondaryEnhancementEffects(GamePlayer player, DbInventoryItem item, eCraftingSkill enhancementType, int rewardsToGive, int totalRewards, int preEnhancementLevel)
        {
            if (enhancementType == eCraftingSkill.SpellCrafting)
            {
                // Apply gradual spellcrafting stat bonus
                ApplyGradualSpellcraftingStatBonus(player, item, rewardsToGive, totalRewards, preEnhancementLevel);
            }
            else if (enhancementType == eCraftingSkill.Alchemy)
            {
                // Apply gradual alchemy proc effects
                ApplyGradualAlchemyProcEffects(player, item, rewardsToGive, totalRewards, preEnhancementLevel);
            }
        }

        /// <summary>
        /// Applies gradual spellcrafting stat bonuses
        /// </summary>
        private static void ApplyGradualSpellcraftingStatBonus(GamePlayer player, DbInventoryItem item, int rewardsToGive, int totalRewards, int preEnhancementLevel)
        {
            // Find a beneficial stat to add or enhance existing one
            var lackingStat = FindPlayerLackingStat(player as BTPlayer, item);
            if (lackingStat != eProperty.Undefined)
            {
                // Calculate total utility based on original enhancement level
                double totalUtility = preEnhancementLevel;
                double utilityPerReward = totalUtility / totalRewards;
                double utilityToAddNow = rewardsToGive * utilityPerReward;
                
                int statValueToAdd = CalculateStatValueFromUtility(lackingStat, utilityToAddNow);
                
                if (statValueToAdd > 0)
                {
                    // Try to add to existing stat or create new one
                    AddOrEnhanceStatToItem(item, lackingStat, statValueToAdd);
                    
                    player.Out.SendMessage($"Your {item.Name} has gained +{statValueToAdd} {GetPropertyDisplayName(lackingStat)} from spellcrafting!", 
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
        }

        /// <summary>
        /// Applies gradual alchemy proc effects
        /// </summary>
        private static void ApplyGradualAlchemyProcEffects(GamePlayer player, DbInventoryItem item, int rewardsToGive, int totalRewards, int preEnhancementLevel)
        {
            // This could be expanded to gradually improve proc chance/damage
            player.Out.SendMessage($"Your {item.Name} alchemy enhancement is strengthening...", 
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Adds stat to item or enhances existing stat
        /// </summary>
        private static void AddOrEnhanceStatToItem(DbInventoryItem item, eProperty property, int value)
        {
            // First check if the stat already exists and enhance it
            for (int i = 1; i <= 10; i++)
            {
                if (GetBonusType(item, i) == (int)property)
                {
                    int currentValue = GetBonus(item, i);
                    SetBonus(item, i, currentValue + value);
                    return;
                }
            }
            
            // If stat doesn't exist, add it to first empty slot
            AddStatToItem(item, property, value);
        }

        /// <summary>
        /// Applies the actual enhancement effects to the item during quality assessment completion
        /// </summary>
        private static void ApplyEnhancementEffects(BTPlayer player, DbInventoryItem item, DbItemData itemData, bool isPrimary)
        {
            // Most effects are now applied gradually, so this method handles final completion effects only
            // This can be used for any effects that should only happen at completion rather than gradually
            
            // Update the item in the player's inventory
            player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
        }

        /*

        /// <summary>
        /// Gets levels to add based on enhancement type and item level
        /// </summary>
        private static int GetLevelsAndQualityToAdd(eCraftingSkill enhancementType, int itemLevel)
        {
            if (enhancementType == eCraftingSkill.ArmorCrafting ||
                enhancementType == eCraftingSkill.Tailoring ||
                enhancementType == eCraftingSkill.Fletching ||
                enhancementType == eCraftingSkill.WeaponCrafting)
            {
                if (itemLevel < 10)
                    return 3;
                else if (itemLevel < 20)
                    return 4;
                else
                    return 5;
            }
            return 0;
        }*/

        /// <summary>
        /// Checks if focus bonus should be applied for this enhancement type
        /// </summary>
        private static bool ShouldApplyFocusBonus(eCraftingSkill enhancementType)
        {
            return enhancementType == eCraftingSkill.Fletching ||
                   enhancementType == eCraftingSkill.SpellCrafting ||
                   enhancementType == eCraftingSkill.Alchemy;
        }



        /// <summary>
        /// Helper method to get bonus value from item
        /// </summary>
        private static int GetBonus(DbInventoryItem item, int slot)
        {
            return slot switch
            {
                1 => item.Bonus1,
                2 => item.Bonus2,
                3 => item.Bonus3,
                4 => item.Bonus4,
                5 => item.Bonus5,
                6 => item.Bonus6,
                7 => item.Bonus7,
                8 => item.Bonus8,
                9 => item.Bonus9,
                10 => item.Bonus10,
                _ => 0
            };
        }

        /// <summary>
        /// Completes the quality assessment process and applies enhancement effects plus completion rewards
        /// </summary>
        private static void CompleteQualityAssessment(BTPlayer player, DbInventoryItem item, DbItemData itemData, bool isPrimary)
        {
            if (player == null)
                return;

            if (isPrimary && itemData.QualityAssessmentCompleted)
                return;
                
            if (!isPrimary && itemData.SecondaryQualityAssessmentCompleted)
                return;

            // Mark as completed
            if (isPrimary)
                itemData.QualityAssessmentCompleted = true;
            else
                itemData.SecondaryQualityAssessmentCompleted = true;

            // Apply enhancement effects (this is when the actual enhancement happens!)
            ApplyEnhancementEffects(player, item, itemData, isPrimary);

            // Award completion rewards
            AwardCompletionXP(player, item);
            RepairItemCondition(player, item);
            ApplyWeaponColor(player, item);
            AddPlayerLackingStat(player, item, itemData);

            // Notify player
            string enhancementType = isPrimary ? "Primary" : "Secondary";
            player.Out.SendMessage($"{enhancementType} quality assessment of {item.Name} completed! Enhancement effects have been applied and you have received various rewards.", 
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            log.Info($"Player {player.Name} completed {enhancementType.ToLower()} quality assessment for {item.Name}");
        }

        /// <summary>
        /// Awards XP equal to 1 yellow mob
        /// </summary>
        private static void AwardCompletionXP(BTPlayer player, DbInventoryItem item)
        {
            // Calculate XP equivalent to 1 yellow mob (con level 0)
            long xpReward = GameServer.ServerRules.GetExperienceForLiving(player.Level);
            
            if (xpReward > 0)
            {
                player.GainExperience(eXPSource.NPC, xpReward);
                player.Out.SendMessage($"You gain {xpReward} experience from completing quality assessment!", 
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Automatically repairs item condition to full
        /// </summary>
        private static void RepairItemCondition(BTPlayer player, DbInventoryItem item)
        {
            if (item.Condition < item.MaxCondition)
            {
                item.Condition = item.MaxCondition;
                player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                player.Out.SendMessage($"Your {item.Name} has been automatically repaired!", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Applies gray color (17) to weapons without color
        /// </summary>
        private static void ApplyWeaponColor(BTPlayer player, DbInventoryItem item)
        {
            // Check if item is a weapon and has no color
            if (IsWeapon(item) && item.Color == 0)
            {
                item.Color = 17; // Gray color (Iron color ID)
                player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                player.Out.SendMessage($"Your {item.Name} has gained a gray metallic finish!", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Adds a stat that the player is lacking for player-crafted items
        /// </summary>
        private static void AddPlayerLackingStat(BTPlayer player, DbInventoryItem item, DbItemData itemData)
        {
            // Only apply to player-crafted items
            if (!itemData.IsCrafted)
                return;

            // Calculate utility value (+/- 25% of item level)
            double baseUtility = item.Level;
            double variance = baseUtility * 0.25; // 25% variance
            double utilityValue = baseUtility + (Util.RandomDouble() * variance * 2) - variance; // +/- 25%
            utilityValue = Math.Max(1, utilityValue); // Minimum 1 utility

            // Find a stat the player is lacking
            var lackingStat = FindPlayerLackingStat(player, item);
            if (lackingStat != eProperty.Undefined)
            {
                // Convert utility to stat value based on property type
                int statValue = CalculateStatValueFromUtility(lackingStat, utilityValue);
                
                // Add the stat to the item
                AddStatToItem(item, lackingStat, statValue);
                
                player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                player.Out.SendMessage($"Your {item.Name} has gained +{statValue} {GetPropertyDisplayName(lackingStat)}!", 
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Finds a stat that the player is lacking
        /// </summary>
        private static eProperty FindPlayerLackingStat(BTPlayer player, DbInventoryItem item)
        {
            var possibleStats = new List<eProperty>();
            
            // Check stats (1-8)
            for (int i = (int)eProperty.Stat_First; i <= (int)eProperty.Stat_Last; i++)
            {
                var property = (eProperty)i;
                if (player.GetModified(property) < GetStatCap(player, property))
                    possibleStats.Add(property);
            }
            
            // Check resists (11-19)
            for (int i = (int)eProperty.Resist_First; i <= (int)eProperty.Resist_Last; i++)
            {
                var property = (eProperty)i;
                if (player.GetModified(property) < GetResistCap(player, property))
                    possibleStats.Add(property);
            }
            
            // Check health and power
            if (player.GetModified(eProperty.MaxHealth) < GetHealthCap(player))
                possibleStats.Add(eProperty.MaxHealth);
            if (player.GetModified(eProperty.MaxMana) < GetPowerCap(player))
                possibleStats.Add(eProperty.MaxMana);
            
            // Check relevant skills based on item type
            var relevantSkills = GetRelevantSkills(player, item);
            foreach (var skill in relevantSkills)
            {
                if (player.GetModified(skill) < GetSkillCap(player, skill))
                    possibleStats.Add(skill);
            }
            
            // Return random lacking stat or undefined if none found
            return possibleStats.Count > 0 ? possibleStats[Util.Random(possibleStats.Count)] : eProperty.Undefined;
        }

        /// <summary>
        /// Calculates stat value from utility value based on property type
        /// </summary>
        private static int CalculateStatValueFromUtility(eProperty property, double utilityValue)
        {
            // Different property types have different utility-to-value ratios
            if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                return (int)(utilityValue / 0.6667); // Stats: utility * 0.6667
            else if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last)
                return (int)(utilityValue / 2.0); // Resists: utility * 2
            else if (property == eProperty.MaxHealth)
                return (int)(utilityValue / 0.25); // Health: utility * 0.25
            else if (property == eProperty.MaxMana)
                return (int)(utilityValue / 1.0); // Power: utility * 1
            else if (property >= eProperty.Skill_First && property <= eProperty.Skill_Last)
                return (int)(utilityValue / 5.0); // Skills: utility * 5
            else
                return (int)utilityValue; // Default 1:1 ratio
        }

        /// <summary>
        /// Adds a stat to an item
        /// </summary>
        private static void AddStatToItem(DbInventoryItem item, eProperty property, int value)
        {
            // Find first empty bonus slot
            for (int i = 1; i <= 10; i++)
            {
                if (GetBonusType(item, i) == 0)
                {
                    SetBonusType(item, i, (int)property);
                    SetBonus(item, i, value);
                    return;
                }
            }
            
            // If no empty slot, try extra bonus
            if (item.ExtraBonusType == 0)
            {
                item.ExtraBonusType = (int)property;
                item.ExtraBonus = value;
            }
        }

        /// <summary>
        /// Helper methods for bonus manipulation
        /// </summary>
        private static int GetBonusType(DbInventoryItem item, int slot)
        {
            return slot switch
            {
                1 => item.Bonus1Type,
                2 => item.Bonus2Type,
                3 => item.Bonus3Type,
                4 => item.Bonus4Type,
                5 => item.Bonus5Type,
                6 => item.Bonus6Type,
                7 => item.Bonus7Type,
                8 => item.Bonus8Type,
                9 => item.Bonus9Type,
                10 => item.Bonus10Type,
                _ => 0
            };
        }

        private static void SetBonusType(DbInventoryItem item, int slot, int type)
        {
            switch (slot)
            {
                case 1: item.Bonus1Type = type; break;
                case 2: item.Bonus2Type = type; break;
                case 3: item.Bonus3Type = type; break;
                case 4: item.Bonus4Type = type; break;
                case 5: item.Bonus5Type = type; break;
                case 6: item.Bonus6Type = type; break;
                case 7: item.Bonus7Type = type; break;
                case 8: item.Bonus8Type = type; break;
                case 9: item.Bonus9Type = type; break;
                case 10: item.Bonus10Type = type; break;
            }
        }

        private static void SetBonus(DbInventoryItem item, int slot, int value)
        {
            switch (slot)
            {
                case 1: item.Bonus1 = value; break;
                case 2: item.Bonus2 = value; break;
                case 3: item.Bonus3 = value; break;
                case 4: item.Bonus4 = value; break;
                case 5: item.Bonus5 = value; break;
                case 6: item.Bonus6 = value; break;
                case 7: item.Bonus7 = value; break;
                case 8: item.Bonus8 = value; break;
                case 9: item.Bonus9 = value; break;
                case 10: item.Bonus10 = value; break;
            }
        }

        /// <summary>
        /// Checks if item is a weapon
        /// </summary>
        private static bool IsWeapon(DbInventoryItem item)
        {
            return item.Object_Type >= (int)eObjectType._FirstWeapon && item.Object_Type <= (int)eObjectType._LastWeapon;
        }

        /// <summary>
        /// Checks if the item is a staff
        /// </summary>
        private static bool IsStaff(DbInventoryItem item)
        {
            return item.Object_Type == (int)eObjectType.Staff || item.Object_Type == (int)eObjectType.MaulerStaff;
        }

        /// <summary>
        /// Gets relevant skills for an item type
        /// </summary>
        private static List<eProperty> GetRelevantSkills(BTPlayer player, DbInventoryItem item)
        {
            var skills = new List<eProperty>();
            
            // Add weapon skills based on item type
            if (IsWeapon(item))
            {
                // Add weapon-specific skills based on object type
                // This is a simplified version - you might want to expand this
                switch ((eObjectType)item.Object_Type)
                {
                    case eObjectType.SlashingWeapon:
                        skills.Add(eProperty.Skill_Slashing);
                        break;
                    case eObjectType.ThrustWeapon:
                        skills.Add(eProperty.Skill_Thrusting);
                        break;
                    case eObjectType.CrushingWeapon:
                        skills.Add(eProperty.Skill_Crushing);
                        break;
                    // Add more weapon types as needed
                }
            }
            
            return skills;
        }

        /// <summary>
        /// Helper methods for stat caps
        /// </summary>
        private static int GetStatCap(BTPlayer player, eProperty property)
        {
            return (int)(player.Level * 1.5) + 50; // Base stat cap
        }

        private static int GetResistCap(BTPlayer player, eProperty property)
        {
            return player.Level + 26; // Base resist cap
        }

        private static int GetHealthCap(BTPlayer player)
        {
            return player.Level * 4 + 200; // Base health cap
        }

        private static int GetPowerCap(BTPlayer player)
        {
            return player.Level * 2 + 100; // Base power cap
        }

        private static int GetSkillCap(BTPlayer player, eProperty property)
        {
            return player.Level + 50; // Base skill cap
        }

        /// <summary>
        /// Gets display name for a property
        /// </summary>
        private static string GetPropertyDisplayName(eProperty property)
        {
            return property switch
            {
                eProperty.Strength => "Strength",
                eProperty.Dexterity => "Dexterity",
                eProperty.Constitution => "Constitution",
                eProperty.Quickness => "Quickness",
                eProperty.Intelligence => "Intelligence",
                eProperty.Piety => "Piety",
                eProperty.Empathy => "Empathy",
                eProperty.Charisma => "Charisma",
                eProperty.MaxHealth => "Hit Points",
                eProperty.MaxMana => "Power",
                eProperty.Resist_Body => "Body Resistance",
                eProperty.Resist_Cold => "Cold Resistance",
                eProperty.Resist_Crush => "Crush Resistance",
                eProperty.Resist_Energy => "Energy Resistance",
                eProperty.Resist_Heat => "Heat Resistance",
                eProperty.Resist_Matter => "Matter Resistance",
                eProperty.Resist_Slash => "Slash Resistance",
                eProperty.Resist_Spirit => "Spirit Resistance",
                eProperty.Resist_Thrust => "Thrust Resistance",
                _ => property.ToString()
            };
        }

        /// <summary>
        /// Checks if skill point threshold is reached and awards skill points plus gradual enhancement effects
        /// </summary>
        private static void CheckAndAwardSkillPoints(GamePlayer player, DbInventoryItem item, DbItemData itemData, double oldExp, bool isPrimary)
        {

            int pointsNeeded = GetItemThresholds(itemData.ItemLevelPreEnhancement).pointsNeeded;
            int rewardEvery = GetItemThresholds(itemData.ItemLevelPreEnhancement).rewardEvery;
            
            double newExp;
            eCraftingSkill enhancementType;
            
            if (isPrimary)
            {
                newExp = itemData.QualityAssessmentXP / 100.0; // Convert from stored integer
                enhancementType = (eCraftingSkill)itemData.EnhancementType;
            }
            else
            {
                newExp = itemData.SecondaryQualityAssessmentXP / 100.0; // Convert from stored integer
                enhancementType = (eCraftingSkill)itemData.SecondaryEnhancementType;
            }


            //0-10 



            //8-9
            //rewardEvery = 3
            //

            // Calculate how many rewards were already given based on old exp
            int oldRewards = (int)(oldExp / rewardEvery);
            
            // Calculate how many rewards should be given based on new exp
            int newRewards = (int)(newExp / rewardEvery);
            
            // Calculate how many additional rewards to give
            int rewardsToGive = newRewards - oldRewards;
            
            if (rewardsToGive > 0)
            {
                AwardSkillPoints(player, item, rewardsToGive, enhancementType, isPrimary);
                
                // Award town reputation at craft skill tick rate (same rate as skill points)
                AwardTownReputation(player as BTPlayer, item, itemData);
                
                // Apply gradual enhancement effects
                ApplyGradualEnhancementEffects(player, item, itemData, rewardsToGive, isPrimary);
            }
        }

        /// <summary>
        /// Awards skill points to the crafter and enhancer of the item
        /// </summary>
        private static void AwardSkillPoints(GamePlayer currentPlayer, DbInventoryItem item, int skillPoints, eCraftingSkill enhancementType, bool isPrimary)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData == null)
                return;

            string enhancementTypeName = GetEnhancementTypeName(enhancementType);
            var secondarySkills = GetSecondarySkills(enhancementType); 
            string targetEnhancer;
            if (isPrimary)
            {
                targetEnhancer = itemData.EnhancedBy;
            }
            else
            {
                targetEnhancer = itemData.SecondaryEnhancedBy;
            }
            string enhancementStage = isPrimary ? "enhanced" : "secondary enhanced";

            // Check if crafter and enhancer are the same person
            bool samePerson = !string.IsNullOrEmpty(targetEnhancer) && 
                             !string.IsNullOrEmpty(itemData.CraftedBy) && 
                             targetEnhancer == itemData.CraftedBy;

            // Award skill points to the enhancer (if exists)
            if (!string.IsNullOrEmpty(targetEnhancer))
            {
                var enhancer = FindPlayerByName(targetEnhancer);
                if (enhancer != null)
                {
                    // Award main skill point (the enhancement type)
                    enhancer.GainCraftingSkill(enhancementType, skillPoints);

                    // Award all relevant secondary craft skills based on enhancement type
                    foreach (var skill in secondarySkills)
                    {
                        enhancer.GainCraftingSkill(skill, skillPoints);
                    }

                    // Update crafting skills display
                    enhancer.Out.SendUpdateCraftingSkills();

                    // Send message to enhancer
                    string roleText = samePerson ? $"{enhancementStage} and crafted" : enhancementStage;
                    enhancer.Out.SendMessage(
                        $"Your {roleText} item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from quality assessment!", 
                        eChatType.CT_Important, 
                        eChatLoc.CL_SystemWindow);

                    log.Info($"Player {enhancer.Name} awarded {skillPoints} crafting skill points from quality assessment of {enhancementStage} item {item.Name} (Enhancement: {enhancementType})");
                }
                else
                {
                    // Player is offline, get character ID and insert login reward
                    var character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(targetEnhancer));
                    if (character != null)
                    {
                        string roleText = samePerson ? $"{enhancementStage} and crafted" : enhancementStage;
                        var loginReward = new DbCharacterLoginReward
                        {
                            Character_ID = character.ObjectId,
                            Type = "crafting_skill_points",
                            Message = $"Your {roleText} item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from quality assessment!",
                            Data = System.Text.Json.JsonSerializer.Serialize(new
                            {
                                enhancementType = (int)enhancementType,
                                skillPoints = skillPoints,
                                secondarySkills = secondarySkills.Select(s => (int)s).ToArray(),
                                itemName = item.Name,
                                enhancementTypeName = enhancementTypeName
                            })
                        };
                        
                        GameServer.Database.AddObject(loginReward);
                        
                        log.Info($"Player {targetEnhancer} is offline - {skillPoints} crafting skill points queued for next login from quality assessment of {enhancementStage} item {item.Name} (Enhancement: {enhancementType})");
                    }
                    else
                    {
                        log.Warn($"Character {targetEnhancer} not found in database - skill points not awarded for quality assessment of {item.Name}");
                    }
                }
            }

            // Award skill points to the crafter (if exists and different from enhancer)
            if (!string.IsNullOrEmpty(itemData.CraftedBy) && !samePerson)
            {
                var crafter = FindPlayerByName(itemData.CraftedBy);
                if (crafter != null)
                {
                    // Award main skill point (the enhancement type)
                    crafter.GainCraftingSkill(enhancementType, skillPoints);

                    // Award all relevant secondary craft skills based on enhancement type
                    foreach (var skill in secondarySkills)
                    {
                        crafter.GainCraftingSkill(skill, skillPoints);
                    }

                    // Update crafting skills display
                    crafter.Out.SendUpdateCraftingSkills();

                    // Send message to crafter
                    crafter.Out.SendMessage(
                        $"Your crafted item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from quality assessment!", 
                        eChatType.CT_Important, 
                        eChatLoc.CL_SystemWindow);

                    log.Info($"Player {crafter.Name} awarded {skillPoints} crafting skill points from quality assessment of crafted item {item.Name} (Enhancement: {enhancementType})");
                }
                else
                {
                    // Player is offline, get character ID and insert login reward
                    var character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(itemData.CraftedBy));
                    if (character != null)
                    {
                        var loginReward = new DbCharacterLoginReward
                        {
                            Character_ID = character.ObjectId,
                            Type = "crafting_skill_points",
                            Message = $"Your crafted item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from quality assessment!",
                            Data = System.Text.Json.JsonSerializer.Serialize(new
                            {
                                enhancementType = (int)enhancementType,
                                skillPoints = skillPoints,
                                secondarySkills = secondarySkills.Select(s => (int)s).ToArray(),
                                itemName = item.Name,
                                enhancementTypeName = enhancementTypeName
                            })
                        };
                        
                        GameServer.Database.AddObject(loginReward);
                        
                        log.Info($"Player {itemData.CraftedBy} is offline - {skillPoints} crafting skill points queued for next login from quality assessment of crafted item {item.Name} (Enhancement: {enhancementType})");
                    }
                    else
                    {
                        log.Warn($"Character {itemData.CraftedBy} not found in database - skill points not awarded for quality assessment of {item.Name}");
                    }
                }
            }

            // Send message to current player about the skill point awards
            string recipients = "";
            if (!string.IsNullOrEmpty(targetEnhancer))
            {
                if (samePerson)
                    recipients += $" crafter/{enhancementStage} ({targetEnhancer})";
                else
                    recipients += $" {enhancementStage} ({targetEnhancer})";
            }
            if (!string.IsNullOrEmpty(itemData.CraftedBy) && !samePerson)
                recipients += $" crafter ({itemData.CraftedBy})";
            
            if (!string.IsNullOrEmpty(recipients))
            {
                int totalAwarded = samePerson ? skillPoints : 
                                  (!string.IsNullOrEmpty(itemData.CraftedBy) && !string.IsNullOrEmpty(targetEnhancer) ? skillPoints * 2 : skillPoints);
                string qaStage = isPrimary ? "Primary" : "Secondary";
                currentPlayer.Out.SendMessage(
                    $"{qaStage} quality assessment of {item.Name} awarded {totalAwarded} {enhancementTypeName} skill points to{recipients}!", 
                    eChatType.CT_System, 
                    eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Finds a player by name among currently online players
        /// </summary>
        private static GamePlayer FindPlayerByName(string playerName)
        {
            if (string.IsNullOrEmpty(playerName))
                return null;

            return ClientService.GetPlayerByExactName(playerName);
        }

        /// <summary>
        /// Gets secondary skills for a given enhancement type
        /// </summary>
        private static List<eCraftingSkill> GetSecondarySkills(eCraftingSkill enhancementType)
        {
            return EnhancementManager.GetSecondaries(enhancementType); 
        }

        /// <summary>
        /// Gets the display name for an enhancement type
        /// </summary>
        private static string GetEnhancementTypeName(eCraftingSkill enhancementType)
        {
            return CraftingMgr.GetSkillFriendlyName(enhancementType);
        }

        /// <summary>
        /// Gets quality assessment progress for an item
        /// </summary>
        public static void GetQualityAssessmentProgress(GamePlayer player, GameInventoryItem item)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData == null || (itemData.EnhancementType == 0 && itemData.SecondaryEnhancementType == 0))
            {
                player.Out.SendMessage("This item has no quality assessment progress.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Get metadata for additional information
            var metadata = GetItemMetadata(item);

            player.Out.SendMessage($"Quality Assessment Progress for {item.Name}:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            // Show original vs current level and quality from metadata
            int originalLevel = GetOriginalItemLevel(item);
            int originalQuality = GetOriginalItemQuality(item);
            if (originalLevel > 0 || originalQuality > 0)
            {
                player.Out.SendMessage($"Original: Level {originalLevel}, Quality {originalQuality}% | Current: Level {item.Level}, Quality {item.Quality}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            // Show crafted and enhanced dates if available
            if (metadata.CraftedDate != default(DateTime))
            {
                player.Out.SendMessage($"Crafted: {metadata.CraftedDate:yyyy-MM-dd HH:mm} UTC", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            if (metadata.EnhancedDate.HasValue)
            {
                player.Out.SendMessage($"Enhanced: {metadata.EnhancedDate.Value:yyyy-MM-dd HH:mm} UTC", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            // Show primary enhancement progress
            if (itemData.EnhancementType > 0)
            {
                if (itemData.QualityAssessmentCompleted)
                {
                    player.Out.SendMessage($"Primary quality assessment is completed!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    double progressXP = itemData.QualityAssessmentXP / 100.0; // Convert back from stored integer
                    int totalNeeded = GetPointsNeededForCompletion(originalLevel); // Use original level for thresholds
                    string enhancementTypeName = GetEnhancementTypeName((eCraftingSkill)itemData.EnhancementType);

                    player.Out.SendMessage($"Primary Enhancement ({enhancementTypeName}):", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"Progress: {progressXP:F2}/{totalNeeded} points (need {totalNeeded - progressXP:F2} more points)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            // Show secondary enhancement progress
            if (itemData.SecondaryEnhancementType > 0)
            {
                if (itemData.SecondaryQualityAssessmentCompleted)
                {
                    player.Out.SendMessage($"Secondary quality assessment is completed!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    double secondaryProgressXP = itemData.SecondaryQualityAssessmentXP / 100.0; // Convert back from stored integer
                    int totalNeeded = GetPointsNeededForCompletion(originalLevel); // Use original level for thresholds
                    string secondaryEnhancementTypeName = GetEnhancementTypeName((eCraftingSkill)itemData.SecondaryEnhancementType);

                    player.Out.SendMessage($"Secondary Enhancement ({secondaryEnhancementTypeName}):", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"Progress: {secondaryProgressXP:F2}/{totalNeeded} points (need {totalNeeded - secondaryProgressXP:F2} more points)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            player.Out.SendMessage($"Yellow mobs give 1 point, other mobs give points based on their experience value", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            // Show town reputation info
            string townName = !string.IsNullOrEmpty(itemData.BoughtInTown) ? itemData.BoughtInTown : itemData.CraftedInTown;
            if (!string.IsNullOrEmpty(townName))
            {
                player.Out.SendMessage($"Town Reputation: Gaining reputation with {townName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Marks an item as deleted in the database
        /// </summary>
        /// <param name="item">The item to mark as deleted</param>
        public static void MarkItemAsDeleted(DbInventoryItem item)
        {
            if (item == null)
                return;

            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData != null)
            {
                itemData.Deleted = true;
                GameServer.Database.SaveObject(itemData);
                
                log.Info($"Item {item.Name} (ID: {item.Id_nb}) marked as deleted in database");
            }
        }
    }
} 