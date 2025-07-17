using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// Service to handle quality assessment XP tracking for enhanced items
    /// </summary>
    public static class QualityAssessmentService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(typeof(QualityAssessmentService));

        /// <summary>
        /// Initializes the quality assessment service
        /// </summary>
        public static void Initialize()
        {
            if (log.IsInfoEnabled)
                log.Info("Quality Assessment Service initialized");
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

            // Check if player has enhanced items equipped
            var enhancedItems = GetEquippedEnhancedItems(player);
            if (enhancedItems.Count == 0)
                return;

            // Calculate XP value (1 green+ mob = 1 XP for quality assessment)
            long xpValue = 1;

            // Update XP for all equipped enhanced items
            foreach (var item in enhancedItems)
            {
                UpdateQualityAssessmentXP(player, item, xpValue);
            }
        }

        /// <summary>
        /// Gets all equipped enhanced items
        /// </summary>
        private static List<DbInventoryItem> GetEquippedEnhancedItems(GamePlayer player)
        {
            var enhancedItems = new List<DbInventoryItem>();

            // Check all equipped slots
            for (int slot = (int)eInventorySlot.RightHandWeapon; slot <= (int)eInventorySlot.Cloak; slot++)
            {
                var item = player.Inventory.GetItem((eInventorySlot)slot);
                if (item != null && IsEnhanced(item))
                {
                    enhancedItems.Add(item);
                }
            }

            return enhancedItems;
        }

        /// <summary>
        /// Checks if an item is enhanced
        /// </summary>
        private static bool IsEnhanced(DbInventoryItem item)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            return itemData != null && itemData.EnhancementType > 0;
        }

        /// <summary>
        /// Updates quality assessment XP for an item
        /// </summary>
        private static void UpdateQualityAssessmentXP(GamePlayer player, DbInventoryItem item, long xpValue)
        {
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            if (itemData == null || itemData.EnhancementType == 0)
                return;

            // Initialize quality assessment level if not set
            if (itemData.QualityAssessmentLevel == 0)
            {
                itemData.QualityAssessmentLevel = item.Level;
            }

            // Add XP
            itemData.QualityAssessmentXP += xpValue;

            // Check if threshold is reached for skill point reward
            CheckAndAwardSkillPoints(player, item, itemData);

            // Save changes
            GameServer.Database.SaveObject(itemData);
        }

        /// <summary>
        /// Checks if skill point threshold is reached and awards skill points
        /// </summary>
        private static void CheckAndAwardSkillPoints(GamePlayer player, DbInventoryItem item, DbItemData itemData)
        {
            int threshold = GetSkillPointThreshold(itemData.QualityAssessmentLevel);
            int currentSkillPoints = itemData.QualityAssessmentSkillPoints;
            int newSkillPoints = (int)(itemData.QualityAssessmentXP / threshold);

            if (newSkillPoints > currentSkillPoints)
            {
                int skillPointsToAward = newSkillPoints - currentSkillPoints;
                AwardSkillPoints(player, item, skillPointsToAward, (eCraftingSkill)itemData.EnhancementType);
                itemData.QualityAssessmentSkillPoints = newSkillPoints;
            }
        }

        /// <summary>
        /// Gets the skill point threshold based on item level
        /// </summary>
        private static int GetSkillPointThreshold(int itemLevel)
        {
            if (itemLevel < 10)
                return 30 * 6; // 180 green+ mobs
            else if (itemLevel < 20)
                return 45 * 9; // 405 green+ mobs
            else if (itemLevel < 30)
                return 60 * 12; // 720 green+ mobs
            else if (itemLevel < 40)
                return 90 * 18; // 1620 green+ mobs
            else
                return 120 * 24; // 2880 green+ mobs
        }

        /// <summary>
        /// Awards skill points to the player
        /// </summary>
        private static void AwardSkillPoints(GamePlayer player, DbInventoryItem item, int skillPoints, eCraftingSkill enhancementType)
        {
            // Award main skill point (the enhancement type)
            player.GainCraftingSkill(enhancementType, skillPoints);

            // Award all relevant secondary craft skills based on enhancement type
            var secondarySkills = GetSecondarySkills(enhancementType);
            foreach (var skill in secondarySkills)
            {
                player.GainCraftingSkill(skill, skillPoints);
            }

            // Update crafting skills display
            player.Out.SendUpdateCraftingSkills();

            // Send message to player
            string enhancementTypeName = GetEnhancementTypeName(enhancementType);
            player.Out.SendMessage(
                $"Your quality assessment of {item.Name} has earned you {skillPoints} {enhancementTypeName} skill points!", 
                eChatType.CT_Important, 
                eChatLoc.CL_SystemWindow);

            log.Info($"Player {player.Name} awarded {skillPoints} crafting skill points from quality assessment of {item.Name} (Enhancement: {enhancementType})");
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
            if (itemData == null || itemData.QualityAssessmentLevel == 0 || itemData.EnhancementType == 0)
            {
                player.Out.SendMessage("This item has no quality assessment progress.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int threshold = GetSkillPointThreshold(itemData.QualityAssessmentLevel);
            int currentProgress = (int)(itemData.QualityAssessmentXP % threshold);
            int totalSkillPoints = itemData.QualityAssessmentSkillPoints;
            string enhancementTypeName = GetEnhancementTypeName((eCraftingSkill)itemData.EnhancementType);

            player.Out.SendMessage($"Quality Assessment Progress for {item.Name}:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Enhancement Type: {enhancementTypeName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Current Progress: {currentProgress}/{threshold} green+ mobs", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Total Skill Points Earned: {totalSkillPoints}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
} 