using DOL.Database.Attributes;

namespace DOL.Database
{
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
        private long m_qualityAssessmentXP;
        private int m_qualityAssessmentLevel;
        private int m_qualityAssessmentSkillPoints;

        /// <summary>
        /// Create a new DbItemData instance
        /// </summary>
        public DbItemData()
        {
            m_id_nb = string.Empty;
            m_craftedBy = string.Empty;
            m_enhancedBy = string.Empty;
            m_enhancementType = 0;
            m_qualityAssessmentXP = 0;
            m_qualityAssessmentLevel = 0;
            m_qualityAssessmentSkillPoints = 0;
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
        /// The item level when quality assessment was started (for threshold calculation)
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int QualityAssessmentLevel
        {
            get { return m_qualityAssessmentLevel; }
            set
            {
                Dirty = true;
                m_qualityAssessmentLevel = value;
            }
        }

        /// <summary>
        /// The number of skill points already awarded through quality assessment
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int QualityAssessmentSkillPoints
        {
            get { return m_qualityAssessmentSkillPoints; }
            set
            {
                Dirty = true;
                m_qualityAssessmentSkillPoints = value;
            }
        }
    }
} 