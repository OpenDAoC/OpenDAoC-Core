using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Stores reusable rules that classify mobs into quest creature types.
    /// </summary>
    [DataTable(TableName = "mobcreaturetyperule")]
    public class DbMobCreatureTypeRule : DataObject
    {
        private string m_creatureType = string.Empty;
        private string m_matchField = string.Empty;
        private string m_matchOperator = string.Empty;
        private string m_matchValue = string.Empty;
        private int m_priority;
        private bool m_enabled = true;
        private string m_notes = string.Empty;

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string CreatureType
        {
            get => m_creatureType;
            set
            {
                Dirty = true;
                m_creatureType = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 50)]
        public string MatchField
        {
            get => m_matchField;
            set
            {
                Dirty = true;
                m_matchField = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 50)]
        public string MatchOperator
        {
            get => m_matchOperator;
            set
            {
                Dirty = true;
                m_matchOperator = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string MatchValue
        {
            get => m_matchValue;
            set
            {
                Dirty = true;
                m_matchValue = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int Priority
        {
            get => m_priority;
            set
            {
                Dirty = true;
                m_priority = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public bool Enabled
        {
            get => m_enabled;
            set
            {
                Dirty = true;
                m_enabled = value;
            }
        }

        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string Notes
        {
            get => m_notes;
            set
            {
                Dirty = true;
                m_notes = value;
            }
        }
    }
}
