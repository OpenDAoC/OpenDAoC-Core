using System;
using System.Collections.Generic;
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Metadata structure for storing item information
    /// </summary>
    public class ItemMetadata
    {
        public int OriginalQuality { get; set; }
        public int OriginalLevel { get; set; }
        public int CurrentQuality { get; set; }
        public int CurrentLevel { get; set; }
        public DateTime CraftedDate { get; set; }
        public DateTime? EnhancedDate { get; set; }
        public Dictionary<string, object> AdditionalData { get; set; }

        public ItemMetadata()
        {
            AdditionalData = new Dictionary<string, object>();
            CraftedDate = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Database table for item data tracking
    /// </summary>
    [DataTable(TableName = "ItemData")]
    public class DbItemData : DataObject
    {
        private string m_id_nb;
        private bool m_isCrafted;
        private string m_craftedBy;
        private string m_enhancedBy;
        private int m_enhancementType;
        private string m_secondaryEnhancedBy;
        private int m_secondaryEnhancementType;
        private long m_qualityAssessmentXP;
        private int m_qualityAssessmentLevel;
        private int m_qualityAssessmentSkillPoints;
        private bool m_qualityAssessmentCompleted;
        private long m_secondaryQualityAssessmentXP;
        private bool m_secondaryQualityAssessmentCompleted;
        private string m_boughtInTown;
        private string m_craftedInTown;
        private bool m_deleted;
        private int m_itemLevelPreEnhancement;
        private string m_metadata;
        private string m_accountEnhancedBy;
        private string m_accountSecondaryEnhancedBy;
        private string m_accountCraftedBy;

        /// <summary>
        /// Create a new DbItemData instance
        /// </summary>
        public DbItemData()
        {
            m_id_nb = string.Empty;
            m_craftedBy = string.Empty;
            m_enhancedBy = string.Empty;
            m_enhancementType = 0;
            m_secondaryEnhancedBy = string.Empty;
            m_secondaryEnhancementType = 0;
            m_qualityAssessmentXP = 0;
            m_qualityAssessmentLevel = 0;
            m_qualityAssessmentSkillPoints = 0;
            m_qualityAssessmentCompleted = false;
            m_secondaryQualityAssessmentXP = 0;
            m_secondaryQualityAssessmentCompleted = false;
            m_boughtInTown = string.Empty;
            m_craftedInTown = string.Empty;
            m_deleted = false;
            m_itemLevelPreEnhancement = 0;
            m_metadata = string.Empty;
            m_accountEnhancedBy = string.Empty;
            m_accountSecondaryEnhancedBy = string.Empty;
            m_accountCraftedBy = string.Empty;
        }

        /// <summary>
        /// The item ID
        /// </summary>
        [PrimaryKey]
        public string Id_nb
        {
            get { return m_id_nb; }
            set
            {
                Dirty = true;
                m_id_nb = value;
            }
        }

         [DataElement(AllowDbNull = true)]
        public bool IsCrafted
        {
            get { return m_isCrafted; }
            set
            {
                Dirty = true;
                m_isCrafted = value;
            }
        }

        /// <summary>
        /// The name of the player who crafted this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string CraftedBy
        {
            get { return m_craftedBy; }
            set
            {
                Dirty = true;
                m_craftedBy = value;
            }
        }

        /// <summary>
        /// The name of the player who enhanced this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string EnhancedBy
        {
            get { return m_enhancedBy; }
            set
            {
                Dirty = true;
                m_enhancedBy = value;
            }
        }

        /// <summary>
        /// The crafting skill type used for enhancement (eCraftingSkill)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int EnhancementType
        {
            get { return m_enhancementType; }
            set
            {
                Dirty = true;
                m_enhancementType = value;
            }
        }

        /// <summary>
        /// The name of the player who performed the secondary enhancement
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string SecondaryEnhancedBy
        {
            get { return m_secondaryEnhancedBy; }
            set
            {
                Dirty = true;
                m_secondaryEnhancedBy = value;
            }
        }

        /// <summary>
        /// The crafting skill type used for secondary enhancement (eCraftingSkill)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int SecondaryEnhancementType
        {
            get { return m_secondaryEnhancementType; }
            set
            {
                Dirty = true;
                m_secondaryEnhancementType = value;
            }
        }

        /// <summary>
        /// The XP gained towards quality assessment crafting skill rewards
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long QualityAssessmentXP
        {
            get { return m_qualityAssessmentXP; }
            set
            {
                Dirty = true;
                m_qualityAssessmentXP = value;
            }
        }

        /// <summary>
        /// Whether quality assessment has been completed for this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public bool QualityAssessmentCompleted
        {
            get { return m_qualityAssessmentCompleted; }
            set
            {
                Dirty = true;
                m_qualityAssessmentCompleted = value;
            }
        }

        /// <summary>
        /// The XP gained towards secondary quality assessment crafting skill rewards
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long SecondaryQualityAssessmentXP
        {
            get { return m_secondaryQualityAssessmentXP; }
            set
            {
                Dirty = true;
                m_secondaryQualityAssessmentXP = value;
            }
        }

        /// <summary>
        /// Whether secondary quality assessment has been completed for this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public bool SecondaryQualityAssessmentCompleted
        {
            get { return m_secondaryQualityAssessmentCompleted; }
            set
            {
                Dirty = true;
                m_secondaryQualityAssessmentCompleted = value;
            }
        }

        /// <summary>
        /// The name of the town where this item was bought (if applicable)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string BoughtInTown
        {
            get { return m_boughtInTown; }
            set
            {
                Dirty = true;
                m_boughtInTown = value;
            }
        }

        /// <summary>
        /// The name of the town where this item was crafted (if applicable)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string CraftedInTown
        {
            get { return m_craftedInTown; }
            set
            {
                Dirty = true;
                m_craftedInTown = value;
            }
        }

        /// <summary>
        /// Whether this item has been deleted (sold or destroyed)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public bool Deleted
        {
            get { return m_deleted; }
            set
            {
                Dirty = true;
                m_deleted = value;
            }
        }

        /// <summary>
        /// The item level before enhancement was applied (for consistent calculations)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int ItemLevelPreEnhancement
        {
            get { return m_itemLevelPreEnhancement; }
            set
            {
                Dirty = true;
                m_itemLevelPreEnhancement = value;
            }
        }

        /// <summary>
        /// The account name of the player who primary enhanced this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AccountEnhancedBy
        {
            get { return m_accountEnhancedBy; }
            set
            {
                Dirty = true;
                m_accountEnhancedBy = value;
            }
        }

        /// <summary>
        /// The account name of the player who secondary enhanced this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AccountSecondaryEnhancedBy
        {
            get { return m_accountSecondaryEnhancedBy; }
            set
            {
                Dirty = true;
                m_accountSecondaryEnhancedBy = value;
            }
        }

        /// <summary>
        /// The account name of the player crafted this item
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AccountCraftedBy
        {
            get { return m_accountCraftedBy; }
            set
            {
                Dirty = true;
                m_accountCraftedBy = value;
            }
        }

        /// <summary>
        /// Serialized JSON metadata containing quality, level, and other item information
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 0)]
        public string Metadata
        {
            get { return m_metadata; }
            set
            {
                Dirty = true;
                m_metadata = value;
            }
        }

        /// <summary>
        /// Gets the metadata as an ItemMetadata object
        /// </summary>
        public ItemMetadata GetMetadata()
        {
            if (string.IsNullOrEmpty(m_metadata))
                return new ItemMetadata();

            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<ItemMetadata>(m_metadata);
            }
            catch
            {
                return new ItemMetadata();
            }
        }

        /// <summary>
        /// Sets the metadata from an ItemMetadata object
        /// </summary>
        public void SetMetadata(ItemMetadata metadata)
        {
            if (metadata == null)
            {
                Metadata = string.Empty;
                return;
            }

            try
            {
                Metadata = System.Text.Json.JsonSerializer.Serialize(metadata);
            }
            catch
            {
                Metadata = string.Empty;
            }
        }
    }
} 