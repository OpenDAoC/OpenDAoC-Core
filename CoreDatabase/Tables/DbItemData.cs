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

        /// <summary>
        /// Create a new DbItemData instance
        /// </summary>
        public DbItemData()
        {
            m_id_nb = string.Empty;
            m_craftedBy = string.Empty;
            m_enhancedBy = string.Empty;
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
    }
} 