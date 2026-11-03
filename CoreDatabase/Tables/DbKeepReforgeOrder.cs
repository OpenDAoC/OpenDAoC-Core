using DOL.Database.Attributes;
using System;

namespace DOL.Database
{
    [DataTable(TableName = "KeepReforgeOrder")]
    public class DbKeepReforgeOrder : DataObject
    {
        public DbKeepReforgeOrder()
        {
            AllowAdd = true;
            AllowDelete = true;
        }

        private string m_orderId;
        private int m_keepId;
        private string m_keepName;
        private int m_realm;
        private string m_ownerPlayerId;
        private string m_ownerName;
        private string m_ownerAccountName;
        private string m_itemObjectId;
        private string m_itemName;
        private int m_itemLevel;
        private int m_itemModel;
        private int m_itemObjectType;
        private int m_itemType;
        private double m_originalUtility;
        private double m_finalUtility;
        private int m_requiredCraftSkill;
        private string m_requiredMaterialId;
        private string m_requiredMaterialName;
        private int m_materialsRequired;
        private int m_materialsDeposited;
        private int m_albionResourcesRequired;
        private int m_midgardResourcesRequired;
        private int m_hiberniaResourcesRequired;
        private int m_albionResourcesStored;
        private int m_midgardResourcesStored;
        private int m_hiberniaResourcesStored;
        private int m_veilDustResourcesRequired;
        private int m_veilDustResourcesStored;
        private int m_feedBlocksRequired;
        private int m_feedBlocksCompleted;
        private int m_feedBlockSeconds;
        private DateTime m_nextFeedAt;
        private int m_status;
        private string m_requestedStatsJson;
        private string m_crafterPlayerId;
        private string m_crafterName;
        private string m_ownerGuildId;
        private string m_ownerGuildName;
        private string m_ownerAllianceName;
        private DateTime m_createdAt;
        private DateTime m_startedAt;
        private DateTime m_completesAt;
        private DateTime m_capturedAt;
        private int m_capturedByRealm;
        private string m_failureReason;
        private bool m_wantsSkin;
        private bool m_wantsGlow;
        private string m_appearanceApplierAccountName;
        private string m_appearanceApplierName;
        private int m_appliedSkinModel;
        private byte m_appliedSkinExtension;
        private string m_appliedSkinAllowedClasses;
        private string m_appliedSkinName;
        private string m_appliedSkinBy;
        private int m_appliedGlowEffect;
        private string m_appliedGlowName;
        private string m_appliedGlowBy;

        [PrimaryKey]
        [DataElement(AllowDbNull = false, Index = true)]
        public string OrderId { get => m_orderId; set { Dirty = true; m_orderId = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public int KeepId { get => m_keepId; set { Dirty = true; m_keepId = value; } }

        [DataElement(AllowDbNull = false)]
        public string KeepName { get => m_keepName; set { Dirty = true; m_keepName = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm { get => m_realm; set { Dirty = true; m_realm = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public string OwnerPlayerId { get => m_ownerPlayerId; set { Dirty = true; m_ownerPlayerId = value; } }

        [DataElement(AllowDbNull = false)]
        public string OwnerName { get => m_ownerName; set { Dirty = true; m_ownerName = value; } }

        [DataElement(AllowDbNull = true, Index = true)]
        public string OwnerAccountName { get => m_ownerAccountName; set { Dirty = true; m_ownerAccountName = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public string ItemObjectId { get => m_itemObjectId; set { Dirty = true; m_itemObjectId = value; } }

        [DataElement(AllowDbNull = false)]
        public string ItemName { get => m_itemName; set { Dirty = true; m_itemName = value; } }

        [DataElement(AllowDbNull = false)]
        public int ItemLevel { get => m_itemLevel; set { Dirty = true; m_itemLevel = value; } }

        [DataElement(AllowDbNull = false)]
        public int ItemModel { get => m_itemModel; set { Dirty = true; m_itemModel = value; } }

        [DataElement(AllowDbNull = false)]
        public int ItemObjectType { get => m_itemObjectType; set { Dirty = true; m_itemObjectType = value; } }

        [DataElement(AllowDbNull = false)]
        public int ItemType { get => m_itemType; set { Dirty = true; m_itemType = value; } }

        [DataElement(AllowDbNull = false)]
        public double OriginalUtility { get => m_originalUtility; set { Dirty = true; m_originalUtility = value; } }

        [DataElement(AllowDbNull = false)]
        public double FinalUtility { get => m_finalUtility; set { Dirty = true; m_finalUtility = value; } }

        [DataElement(AllowDbNull = false)]
        public int RequiredCraftSkill { get => m_requiredCraftSkill; set { Dirty = true; m_requiredCraftSkill = value; } }

        [DataElement(AllowDbNull = true)]
        public string RequiredMaterialId { get => m_requiredMaterialId; set { Dirty = true; m_requiredMaterialId = value; } }

        [DataElement(AllowDbNull = true)]
        public string RequiredMaterialName { get => m_requiredMaterialName; set { Dirty = true; m_requiredMaterialName = value; } }

        [DataElement(AllowDbNull = false)]
        public int MaterialsRequired { get => m_materialsRequired; set { Dirty = true; m_materialsRequired = value; } }

        [DataElement(AllowDbNull = false)]
        public int MaterialsDeposited { get => m_materialsDeposited; set { Dirty = true; m_materialsDeposited = value; } }

        [DataElement(AllowDbNull = false)]
        public int AlbionResourcesRequired { get => m_albionResourcesRequired; set { Dirty = true; m_albionResourcesRequired = value; } }

        [DataElement(AllowDbNull = false)]
        public int MidgardResourcesRequired { get => m_midgardResourcesRequired; set { Dirty = true; m_midgardResourcesRequired = value; } }

        [DataElement(AllowDbNull = false)]
        public int HiberniaResourcesRequired { get => m_hiberniaResourcesRequired; set { Dirty = true; m_hiberniaResourcesRequired = value; } }

        [DataElement(AllowDbNull = false)]
        public int AlbionResourcesStored { get => m_albionResourcesStored; set { Dirty = true; m_albionResourcesStored = value; } }

        [DataElement(AllowDbNull = false)]
        public int MidgardResourcesStored { get => m_midgardResourcesStored; set { Dirty = true; m_midgardResourcesStored = value; } }

        [DataElement(AllowDbNull = false)]
        public int HiberniaResourcesStored { get => m_hiberniaResourcesStored; set { Dirty = true; m_hiberniaResourcesStored = value; } }

        [DataElement(AllowDbNull = false)]
        public int VeilDustResourcesRequired { get => m_veilDustResourcesRequired; set { Dirty = true; m_veilDustResourcesRequired = value; } }

        [DataElement(AllowDbNull = false)]
        public int VeilDustResourcesStored { get => m_veilDustResourcesStored; set { Dirty = true; m_veilDustResourcesStored = value; } }

        [DataElement(AllowDbNull = false)]
        public int FeedBlocksRequired { get => m_feedBlocksRequired; set { Dirty = true; m_feedBlocksRequired = value; } }

        [DataElement(AllowDbNull = false)]
        public int FeedBlocksCompleted { get => m_feedBlocksCompleted; set { Dirty = true; m_feedBlocksCompleted = value; } }

        [DataElement(AllowDbNull = false)]
        public int FeedBlockSeconds { get => m_feedBlockSeconds; set { Dirty = true; m_feedBlockSeconds = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime NextFeedAt { get => m_nextFeedAt; set { Dirty = true; m_nextFeedAt = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Status { get => m_status; set { Dirty = true; m_status = value; } }

        [DataElement(AllowDbNull = true, Varchar = 0)]
        public string RequestedStatsJson { get => m_requestedStatsJson; set { Dirty = true; m_requestedStatsJson = value; } }

        [DataElement(AllowDbNull = true)]
        public string CrafterPlayerId { get => m_crafterPlayerId; set { Dirty = true; m_crafterPlayerId = value; } }

        [DataElement(AllowDbNull = true)]
        public string CrafterName { get => m_crafterName; set { Dirty = true; m_crafterName = value; } }

        [DataElement(AllowDbNull = true, Index = true)]
        public string OwnerGuildId { get => m_ownerGuildId; set { Dirty = true; m_ownerGuildId = value; } }

        [DataElement(AllowDbNull = true)]
        public string OwnerGuildName { get => m_ownerGuildName; set { Dirty = true; m_ownerGuildName = value; } }

        [DataElement(AllowDbNull = true)]
        public string OwnerAllianceName { get => m_ownerAllianceName; set { Dirty = true; m_ownerAllianceName = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get => m_createdAt; set { Dirty = true; m_createdAt = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime StartedAt { get => m_startedAt; set { Dirty = true; m_startedAt = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime CompletesAt { get => m_completesAt; set { Dirty = true; m_completesAt = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime CapturedAt { get => m_capturedAt; set { Dirty = true; m_capturedAt = value; } }

        [DataElement(AllowDbNull = false)]
        public int CapturedByRealm { get => m_capturedByRealm; set { Dirty = true; m_capturedByRealm = value; } }

        [DataElement(AllowDbNull = true)]
        public string FailureReason { get => m_failureReason; set { Dirty = true; m_failureReason = value; } }

        /// <summary>The owner has asked for a new appearance to be put on the item while it reforges.</summary>
        [DataElement(AllowDbNull = false)]
        public bool WantsSkin { get => m_wantsSkin; set { Dirty = true; m_wantsSkin = value; } }

        /// <summary>The owner has asked for a new glow to be put on the item while it reforges.</summary>
        [DataElement(AllowDbNull = false)]
        public bool WantsGlow { get => m_wantsGlow; set { Dirty = true; m_wantsGlow = value; } }

        /// <summary>
        /// The account the owner trusts to choose and apply what was asked for. The owner names a
        /// character, but any character of that account may act on it.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AppearanceApplierAccountName { get => m_appearanceApplierAccountName; set { Dirty = true; m_appearanceApplierAccountName = value; } }

        [DataElement(AllowDbNull = true)]
        public string AppearanceApplierName { get => m_appearanceApplierName; set { Dirty = true; m_appearanceApplierName = value; } }

        /// <summary>The model the item takes on when claimed, 0 while no appearance has been applied.</summary>
        [DataElement(AllowDbNull = false)]
        public int AppliedSkinModel { get => m_appliedSkinModel; set { Dirty = true; m_appliedSkinModel = value; } }

        [DataElement(AllowDbNull = false)]
        public byte AppliedSkinExtension { get => m_appliedSkinExtension; set { Dirty = true; m_appliedSkinExtension = value; } }

        /// <summary>The class restriction the appearance puts on the item, or null to leave the item's own.</summary>
        [DataElement(AllowDbNull = true)]
        public string AppliedSkinAllowedClasses { get => m_appliedSkinAllowedClasses; set { Dirty = true; m_appliedSkinAllowedClasses = value; } }

        [DataElement(AllowDbNull = true)]
        public string AppliedSkinName { get => m_appliedSkinName; set { Dirty = true; m_appliedSkinName = value; } }

        [DataElement(AllowDbNull = true)]
        public string AppliedSkinBy { get => m_appliedSkinBy; set { Dirty = true; m_appliedSkinBy = value; } }

        /// <summary>The glow the item takes on when claimed, 0 while no glow has been applied.</summary>
        [DataElement(AllowDbNull = false)]
        public int AppliedGlowEffect { get => m_appliedGlowEffect; set { Dirty = true; m_appliedGlowEffect = value; } }

        [DataElement(AllowDbNull = true)]
        public string AppliedGlowName { get => m_appliedGlowName; set { Dirty = true; m_appliedGlowName = value; } }

        [DataElement(AllowDbNull = true)]
        public string AppliedGlowBy { get => m_appliedGlowBy; set { Dirty = true; m_appliedGlowBy = value; } }
    }
}
