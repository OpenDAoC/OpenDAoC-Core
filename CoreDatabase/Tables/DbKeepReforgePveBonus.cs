using DOL.Database.Attributes;
using System;

namespace DOL.Database
{
    [DataTable(TableName = "KeepReforgePveBonus")]
    public class DbKeepReforgePveBonus : DataObject
    {
        public DbKeepReforgePveBonus()
        {
            AllowAdd = true;
            AllowDelete = true;
        }

        private string m_bonusId;
        private string m_itemObjectId;
        private string m_targetKey;
        private string m_targetTokensJson;
        private string m_sourceItemId;
        private string m_sourceItemName;
        private int m_power;
        private DateTime m_createdAt;
        private DateTime m_lastUsedAt;

        [PrimaryKey]
        [DataElement(AllowDbNull = false, Index = true)]
        public string BonusId { get => m_bonusId; set { Dirty = true; m_bonusId = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public string ItemObjectId { get => m_itemObjectId; set { Dirty = true; m_itemObjectId = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public string TargetKey { get => m_targetKey; set { Dirty = true; m_targetKey = value; } }

        [DataElement(AllowDbNull = true, Varchar = 0)]
        public string TargetTokensJson { get => m_targetTokensJson; set { Dirty = true; m_targetTokensJson = value; } }

        [DataElement(AllowDbNull = true)]
        public string SourceItemId { get => m_sourceItemId; set { Dirty = true; m_sourceItemId = value; } }

        [DataElement(AllowDbNull = true)]
        public string SourceItemName { get => m_sourceItemName; set { Dirty = true; m_sourceItemName = value; } }

        [DataElement(AllowDbNull = false)]
        public int Power { get => m_power; set { Dirty = true; m_power = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt { get => m_createdAt; set { Dirty = true; m_createdAt = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime LastUsedAt { get => m_lastUsedAt; set { Dirty = true; m_lastUsedAt = value; } }
    }
}
