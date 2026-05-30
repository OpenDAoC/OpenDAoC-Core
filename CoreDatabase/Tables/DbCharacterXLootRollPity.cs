using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "CharacterXLootRollPity")]
    public class DbCharacterXLootRollPity : DataObject
    {
        private string m_characterID = string.Empty;
        private string m_itemPityKey = string.Empty;
        private int m_pityBonus;
        private DateTime m_lastUpdatedUtc = DateTime.MinValue;

        [DataElement(AllowDbNull = false, Varchar = 100, Index = true)]
        public string CharacterID
        {
            get => m_characterID;
            set
            {
                Dirty = true;
                m_characterID = value;
            }
        }

        [DataElement(AllowDbNull = false, Varchar = 255, Index = true)]
        public string ItemPityKey
        {
            get => m_itemPityKey;
            set
            {
                Dirty = true;
                m_itemPityKey = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public int PityBonus
        {
            get => m_pityBonus;
            set
            {
                Dirty = true;
                m_pityBonus = Math.Max(0, value);
            }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastUpdatedUtc
        {
            get => m_lastUpdatedUtc;
            set
            {
                Dirty = true;
                m_lastUpdatedUtc = value;
            }
        }
    }
}
