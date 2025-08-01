using DOL.Database;
using DOL.GS;
using Blackthorn.GS;

namespace DOL.GS
{
    /// <summary>
    /// Interface for Quality Assessment Service to enable dependency injection and testing
    /// </summary>
    public interface IQualityAssessmentService
    {
        /// <summary>
        /// Gets metadata for an item, creating default if none exists
        /// </summary>
        ItemMetadata GetItemMetadata(DbInventoryItem item);

        /// <summary>
        /// Updates metadata for an item
        /// </summary>
        void UpdateItemMetadata(DbInventoryItem item, ItemMetadata metadata);

        /// <summary>
        /// Gets the original item level from metadata
        /// </summary>
        int GetOriginalItemLevel(DbInventoryItem item);

        /// <summary>
        /// Gets the original item quality from metadata
        /// </summary>
        int GetOriginalItemQuality(DbInventoryItem item);

        /// <summary>
        /// Gets both quality assessment and skill point thresholds based on item level
        /// </summary>
        (int pointsNeeded, int rewardEvery) GetItemThresholds(int itemLevel);

        /// <summary>
        /// Gets points needed for completion
        /// </summary>
        int GetPointsNeededForCompletion(int itemLevel);

        /// <summary>
        /// Handles mob kill events to track XP for quality assessment
        /// </summary>
        void HandleMobKill(BTPlayer player, GameNPC killedNpc);

        /// <summary>
        /// Gets quality assessment progress for an item
        /// </summary>
        void GetQualityAssessmentProgress(GamePlayer player, GameInventoryItem item);

        /// <summary>
        /// Marks an item as deleted in the database
        /// </summary>
        void MarkItemAsDeleted(DbInventoryItem item);

        /// <summary>
        /// Initializes the quality assessment service
        /// </summary>
        void Initialize();
    }

    /// <summary>
    /// Wrapper interface for database operations to enable testing
    /// </summary>
    public interface IDatabaseWrapper
    {
        T FindObjectByKey<T>(object key) where T : DataObject;
        void AddObject(DataObject obj);
        void SaveObject(DataObject obj);
        T SelectObject<T>(WhereClause whereClause) where T : DataObject;
    }

    /// <summary>
    /// Wrapper interface for server rules to enable testing
    /// </summary>
    public interface IServerRulesWrapper
    {
        long GetExperienceForLiving(int level);
    }

    /// <summary>
    /// Wrapper interface for client service to enable testing
    /// </summary>
    public interface IClientServiceWrapper
    {
        GamePlayer GetPlayerByExactName(string playerName);
    }

    /// <summary>
    /// Wrapper interface for crafting manager to enable testing
    /// </summary>
    public interface ICraftingManagerWrapper
    {
        string GetSkillFriendlyName(eCraftingSkill skill);
    }

    /// <summary>
    /// Wrapper interface for enhancement manager to enable testing
    /// </summary>
    public interface IEnhancementManagerWrapper
    {
        System.Collections.Generic.List<eCraftingSkill> GetSecondaries(eCraftingSkill enhancementType);
    }
} 