using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;
using System.Linq;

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
            var itemData = item.ItemData;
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
            var itemData = item.ItemData;
            if (itemData == null)
            {
                // Create new item data if it doesn't exist
                itemData = new DbItemData
                {
                    ObjectId  = item.ObjectId,
                    IsCrafted = item.IsCrafted,
                    CraftedBy = item.Creator
                };
                item.ItemData = itemData;
                itemData.Dirty = true;
            }

            // Update current values from item
            metadata.CurrentQuality = item.Quality;
            metadata.CurrentLevel = item.Level;
            itemData.SetMetadata(metadata);
            itemData.Dirty = true; 
        }

        public static void SetEnhancementRewardPolicy(ItemMetadata metadata, bool awardsSkillPoints, bool awardsCompletionXp)
        {
            if (metadata?.AdditionalData == null)
                return;

            metadata.AdditionalData.EnhancementAwardsSkillPoints = awardsSkillPoints;
            metadata.AdditionalData.EnhancementAwardsCompletionXp = awardsCompletionXp;
        }

        public static List<string> GetEnhancerNames(DbItemData itemData)
        {
            var names = new List<string>();
            if (itemData == null)
                return names;

            AddUniqueName(names, itemData.EnhancedBy);
            AddUniqueName(names, itemData.AlchemyEnhancedBy);
            AddUniqueName(names, itemData.SpellcraftEnhancedBy);
            return names;
        }

        public static string GetEnhancerDisplayText(DbItemData itemData)
        {
            var names = GetEnhancerNames(itemData);
            if (names.Count == 0)
                return string.Empty;

            return string.Join(", ", names);
        }

        private static void AddUniqueName(List<string> names, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;

            if (!names.Contains(value))
                names.Add(value);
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
            var itemData = item.ItemData;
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
        public static (int pointsNeeded, int rewardEvery, int levelAndQuality, int totalTicks) GetItemThresholds(int itemLevel)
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
                >= 0 and <= 5 => (12, 4, 3, 3), //3 ticks (3 levels)
                >= 6 and <= 9 => (18, 6, 3, 3), //3 ticks (3 levels)
                >= 10 and <= 14 => (30, 10, 3, 3), //3 levels
                >= 15 and <= 19 => (45, 15, 3, 3), //3 levels
                >= 20 and <= 29 => (60, 20, 3, 3), //3 levels
                >= 30 and <= 39 => (90, 30, 3, 3), //3 levels
                >= 40 => (120, 40, 3, 3), //3 levels
                _ => (120, 40, 3, 3)
            }; 
        }
         
        public static int GetPointsNeededForCompletion(int itemLevel)
        {
            return GetItemThresholds(itemLevel).pointsNeeded;
        }

        /// <summary>
        /// Every enhancement awakens in this many equal steps.
        /// </summary>
        public const int AwakeningSteps = 3;

        /// <summary>
        /// The part of a full-strength value an enhancement has reached after the given number of awakening steps.
        /// </summary>
        public static int GetAwakenedValue(int fullValue, int step)
        {
            if (step <= 0 || fullValue <= 0)
                return 0;

            if (step >= AwakeningSteps)
                return fullValue;

            return (int)Math.Round(fullValue * step / (double)AwakeningSteps, MidpointRounding.AwayFromZero);
        }

        public static double GetAwakenedValue(double fullValue, int step)
        {
            if (step <= 0 || fullValue <= 0)
                return 0;

            if (step >= AwakeningSteps)
                return fullValue;

            return Math.Round(fullValue * step / AwakeningSteps, 1, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// The awakening step an item's shared progress has reached, from 0 to AwakeningSteps.
        /// </summary>
        public static int GetAwakeningStep(DbItemData itemData)
        {
            if (itemData == null || !HasAnyEnhancement(itemData))
                return 0;

            if (itemData.QualityAssessmentCompleted)
                return AwakeningSteps;

            int rewardEvery = GetItemThresholds(itemData.ItemLevelPreEnhancement).rewardEvery;
            if (rewardEvery <= 0)
                return 0;

            return Math.Clamp((int)(itemData.QualityAssessmentXP / 100.0 / rewardEvery), 0, AwakeningSteps);
        }

        public static (int step, int points, int pointsNeeded) GetAwakeningProgress(DbItemData itemData)
        {
            if (itemData == null || !HasAnyEnhancement(itemData))
                return (0, 0, 0);

            int pointsNeeded = GetPointsNeededForCompletion(itemData.ItemLevelPreEnhancement);
            int points = itemData.QualityAssessmentCompleted
                ? pointsNeeded
                : (int)Math.Min(pointsNeeded, itemData.QualityAssessmentXP / 100);
            return (GetAwakeningStep(itemData), points, pointsNeeded);
        }

        public static int GetCrafterSkillPointsOnCompletion(GamePlayer enhancingPlayer, GameInventoryItem item, eCraftingSkill enhancementType)
        {
            var itemData = item?.ItemData;
            if (!AwardsBaseCrafterSkillPoints(enhancementType) || string.IsNullOrEmpty(itemData?.CraftedBy))
            {
                return 0;
            }
            int itemLevel = itemData?.ItemLevelPreEnhancement > 0 ? itemData.ItemLevelPreEnhancement : (int)item.Level;
            int crafterSkill = GetCrafterSkillValueForCompletionPreview(enhancingPlayer, itemData, enhancementType);
            if (crafterSkill < 0)
                return 0;

            double skillCap = itemLevel * Properties.ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS;
            if (crafterSkill >= skillCap)
                return 0;

            return GetItemThresholds(itemLevel).totalTicks;
        }

        public static int GetEnhancerSkillPointsOnCompletion(GamePlayer enhancingPlayer, GameInventoryItem item, eCraftingSkill enhancementType)
        {
            var itemData = item?.ItemData;
            if (enhancingPlayer == null)
                return 0;

            int itemLevel = itemData?.ItemLevelPreEnhancement > 0 ? itemData.ItemLevelPreEnhancement : (int)item.Level;
            double skillCap = itemLevel * Properties.ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS;
            int enhancerSkill = enhancingPlayer.GetCraftingSkillValue(enhancementType);
            if (enhancerSkill >= skillCap)
                return 0;

            return GetItemThresholds(itemLevel).totalTicks;
        }

        /// <summary>
        /// Handles mob kill events to track XP for quality assessment
        /// </summary>
        public static void HandleMobKill(BTPlayer player, GameLiving killedLiving)
        {
            if (player == null || killedLiving == null)
                return;

            // Only track XP for green mobs and higher (con level -2 and above)
            int conLevel = player.GetConLevel(killedLiving);
            if (conLevel < -2)
                return;

            // Check if player has enhanced items equipped that are eligible for quality assessment
            var enhancedItems = GetEquippedEnhancedItems(player);
            if (enhancedItems.Count == 0)
                return;

            // Calculate XP value based on mob color and experience value
            double xpValue = CalculateQualityAssessmentXP(player, killedLiving);
            // Update XP for all equipped enhanced items
            
            foreach (var item in enhancedItems)
            {
                UpdateQualityAssessmentXP(player, item, xpValue);
            }
        }

        // Note: This is used by /player xp, and gives a full amount, so you need very little compared to regular xp that comes in at a fraction.
        public static void TestXPDirectly(BTPlayer player, double xpValue)
        {
            // Check if player has enhanced items equipped that are eligible for quality assessment
            var enhancedItems = GetEquippedEnhancedItems(player);
            if (enhancedItems.Count == 0)
                return;

            // Update XP for all equipped enhanced items
            foreach (var item in enhancedItems)
            {
                UpdateQualityAssessmentXP(player, item, xpValue);
            }
        }

        /// <summary>
        /// Calculates quality assessment XP based on mob color and experience value
        /// </summary>
        public static double CalculateQualityAssessmentXP(BTPlayer player, GameLiving killedLiving)
        {
            int conLevel = player.GetConLevel(killedLiving);
            if (killedLiving is GamePlayer p)
            {
                return 5.0; //very high xp for killing players
            }
            
            // Yellow mob (con level 0) = 1 point
            if (conLevel == 0)
                return 1.0;

            // Get the experience value of the killed NPC
            long npcExperienceValue = killedLiving.ExperienceValue;
            if (player.Bolstered)
            {
                int newLevel = CharacterConLevelGrid.GetLevelFromCharacterConLevel(player.LevelToUse, conLevel);
                npcExperienceValue = player.GetExperienceValueForLevel(newLevel);
            }
            
            // Calculate the experience value of a yellow mob at the same level
            long yellowMobExperienceValue = GameServer.ServerRules.GetExperienceForLiving(player.LevelToUse);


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
            bool singleSelfEnhanceDropAdded = false;
            foreach (var item in player.Inventory.EquippedItems)
            {
                if (item != null && IsEnhancedAndUnfinished(item))
                {
                    if (item.ItemData.IsCrafted)
                    {
                        enhancedItems.Add(item);
                    }
                    else
                    {
                        // We only return 1 dropped item enhanced by the wearer's account
                        // check primary enhancement
                        if (singleSelfEnhanceDropAdded == false && item.ItemData.AccountEnhancedBy == player.AccountName)
                        {
                            //singleSelfEnhanceDropAdded = true;
                            enhancedItems.Add(item);
                        }
                        // check secondary enhancement
                        else if (singleSelfEnhanceDropAdded == false && WasSpecialEnhancedByAccount(item.ItemData, player.AccountName))
                        {
                            //singleSelfEnhanceDropAdded = true;
                            enhancedItems.Add(item);
                        }
                        // now add the item drops enhanced by other players, checking the primary and then secondary enhancement
                        else if (HasAnyEnhancement(item.ItemData) && item.ItemData.QualityAssessmentCompleted == false
                            && item.ItemData.AccountEnhancedBy != player.AccountName
                            && !WasSpecialEnhancedByAccount(item.ItemData, player.AccountName))
                        {
                            enhancedItems.Add(item);
                        }
                    }
                }
            } 

            return enhancedItems;
        }

        /// <summary>
        /// Checks if an item is enhanced (primary or secondary) and is still unfinished
        /// </summary>
        private static bool IsEnhancedAndUnfinished(DbInventoryItem item)
        {
            if (item.ItemData == null)
                return false;

            return HasAnyEnhancement(item.ItemData) && !IsSharedQualityAssessmentCompleted(item.ItemData);
        }

        /// <summary>
        /// Updates quality assessment XP for an item
        /// </summary>
        private static void UpdateQualityAssessmentXP(GamePlayer player, DbInventoryItem item, double xpValue)
        {
            if (item.ItemData == null || !HasAnyEnhancement(item.ItemData))
                return;

            var itemData = item.ItemData;

            if (!HasAnyEnhancement(itemData) || IsSharedQualityAssessmentCompleted(itemData))
                return;

            // Items that are red or purple to the player should not gain QA experience.
            ConColor itemConColor = ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(player.Level, item.Level));
            if (itemConColor >= ConColor.Red)
                return;

            bool awardAsPrimary = itemData.BaseEnhancementType > 0 || !HasSpecialEffectEnhancement(itemData);

            double oldExp = GetSharedQualityAssessmentXP(itemData) / 100.0;
            long pointsNeeded = GetPointsNeededForCompletion(itemData.ItemLevelPreEnhancement) * 100L;
            long newScaled = GetSharedQualityAssessmentXP(itemData) + (long)(xpValue * 100);
            if (newScaled > pointsNeeded)
                newScaled = pointsNeeded;

            SetSharedQualityAssessmentXP(itemData, newScaled);

            CheckAndAwardSkillPoints(player, item, itemData, oldExp, awardAsPrimary);
            if (item.Level >= Properties.ENHANCE_ITEM_LEVEL_MAX)
                SetSharedQualityAssessmentXP(itemData, pointsNeeded);

            if (GetSharedQualityAssessmentXP(itemData) >= pointsNeeded)
            {
                CompleteQualityAssessment(player as BTPlayer, item, itemData, awardAsPrimary);
            }
            
            itemData.Dirty = true;
        }

        public static bool HasAnyEnhancement(DbItemData itemData)
        {
            return itemData != null && (itemData.BaseEnhancementType > 0 || itemData.HasAlchemyEnhancement || itemData.HasSpellcraftEnhancement);
        }

        public static bool HasSpecialEffectEnhancement(DbItemData itemData)
        {
            return itemData != null && (itemData.HasAlchemyEnhancement || itemData.HasSpellcraftEnhancement);
        }

        private static bool WasSpecialEnhancedByAccount(DbItemData itemData, string accountName)
        {
            if (itemData == null || string.IsNullOrEmpty(accountName))
                return false;

            return (!string.IsNullOrEmpty(itemData.AccountAlchemyEnhancedBy) && itemData.AccountAlchemyEnhancedBy == accountName)
                || (!string.IsNullOrEmpty(itemData.AccountSpellcraftEnhancedBy) && itemData.AccountSpellcraftEnhancedBy == accountName);
        }

        public static long GetSharedQualityAssessmentXP(DbItemData itemData)
        {
            if (itemData == null)
                return 0;

            return itemData.QualityAssessmentXP;
        }

        public static bool IsSharedQualityAssessmentCompleted(DbItemData itemData)
        {
            if (itemData == null || !HasAnyEnhancement(itemData))
                return false;

            return itemData.QualityAssessmentCompleted;
        }

        public static void SyncSharedQualityAssessment(DbItemData itemData)
        {
            if (itemData == null)
                return;

            long sharedXp = GetSharedQualityAssessmentXP(itemData);
            bool completed = IsSharedQualityAssessmentCompleted(itemData);
            SetSharedQualityAssessmentXP(itemData, sharedXp);
            SetSharedQualityAssessmentCompleted(itemData, completed);
        }

        public static void SetSharedQualityAssessmentCompleted(DbItemData itemData, bool completed)
        {
            if (itemData == null)
                return;

            itemData.QualityAssessmentCompleted = completed;
        }

        private static void SetSharedQualityAssessmentXP(DbItemData itemData, long xp)
        {
            if (itemData == null)
                return;

            itemData.QualityAssessmentXP = xp;
        }

        /// <summary>
        /// Awards town reputation during quality assessment period
        /// </summary>
        private static void AwardTownReputation(BTPlayer player, DbInventoryItem item, DbItemData itemData)
        {
            // Disabled until the reputation reward path is finalized.
            return;
        }

        /// <summary>
        /// Brings every enhancement on the item up to the awakening step the item's progress has reached,
        /// granting each one's skill points and effects for the steps it has not had yet. An enhancement added
        /// after awakening began starts at step 0 and is caught up here at once, so it joins the item's progress
        /// instead of restarting it. Safe to call repeatedly: each enhancement remembers its applied steps.
        /// </summary>
        /// <param name="legacyForgeStepsApplied">Steps a Forge enhanced before step tracking has already had.</param>
        private static void ApplyAwakeningSteps(GamePlayer player, DbInventoryItem item, DbItemData itemData, int legacyForgeStepsApplied)
        {
            if (player == null || item == null || itemData == null)
                return;

            int step = GetAwakeningStep(itemData);
            bool awardAtThreshold = !DarknessFallsMerchantDropService.IsRecoveredDrop(item);
            bool changed = false;

            if (itemData.BaseEnhancementType > 0)
            {
                int applied = GetItemMetadata(item).AdditionalData.ForgeStepsApplied ?? Math.Clamp(legacyForgeStepsApplied, 0, AwakeningSteps);
                int stepsToGive = step - applied;
                if (stepsToGive > 0)
                {
                    eCraftingSkill forgeSkill = (eCraftingSkill)itemData.BaseEnhancementType;
                    if (awardAtThreshold)
                        AwardSkillPoints(player, item, stepsToGive, forgeSkill, true);

                    ApplyForgeSteps(player, item, itemData, stepsToGive, step >= AwakeningSteps);

                    ItemMetadata metadata = GetItemMetadata(item);
                    metadata.AdditionalData.ForgeStepsApplied = step;
                    UpdateItemMetadata(item, metadata);
                    changed = true;
                }
            }

            changed |= ApplySpecialEnhancementSteps(player, item, itemData, eCraftingSkill.Alchemy, step, legacyForgeStepsApplied, awardAtThreshold);
            changed |= ApplySpecialEnhancementSteps(player, item, itemData, eCraftingSkill.SpellCrafting, step, legacyForgeStepsApplied, awardAtThreshold);

            if (changed)
            {
                API.AppInventoryItemDtoCache.Invalidate(item.Template);
                player.Out.SendInventoryItemsUpdate([item]);
            }
        }

        /// <summary>
        /// Catches a newly added enhancement up with the item's awakening: on an item part-way through it gets
        /// the steps already reached, and on a fully awakened item it applies in full straight away.
        /// </summary>
        public static void CatchUpAwakening(GamePlayer player, DbInventoryItem item, DbItemData itemData)
        {
            ApplyAwakeningSteps(player, item, itemData, GetAwakeningStep(itemData));
        }

        /// <summary>
        /// Applies a Spellcraft or Alchemy enhancement's steps. Returns whether anything changed.
        /// </summary>
        private static bool ApplySpecialEnhancementSteps(GamePlayer player, DbInventoryItem item, DbItemData itemData, eCraftingSkill skill, int step, int legacyForgeStepsApplied, bool awardAtThreshold)
        {
            bool isAlchemy = skill == eCraftingSkill.Alchemy;
            if (isAlchemy ? !itemData.HasAlchemyEnhancement : !itemData.HasSpellcraftEnhancement)
                return false;

            ItemMetadataAdditionalData additionalData = GetItemMetadata(item).AdditionalData;
            int? applied = isAlchemy ? additionalData.AlchemyStepsApplied : additionalData.SpellcraftStepsApplied;
            if (applied == null)
            {
                // Enhanced before awakening steps existed: the effect is already at full strength, and skill
                // points kept their old timing (per step only when the item had no Forge).
                int oldSteps = Math.Clamp(legacyForgeStepsApplied, 0, AwakeningSteps);
                if (awardAtThreshold && itemData.BaseEnhancementType == 0 && step > oldSteps)
                    AwardSkillPoints(player, item, step - oldSteps, skill, false);
                return false;
            }

            if (step <= applied.Value)
                return false;

            if (awardAtThreshold)
                AwardSkillPoints(player, item, step - applied.Value, skill, false);

            // Record the step first: the spellcraft passive and stat read it when they are refreshed.
            ItemMetadata metadata = GetItemMetadata(item);
            if (isAlchemy)
                metadata.AdditionalData.AlchemyStepsApplied = step;
            else
                metadata.AdditionalData.SpellcraftStepsApplied = step;
            UpdateItemMetadata(item, metadata);

            if (isAlchemy)
            {
                if (!string.IsNullOrEmpty(additionalData.AlchemyProcType)
                    && Alchemy.ApplyEnhancementProcStep(item, additionalData.AlchemyProcType, additionalData.AlchemyProcValue, step, GetOriginalItemLevel(item)))
                {
                    int value = GetAwakenedValue(additionalData.AlchemyProcValue, step);
                    player.Out.SendMessage($"Your {item.Name}'s {Alchemy.GetEnhancementProcName(additionalData.AlchemyProcType)} proc reaches stage {step}/{AwakeningSteps}: {value} of {additionalData.AlchemyProcValue}.",
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                player.Out.SendMessage($"Your {item.Name}'s spellcraft enhancement reaches stage {step}/{AwakeningSteps}: up to +{SpellcraftAdaptiveStat.GetCurrentValue(item)} to your weakest main stat.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                SpellCrafting.RefreshEquippedSpellcraftEnhancementBuffs(player);
                SpellcraftAdaptiveStat.Refresh(player);
                player.Out.SendCharStatsUpdate();
                player.Out.SendUpdatePlayer();
            }

            return true;
        }

        /// <summary>
        /// Changes an item's bonuses while keeping its wearer's totals right: an equipped item's bonuses
        /// are taken off before the change and put back after it.
        /// </summary>
        private static void ChangeEquippedItemBonuses(GamePlayer player, DbInventoryItem item, Action change)
        {
            bool equipped = player?.Inventory?.EquippedItems?.Contains(item) == true;
            eInventorySlot slot = (eInventorySlot)item.SlotPosition;

            if (equipped)
                player.OnItemUnequipped(item, slot);

            change();

            if (equipped)
                player.OnItemEquipped(item, slot);
        }

        /// <summary>
        /// Applies the Forge's level and quality gains for the given number of awakening steps.
        /// </summary>
        private static void ApplyForgeSteps(GamePlayer player, DbInventoryItem item, DbItemData itemData, int rewardsToGive, bool isFinalStep)
        {
            // Use metadata to get the original item level for consistent calculations
            int preEnhancementLevel = GetOriginalItemLevel(item);
            (int pointsNeeded, int rewardEvery, int levelQualityIncrease, int totalTicks) itemThresholds = GetItemThresholds(preEnhancementLevel);
            int totalRewards = itemThresholds.pointsNeeded / itemThresholds.rewardEvery;

            var metadata = GetItemMetadata(item);

			if (itemData.BaseEnhancementType > 0 && UsesLevelBasedPrimaryEnhancement((eCraftingSkill)itemData.BaseEnhancementType))
            {
                eCraftingSkill enhancementType = (eCraftingSkill)itemData.BaseEnhancementType;
                // Apply gradual level increases for primary enhancements
                int dfLevelCap = DarknessFallsMerchantDropService.GetLevelCap(item);
                int totalLevelsToAdd = dfLevelCap > 0
                    ? Math.Max(0, dfLevelCap - metadata.OriginalLevel)
                    : itemThresholds.levelQualityIncrease;
                int completedRewards = Math.Min(totalRewards,
                    (int)((itemData.QualityAssessmentXP / 100.0) / itemThresholds.rewardEvery));
                int targetLevel = dfLevelCap > 0
                    ? DarknessFallsMerchantDropService.CalculateProgressionTargetLevel(
                        metadata.OriginalLevel, dfLevelCap, completedRewards, totalRewards)
                    : item.Level + Math.Min(rewardsToGive, totalLevelsToAdd);
                
                if (targetLevel > item.Level && metadata.OriginalLevel < 51)
                {
                    int effectiveLevelCap = dfLevelCap > 0 ? dfLevelCap : Properties.ENHANCE_ITEM_LEVEL_MAX;
                    targetLevel = Math.Min(targetLevel, effectiveLevelCap);
                    while (item.Level < targetLevel)
                    {
                        int originalLevel = item.Level++;
                        DarknessFallsMerchantDropService.ApplyCurrentLevelScaling(item);
                        player.Out.SendMessage($"Your {item.Name} has gained a level! (Level {originalLevel} -> {item.Level})",
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                        if (dfLevelCap > 0)
                        {
                            AwardSkillPoints(player, item, 1, enhancementType, true);
                            if (player is BTPlayer btPlayer)
                                AwardCompletionXP(btPlayer, item, itemData);
                        }
                    }

                    metadata = GetItemMetadata(item);
                    metadata.CurrentLevel = item.Level;
                    UpdateItemMetadata(item, metadata);
                }

                // Apply gradual quality increases
                ApplyGradualQualityIncrease(enhancementType, player, item, rewardsToGive, totalRewards, itemThresholds, isFinalStep);

                // Apply staff focus bonuses gradually for appropriate skills
                if (IsStaff(item) && ShouldApplyFocusBonus(enhancementType))
                {
                    ApplyGradualStaffFocusBonus(player, item, rewardsToGive, totalRewards, preEnhancementLevel, enhancementType, itemThresholds);
                }
            }
        }


        /// <summary>
        /// Applies gradual quality increases during quality assessment
        /// </summary>
        private static void ApplyGradualQualityIncrease(eCraftingSkill enhancementType, GamePlayer player, DbInventoryItem item, int rewardsToGive, int totalRewards, (int pointsNeeded, int rewardEvery, int levelQualityIncrease, int totalTicks) itemThresholds, bool isFinalStep)
        {
            // Get original quality from metadata
            int originalQuality = GetOriginalItemQuality(item);
            if (originalQuality == 100)
                return;

            int targetQuality = originalQuality + itemThresholds.levelQualityIncrease;
            if (targetQuality > 99)
            {
                targetQuality = 99;
                // A 99% item gets one masterpiece roll, when the Forge finishes awakening.
                if (originalQuality == 99 && isFinalStep)
                {
                    // Pick a number from 1 to 100. If it's less than our MP chance (i.e. 1 or 2 with a 2% chance), then allow it to become MP.
                    if (Util.Random(1, 100) <= Properties.ENHANCE_CHANCE_FOR_MP)
                        targetQuality = 100;
                    else
                        player.Out.SendMessage($"Your {item.Name} quality was at 99% and failed to roll into a masterpiece.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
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

                    player.Out.SendMessage($"Your {item.Name} quality has improved! ({currentQuality}% -> {item.Quality}%)",
                        eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    // Update metadata with new quality
                    var metadata = GetItemMetadata(item);
                    UpdateItemMetadata(item, metadata);
                        
                    // Special message for reaching masterpiece quality
                    if (item.Quality == 100 && currentQuality < 100)
                    {
                        player.Out.SendMessage($"Your {item.Name} has achieved masterpiece quality!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        player.Out.SendMessage($"Your {item.Name} has achieved masterpiece quality!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                        player.Out.SendPlaySound(eSoundType.Craft, 0x04);
                    }
                }
            }
        }

        /// <summary>
        /// Applies gradual staff focus bonuses
        /// </summary>
        private static void ApplyGradualStaffFocusBonus(GamePlayer player, DbInventoryItem item, int rewardsToGive, int totalRewards, int preEnhancementLevel, eCraftingSkill enhancementType, (int pointsNeeded, int rewardEvery, int levelQualityIncrease, int totalTicks) itemThresholds)
        {
            // All focus replaces the staff's single focus lines (it already covers them).
            // Keep the best one as a floor so the staff never loses focus mid-stage.
            int replacedFocusValue = RemoveSingleFocusBonuses(item);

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
                newFocusValue = Math.Max(newFocusValue, Math.Min(replacedFocusValue, 50));
                
                if (newFocusValue > currentFocusValue)
                {
                    SetBonus(item, focusSlot, newFocusValue);
                    player.Out.SendMessage($"Your {item.Name} focus bonus increased to {newFocusValue}!", 
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
        }


        /// <summary>
        /// Clears single focus bonuses (Focus_Fire etc.) from an item and returns the highest value removed.
        /// </summary>
        public static int RemoveSingleFocusBonuses(DbInventoryItem item)
        {
            int highest = 0;

            for (int i = 1; i <= 10; i++)
            {
                eProperty bonusType = (eProperty)GetBonusType(item, i);
                if (bonusType == eProperty.AllFocusLevels || !SkillBase.CheckPropertyType(bonusType, ePropertyType.Focus))
                    continue;

                highest = Math.Max(highest, GetBonus(item, i));
                SetBonusType(item, i, (int)eProperty.Undefined);
                SetBonus(item, i, 0);
            }

            return highest;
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

        private static bool UsesLevelBasedPrimaryEnhancement(eCraftingSkill enhancementType)
        {
            return enhancementType == eCraftingSkill.ArmorCrafting ||
                   enhancementType == eCraftingSkill.Tailoring ||
                   enhancementType == eCraftingSkill.Fletching ||
                   enhancementType == eCraftingSkill.WeaponCrafting;
        }

        private static bool UsesSpecialEffectPrimaryEnhancement(eCraftingSkill enhancementType)
        {
            return enhancementType == eCraftingSkill.SpellCrafting ||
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

            if (IsSharedQualityAssessmentCompleted(itemData))
                return;

            // Mark as completed
            SetSharedQualityAssessmentCompleted(itemData, true);

            // Progress can jump straight to the end (e.g. items at the level cap), so grant any steps not yet applied.
            ApplyAwakeningSteps(player, item, itemData, AwakeningSteps);

            ItemMetadataAdditionalData additionalData = GetItemMetadata(item).AdditionalData;
            if (itemData.BaseEnhancementType > 0)
                MarkEnhancementTypeCompleted(itemData, (eCraftingSkill)itemData.BaseEnhancementType);
            if (itemData.HasAlchemyEnhancement)
                MarkEnhancementTypeCompleted(itemData, eCraftingSkill.Alchemy);
            if (itemData.HasSpellcraftEnhancement)
                MarkEnhancementTypeCompleted(itemData, eCraftingSkill.SpellCrafting);

            // Slots that awakened step by step have had their skill points already.
            if (itemData.BaseEnhancementType > 0 && (isPrimary || additionalData.ForgeStepsApplied != null))
                MarkEnhancementSkillPointsAwarded(itemData, (eCraftingSkill)itemData.BaseEnhancementType);
            if (itemData.HasAlchemyEnhancement && (!isPrimary || additionalData.AlchemyStepsApplied != null))
                MarkEnhancementSkillPointsAwarded(itemData, eCraftingSkill.Alchemy);
            if (itemData.HasSpellcraftEnhancement && (!isPrimary || additionalData.SpellcraftStepsApplied != null))
                MarkEnhancementSkillPointsAwarded(itemData, eCraftingSkill.SpellCrafting);
            AwardMissingCompletedEnhancementSkillPoints(player, item, itemData);

            // Award completion rewards
            if (!DarknessFallsMerchantDropService.IsRecoveredDrop(item))
                AwardCompletionXP(player, item, itemData);
            RepairItemCondition(player, item);
            ApplyWeaponColor(player, item);
            // Spellcraft from before the adaptive stat still gets its stat written into the item.
            if (additionalData.SpellcraftStepsApplied == null)
                AddPlayerLackingStat(player, item, itemData);

            // Notify player
            player.Out.SendMessage($"{item.Name} has finished all its stages! All of its enhancement bonuses are now active and you have received your rewards.",
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            player.Out.SendMessage($"{item.Name} has finished all its stages!",
                eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            log.Info($"Player {player.Name} completed awakening for {item.Name}");

            AwardCrafterStanding(player, itemData);
        }

        /// <summary>
        /// Pays the account that crafted the item for someone else finishing its assessment. The
        /// item was made for this realm, so this realm is credited; but the crafter may have moved
        /// on since, and an assessment finished on a customer's schedule must never cost them the
        /// earning run they are building somewhere else, so in that case nothing is awarded at all.
        /// </summary>
        private static void AwardCrafterStanding(BTPlayer player, DbItemData itemData)
        {
            string crafterAccount = itemData?.AccountCraftedBy;

            if (string.IsNullOrEmpty(crafterAccount)
                || string.Equals(crafterAccount, player.AccountName, StringComparison.OrdinalIgnoreCase))
                return;

            if (RealmStandingService.WouldBreakEarnStreak(crafterAccount, player.Realm))
                return;

            RealmStandingService.AwardSource(
                crafterAccount,
                player.Realm,
                EStandingSource.CraftedItemAssessed,
                RealmStandingService.FindOnlinePlayer(crafterAccount));
        }

        private static void MarkEnhancementTypeCompleted(DbItemData itemData, eCraftingSkill enhancementType)
        {
            if (itemData == null || enhancementType == eCraftingSkill.NoCrafting)
                return;

            ItemMetadata metadata = itemData.GetMetadata() ?? new ItemMetadata();
            List<int> completedTypes = GetCompletedEnhancementTypes(metadata);
            if (!completedTypes.Contains((int)enhancementType))
            {
                completedTypes.Add((int)enhancementType);
                itemData.SetMetadata(metadata);
            }
        }

        private static List<int> GetCompletedEnhancementTypes(ItemMetadata metadata)
        {
            return metadata?.AdditionalData?.CompletedEnhancementTypes ?? new List<int>();
        }

        private static bool HasEnhancementSkillPointsAwarded(ItemMetadata metadata, eCraftingSkill enhancementType)
        {
            return metadata?.AdditionalData?.AwardedEnhancementSkillPoints?.Contains((int)enhancementType) == true;
        }

        private static void AwardMissingCompletedEnhancementSkillPoints(GamePlayer player, DbInventoryItem item, DbItemData itemData)
        {
            if (player == null || item == null || itemData == null)
                return;

            if (itemData.BaseEnhancementType > 0)
                AwardCompletedEnhancementSkillPointsIfMissing(player, item, itemData, (eCraftingSkill)itemData.BaseEnhancementType);
            if (itemData.HasAlchemyEnhancement)
                AwardCompletedEnhancementSkillPointsIfMissing(player, item, itemData, eCraftingSkill.Alchemy);
            if (itemData.HasSpellcraftEnhancement)
                AwardCompletedEnhancementSkillPointsIfMissing(player, item, itemData, eCraftingSkill.SpellCrafting);
        }

        private static void AwardCompletedEnhancementSkillPointsIfMissing(GamePlayer player, DbInventoryItem item, DbItemData itemData, eCraftingSkill enhancementType)
        {
            if (HasEnhancementSkillPointsAwarded(GetItemMetadata(item), enhancementType))
                return;

            ApplyCompletedEnhancementSkillPointsIfNeeded(player, item, itemData, enhancementType);
        }

        private static void MarkEnhancementSkillPointsAwarded(DbItemData itemData, eCraftingSkill enhancementType)
        {
            if (itemData == null || enhancementType == eCraftingSkill.NoCrafting)
                return;

            ItemMetadata metadata = itemData.GetMetadata() ?? new ItemMetadata();
            List<int> awardedTypes = metadata.AdditionalData.AwardedEnhancementSkillPoints;
            if (!awardedTypes.Contains((int)enhancementType))
            {
                awardedTypes.Add((int)enhancementType);
                itemData.SetMetadata(metadata);
            }
        }

        /// <summary>
        /// Awards XP equal to 1 yellow mob to the player, crafter, and enhancer (each unique player gets reward once)
        /// </summary>
        private static void AwardCompletionXP(BTPlayer player, DbInventoryItem item, DbItemData itemData)
        {
            if (!AwardsCompletionXp(item))
                return;

            long GetCompletionXp(int level)
            {
                return  GameServer.ServerRules.GetExperienceForLiving(level);
            }

            // Collect unique players to reward
            var playersToReward = new HashSet<string>();
            
            // Add current player
            playersToReward.Add(player.Name);
            
            // Add crafter if exists
            if (!string.IsNullOrEmpty(itemData.CraftedBy))
                playersToReward.Add(itemData.CraftedBy);
                
            // Add enhancer if exists
            if (!string.IsNullOrEmpty(itemData.EnhancedBy))
                playersToReward.Add(itemData.EnhancedBy);
            if (!string.IsNullOrEmpty(itemData.AlchemyEnhancedBy))
                playersToReward.Add(itemData.AlchemyEnhancedBy);
            if (!string.IsNullOrEmpty(itemData.SpellcraftEnhancedBy))
                playersToReward.Add(itemData.SpellcraftEnhancedBy);

            if (CharacterModeRules.IsRaceTo50(player))
            {
                playersToReward.Clear();
                playersToReward.Add(player.Name);
            }

            if (CharacterModeRules.CanUseSharedCrafting(player, true))
            {
                if (!string.IsNullOrEmpty(itemData.AccountEnhancedBy))
                    AccountAssistanceCraftingManager.Instance.RecordAssistance(itemData.AccountEnhancedBy, player.AccountName, (byte)player.Realm);
                if (!string.IsNullOrEmpty(itemData.AccountAlchemyEnhancedBy))
                    AccountAssistanceCraftingManager.Instance.RecordAssistance(itemData.AccountAlchemyEnhancedBy, player.AccountName, (byte)player.Realm);
                if (!string.IsNullOrEmpty(itemData.AccountSpellcraftEnhancedBy))
                    AccountAssistanceCraftingManager.Instance.RecordAssistance(itemData.AccountSpellcraftEnhancedBy, player.AccountName, (byte)player.Realm);
            }

            // Award XP to each unique player
            foreach (string playerName in playersToReward)
            {
                var targetPlayer = FindPlayerByName(playerName);
                if (targetPlayer != null)
                {
                    // Calculate XP equivalent to 1 yellow mob (con level 0)
                    long xpReward = GetCompletionXp(targetPlayer.Level);
                    // Player is online
                    targetPlayer.GainExperience(eXPSource.NPC, xpReward);
                    
                    string message = GetCompletionMessage(playerName, player.Name, itemData.CraftedBy, itemData.EnhancedBy, xpReward, item.Name);
                    targetPlayer.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        
                    log.Info($"Player {targetPlayer.Name} awarded {xpReward} XP from quality assessment completion of {item.Name}");
                }
                else
                {
                    // Player is offline, get character ID and insert login reward
                    var character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(playerName));
                    if (character != null)
                    {
                        long xpReward = GetCompletionXp(character.Level);
                        string message = GetCompletionMessage(playerName, player.Name, itemData.CraftedBy, itemData.EnhancedBy, xpReward, item.Name);
                        var loginReward = new DbCharacterLoginReward
                        {
                            Character_ID = character.ObjectId,
                            Type = "quality_assessment_xp",
                            Message = message,
                            Data = System.Text.Json.JsonSerializer.Serialize(new
                            {
                                xpReward = xpReward,
                                itemName = item.Name,
                                completingPlayerName = player.Name
                            })
                        };

                        GameServer.Database.AddObject(loginReward);

                        log.Info($"Player {playerName} is offline - {xpReward} XP queued for next login from quality assessment completion of {item.Name}");
                    }
                    else
                    {
                        log.Warn($"Character {playerName} not found in database - XP not awarded for quality assessment completion of {item.Name}");
                    }
                }
            }
        }

        /// <summary>
        /// Gets the completion message for a player based on their involvement with the item
        /// </summary>
        private static string GetCompletionMessage(string recipientName, string completingPlayerName, string craftedBy, string enhancedBy, long xpReward, string itemName)
        {
            if (recipientName == completingPlayerName)
            {
                // The recipient is the one who completed the assessment
                return $"You gain {xpReward} experience from completing the enhancement of your {itemName}!";
            }
            else
            {
                // The recipient is someone else (crafter or enhancer)
                return $"You gain {xpReward} experience from {completingPlayerName} completing the enhancement of their {itemName}!";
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
                player.Out.SendInventoryItemsUpdate([item]);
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
                player.Out.SendInventoryItemsUpdate([item]);
                player.Out.SendMessage($"Your {item.Name} has gained a gray metallic finish!", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Adds a stat that the player is lacking
        /// </summary>
        private static void AddPlayerLackingStat(BTPlayer player, DbInventoryItem item, DbItemData itemData)
        {
            if (!itemData.HasSpellcraftEnhancement || !itemData.QualityAssessmentCompleted)
                return;

            bool noEmptySlot = !HasEmptyBonusSlotForEnhancement(item);
            if (itemData.IsCrafted && noEmptySlot)
            {
                player.Out.SendMessage("Your item already has spellcrafted stats, so no additional stat will be added.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }
            else if (noEmptySlot)
            {
                player.Out.SendMessage("Your dropped item already has 3 stats, so no additional stat will be added.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            // Find a stat the player is lacking
            var lackingStatData = SpellCrafting.GetLackingStatForPlayer(player, item);
            if (lackingStatData.property != eProperty.Undefined)
            {
                // Add the stat to the item
                int statSlot = AddStatToItem(item, lackingStatData.property, lackingStatData.value, player);
                if (statSlot > 0)
                    SpellCrafting.SetAppliedSpellcraftStat(itemData, statSlot, lackingStatData.property, lackingStatData.value);

                player.Out.SendInventoryItemsUpdate([item]);
                player.Out.SendMessage($"Your {item.Name} has gained +{lackingStatData.value} {lackingStatData.propertyName}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.Out.SendMessage("You aren't missing any stats, so this item doesn't get any!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Adds a stat to an item
        /// </summary>
        private static int AddStatToItem(DbInventoryItem item, eProperty property, int value, GamePlayer player)
        {
            // Crafted items keep their spellcraft in slots 1-4; drops may use any of 1-10.
            int lastSlot = item.IsCrafted ? 4 : 10;
            int addedSlot = 0;
            for (int i = 1; i <= lastSlot; i++)
            {
                if (GetBonusType(item, i) == 0)
                {
                    addedSlot = i;
                    break;
                }
            }

            if (addedSlot > 0)
            {
                ChangeEquippedItemBonuses(player, item, () =>
                {
                    SetBonusType(item, addedSlot, (int)property);
                    SetBonus(item, addedSlot, value);
                });
            }

            return addedSlot;
        }

        /// <summary>
        /// Whether a spellcraft infusion has room to add its stat to this item.
        /// </summary>
        public static bool HasEmptyBonusSlotForEnhancement(DbInventoryItem item)
        {
            if (item.ItemData?.IsCrafted ?? item.IsCrafted)
            {
                // Crafted items will use the first 4 bonus slots
                // Must have all slots empty of SC to add a stat
                for (int i = 1; i <= 4; i++)
                {
                    if (GetBonusType(item, i) != 0)
                    {
                        return false;
                    }
                }

                return true;
            }
            else
            {
                var count = 0;
                for (int i = 1; i <= 10; i++)
                {
                    if (GetBonusType(item, i) != 0)
                    {
                        count++;
                    }

                    if (count >= 4)
                    {
                        return false;
                    }
                }

                return true;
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

        public static HashSet<eProperty> GetItemProperties(DbInventoryItem item, bool isCrafted)
        {
            HashSet<eProperty> existingProperties = new HashSet<eProperty>();
            int numPropertiesToCheck = item.IsCrafted && isCrafted ? 4 : 10;

            for (int i = 1; i <= numPropertiesToCheck; i++)
            {
                eProperty property = (eProperty)GetBonusType(item, i);
                if (property != eProperty.Undefined)
                {
                    existingProperties.Add(property);
                }
            }

            return existingProperties;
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
        /// Checks if skill point threshold is reached and awards skill points plus gradual enhancement effects
        /// </summary>
        private static void CheckAndAwardSkillPoints(GamePlayer player, DbInventoryItem item, DbItemData itemData, double oldExp, bool isPrimary)
        {
            int rewardEvery = GetItemThresholds(itemData.ItemLevelPreEnhancement).rewardEvery;
            
            double newExp = itemData.QualityAssessmentXP / 100.0; // Convert from stored integer

            // Calculate how many rewards were already given based on old exp
            int oldRewards = (int)(oldExp / rewardEvery);
            
            // Calculate how many rewards should be given based on new exp
            int newRewards = (int)(newExp / rewardEvery);
            
            // Calculate how many additional rewards to give
            int rewardsToGive = newRewards - oldRewards;

            if (rewardsToGive > 0)
            {
                // Award town reputation at craft skill tick rate (same rate as skill points)
                AwardTownReputation(player as BTPlayer, item, itemData);

                // Each slot gets its skill points and effects for the steps it has not had yet.
                ApplyAwakeningSteps(player, item, itemData, oldRewards);
            }
        }

        public static void ApplyCompletedBaseEnhancementIfNeeded(GamePlayer player, DbInventoryItem item, DbItemData itemData)
        {
            if (player == null || item == null || itemData == null)
                return;

            if (itemData.BaseEnhancementType <= 0 || !itemData.QualityAssessmentCompleted)
                return;

            ItemMetadata metadata = GetItemMetadata(item);
            if (metadata.AdditionalData.BaseEnhancementRewardsApplied)
                return;

            int totalTicks = GetItemThresholds(GetOriginalItemLevel(item)).totalTicks;
            ApplyForgeSteps(player, item, itemData, totalTicks, true);
            player.Out.SendInventoryItemsUpdate([item]);
            metadata = GetItemMetadata(item);
            metadata.AdditionalData.BaseEnhancementRewardsApplied = true;
            metadata.AdditionalData.ForgeStepsApplied = AwakeningSteps;
            UpdateItemMetadata(item, metadata);
        }

        public static void ApplyCompletedEnhancementSkillPointsIfNeeded(GamePlayer player, DbInventoryItem item, DbItemData itemData, eCraftingSkill enhancementType)
        {
            if (player == null || item == null || itemData == null)
                return;

            if (enhancementType == eCraftingSkill.NoCrafting || !itemData.QualityAssessmentCompleted)
                return;

            ItemMetadata metadata = GetItemMetadata(item);
            if (HasEnhancementSkillPointsAwarded(metadata, enhancementType))
                return;

            int totalTicks = GetItemThresholds(GetOriginalItemLevel(item)).totalTicks;
            bool isBaseEnhancement = itemData.BaseEnhancementType == (int)enhancementType;
            AwardSkillPoints(player, item, totalTicks, enhancementType, isBaseEnhancement);
            MarkEnhancementSkillPointsAwarded(itemData, enhancementType);
        }

        /// <summary>
        /// Awards skill points to the crafter and enhancer of the item
        /// </summary>
        private static void AwardSkillPoints(GamePlayer currentPlayer, DbInventoryItem item, int skillPoints, eCraftingSkill enhancementType, bool isPrimary)
        {
            if (!AwardsSkillPoints(item, enhancementType))
                return;

            var itemData =  item.ItemData;
            if (itemData == null)
                return;

            string enhancementTypeName = GetEnhancementTypeName(enhancementType);
            var secondarySkills = GetSecondarySkills(enhancementType); 
            (string accountTargetEnhancer, string playerTargetEnhancer) = GetEnhancerForSkill(itemData, enhancementType);
            string enhancementStage = isPrimary ? "enhanced" : $"{enhancementTypeName} enhanced";

            bool awardsCrafter = AwardsBaseCrafterSkillPoints(enhancementType);

            // Deduplicate the base crafting reward when the crafter also forged the item.
            bool samePerson = awardsCrafter && !string.IsNullOrEmpty(accountTargetEnhancer) && !string.IsNullOrEmpty(itemData.AccountCraftedBy) && accountTargetEnhancer == itemData.AccountCraftedBy;
            bool enhancerGotSkillpoints = false;
            bool crafterGotSkillpoints = false;

            // Award skill points to the enhancer (if exists)
            if (!string.IsNullOrEmpty(playerTargetEnhancer))
            {
                var enhancer = FindPlayerByName(playerTargetEnhancer);

                // If enhancer is not online, check to see if we can find them on another character
                if (enhancer == null && !string.IsNullOrEmpty(accountTargetEnhancer))
                {
                    var enhancerClient = ClientService.Instance.GetClientFromAccountName(accountTargetEnhancer);
                    if (enhancerClient != null && enhancerClient.IsPlaying && enhancerClient.Player != null && enhancerClient.Player.Realm == currentPlayer.Realm)
                    {
                        enhancer = enhancerClient.Player;
                    }
                }

                // If we have an enhancer that is online, whether on the same or different character doesn't matter for skillups.
                if (enhancer != null)
                {
                    string roleText = samePerson ? $"{enhancementStage} and crafted" : enhancementStage;
                    var enhancersCraftingSkill = enhancer.GetCraftingSkillValue(enhancementType);
                    if (enhancersCraftingSkill < itemData.ItemLevelPreEnhancement * Properties.ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS)
                    {
                        enhancerGotSkillpoints = true;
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
                        enhancer.Out.SendMessage(
                            $"Your {roleText} item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from its enhancement stages!",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);

                        enhancer.Out.SendMessage(
                            $"Your {roleText} item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from its enhancement stages!",
                            eChatType.CT_ScreenCenter,
                            eChatLoc.CL_SystemWindow);
                        log.Info($"Player {enhancer.Name} awarded {skillPoints} crafting skill points from its enhancement stages of {enhancementStage} item {item.Name} (Enhancement: {enhancementType})");
                    }
                    else
                    {
                        enhancer.Out.SendMessage(
                            $"Your {roleText} item {item.Name} did not earn you any skill points from its enhancement stages because your skill is too high relative to the item level.",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }
                }
                else
                {
                    // Player is offline, get character ID and insert login reward
                    var character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(playerTargetEnhancer));
                    if (character != null && itemData.ItemLevelPreEnhancement > 0)
                    {
                        var enhancersCraftingSkill = BTUtils.GetDbCharacterTradeSkill(character, enhancementType);
                        if (enhancersCraftingSkill < itemData.ItemLevelPreEnhancement * Properties.ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS)
                        {
                            enhancerGotSkillpoints = true;
                            string roleText = samePerson ? $"{enhancementStage} and crafted" : enhancementStage;
                            var loginReward = new DbCharacterLoginReward
                            {
                                Character_ID = character.ObjectId,
                                Type = "crafting_skill_points",
                                Message = $"Your {roleText} item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from its enhancement stages!",
                                Data = System.Text.Json.JsonSerializer.Serialize(new
                                {
                                    enhancementType = (int)enhancementType,
                                    skillPoints = skillPoints,
                                    secondarySkills = secondarySkills.Select(s => (int)s).ToArray(),
                                    itemName = item.Name,
                                    enhancementTypeName = enhancementTypeName,
                                    itemLevel = itemData.ItemLevelPreEnhancement
                                })
                            };

                            GameServer.Database.AddObject(loginReward);

                            log.Info($"Player {playerTargetEnhancer} is offline - {skillPoints} crafting skill points queued for next login from quality assessment of {enhancementStage} item {item.Name} (Enhancement: {enhancementType})");
                        }
                    }
                    else
                    {
                        log.Warn($"Character {playerTargetEnhancer} not found in database - skill points not awarded for quality assessment of {item.Name}");
                    }
                }
            }

            // Award skill points to the crafter (if exists and different from enhancer)
            if (awardsCrafter && !string.IsNullOrEmpty(itemData.CraftedBy) && !samePerson)
            {
                var crafter = FindPlayerByName(itemData.CraftedBy);
                // if they aren't online, see if they are on another character
                if (crafter == null && string.IsNullOrEmpty(itemData.AccountCraftedBy) == false)
                {
                    var crafterClient = ClientService.Instance.GetClientFromAccountName(itemData.AccountCraftedBy);
                    if (crafterClient != null && crafterClient.IsPlaying && crafterClient.Player != null && crafterClient.Player.Realm == currentPlayer.Realm)
                    {
                        crafter = crafterClient.Player;
                    }
                }

                if (crafter != null)
                {
                    var craftersCraftingSkill = crafter.GetCraftingSkillValue(enhancementType);
                    if (craftersCraftingSkill < itemData.ItemLevelPreEnhancement * Properties.ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS)
                    {
                        crafterGotSkillpoints = true;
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
                            $"Your crafted item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from its enhancement stages!",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                        crafter.Out.SendMessage(
                            $"Your crafted item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from its enhancement stages!",
                            eChatType.CT_ScreenCenter,
                            eChatLoc.CL_SystemWindow);

                        log.Info($"Player {crafter.Name} awarded {skillPoints} crafting skill points from its enhancement stages of crafted item {item.Name} (Enhancement: {enhancementType})");
                    }
                    else
                    {
                        crafter.Out.SendMessage(
                            $"The {item.Name} you crafted did not earn you any skill points from its enhancement stages because your skill is too high relative to the item level.",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);
                    }
                }
                else
                {
                    // Player is offline, get character ID and insert login reward
                    var character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(itemData.CraftedBy));
                    if (character != null && itemData.ItemLevelPreEnhancement > 0)
                    {
                        var enhancersCraftingSkill = BTUtils.GetDbCharacterTradeSkill(character, enhancementType);
                        if (enhancersCraftingSkill < itemData.ItemLevelPreEnhancement * Properties.ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS)
                        {
                            crafterGotSkillpoints = true;
                            var loginReward = new DbCharacterLoginReward
                            {
                                Character_ID = character.ObjectId,
                                Type = "crafting_skill_points",
                                Message = $"Your crafted item {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points from its enhancement stages!",
                                Data = System.Text.Json.JsonSerializer.Serialize(new
                                {
                                    enhancementType = (int)enhancementType,
                                    skillPoints = skillPoints,
                                    secondarySkills = secondarySkills.Select(s => (int)s).ToArray(),
                                    itemName = item.Name,
                                    enhancementTypeName = enhancementTypeName,
                                    itemLevel = itemData.ItemLevelPreEnhancement
                                })
                            };

                            GameServer.Database.AddObject(loginReward);

                            log.Info($"Player {itemData.CraftedBy} is offline - {skillPoints} crafting skill points queued for next login from quality assessment of crafted item {item.Name} (Enhancement: {enhancementType})");
                        }
                    }
                    else
                    {
                        log.Warn($"Character {itemData.CraftedBy} not found in database - skill points not awarded for quality assessment of {item.Name}");
                    }
                }
            }

            if (crafterGotSkillpoints == false && enhancerGotSkillpoints == false)
                return;

            // Send message to current player about the skill point awards
            string recipients = "";
            if (!string.IsNullOrEmpty(playerTargetEnhancer))
            {
                if (samePerson && (crafterGotSkillpoints || enhancerGotSkillpoints))
                    recipients += $" crafter/{enhancementStage} ({playerTargetEnhancer})";
                else if (enhancerGotSkillpoints)
                    recipients += $" {enhancementStage} ({playerTargetEnhancer})";
            }

            if (!string.IsNullOrEmpty(itemData.CraftedBy) && !samePerson && crafterGotSkillpoints)
                recipients += $" crafter ({itemData.CraftedBy})";
            
            if (!string.IsNullOrEmpty(recipients))
            {
                int totalAwarded = skillPoints * ((enhancerGotSkillpoints ? 1 : 0) + (crafterGotSkillpoints ? 1 : 0));
                currentPlayer.Out.SendMessage(
                    $"A new stage on {item.Name} awarded {totalAwarded} {enhancementTypeName} skill points to {recipients}!", 
                    eChatType.CT_System, 
                    eChatLoc.CL_SystemWindow);
            }
        }

        private static bool AwardsBaseCrafterSkillPoints(eCraftingSkill enhancementType)
        {
            return enhancementType == eCraftingSkill.ArmorCrafting
                || enhancementType == eCraftingSkill.WeaponCrafting
                || enhancementType == eCraftingSkill.Tailoring
                || enhancementType == eCraftingSkill.Fletching;
        }

        private static (string accountName, string playerName) GetEnhancerForSkill(DbItemData itemData, eCraftingSkill enhancementType)
        {
            if (itemData == null)
                return (string.Empty, string.Empty);

            if (enhancementType == eCraftingSkill.Alchemy)
                return (itemData.AccountAlchemyEnhancedBy, itemData.AlchemyEnhancedBy);

            if (enhancementType == eCraftingSkill.SpellCrafting)
                return (itemData.AccountSpellcraftEnhancedBy, itemData.SpellcraftEnhancedBy);

            return (itemData.AccountEnhancedBy, itemData.EnhancedBy);
        }

        private static bool AwardsSkillPoints(DbInventoryItem item, eCraftingSkill enhancementType)
        {
            return GetItemMetadata(item)?.AdditionalData?.EnhancementAwardsSkillPoints ?? true;
        }

        private static bool AwardsCompletionXp(DbInventoryItem item)
        {
            return GetItemMetadata(item)?.AdditionalData?.EnhancementAwardsCompletionXp ?? true;
        }

        /// <summary>
        /// Finds a player by name among currently online players
        /// </summary>
        private static GamePlayer FindPlayerByName(string playerName)
        {
            if (string.IsNullOrEmpty(playerName))
                return null;

            return ClientService.Instance.GetPlayerByExactName(playerName);
        }

        private static int GetCrafterSkillValueForCompletionPreview(GamePlayer enhancingPlayer, DbItemData itemData, eCraftingSkill enhancementType)
        {
            if (itemData == null || string.IsNullOrEmpty(itemData.CraftedBy))
                return -1;

            bool sameAccountAsEnhancer = enhancingPlayer != null &&
                ((!string.IsNullOrEmpty(itemData.AccountCraftedBy) && itemData.AccountCraftedBy == enhancingPlayer.AccountName) ||
                 itemData.CraftedBy == enhancingPlayer.Name);

            if (sameAccountAsEnhancer)
                return enhancingPlayer.GetCraftingSkillValue(enhancementType);

            var crafter = FindPlayerByName(itemData.CraftedBy);
            if (crafter == null && string.IsNullOrEmpty(itemData.AccountCraftedBy) == false)
            {
                var crafterClient = ClientService.Instance.GetClientFromAccountName(itemData.AccountCraftedBy);
                if (crafterClient != null && crafterClient.IsPlaying && crafterClient.Player != null && crafterClient.Player.Realm == enhancingPlayer?.Realm)
                {
                    crafter = crafterClient.Player;
                }
            }

            if (crafter != null)
                return crafter.GetCraftingSkillValue(enhancementType);

            var character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(itemData.CraftedBy));
            if (character != null)
                return BTUtils.GetDbCharacterTradeSkill(character, enhancementType);

            return -1;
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
            var itemData = item.ItemData;
            if (itemData == null || !HasAnyEnhancement(itemData))
            {
                player.Out.SendMessage("This item has no enhancement stages.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Get metadata for additional information
            var metadata = GetItemMetadata(item);

            player.Out.SendMessage($"Stage progress for {item.Name}:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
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
            if (itemData.BaseEnhancementType > 0)
            {
                if (itemData.QualityAssessmentCompleted)
                {
                    player.Out.SendMessage($"All stages complete!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    double progressXP = itemData.QualityAssessmentXP / 100.0; // Convert back from stored integer
                    int totalNeeded = GetPointsNeededForCompletion(originalLevel); // Use original level for thresholds
                    string enhancementTypeName = GetEnhancementTypeName((eCraftingSkill)itemData.BaseEnhancementType);

                    player.Out.SendMessage($"Primary Enhancement ({enhancementTypeName}):", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"Progress: {progressXP:F2}/{totalNeeded} points (need {totalNeeded - progressXP:F2} more points)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            // Show secondary enhancement progress
            if (itemData.HasAlchemyEnhancement || itemData.HasSpellcraftEnhancement)
            {
                if (itemData.HasAlchemyEnhancement)
                    player.Out.SendMessage($"Alchemy Enhancement: Applied", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                if (itemData.HasSpellcraftEnhancement)
                    player.Out.SendMessage($"Spellcraft Enhancement: Applied", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

            var itemData = item.ItemData;
            if (itemData != null)
            {
                log.Info($"{item.Name} itemdata marked as deleted in cache.");
                itemData.Deleted = true; 
            }
        }
    }
} 
