using DOL.Database.Attributes;
using System;

namespace DOL.Database
{
    [DataTable(TableName = "FrontierResourceStorage")]
    public class DbFrontierResourceStorage : DataObject
    {
        public DbFrontierResourceStorage()
        {
            AllowAdd = true;
            AllowDelete = true;
        }

        private string m_storageId;
        private string m_storageType;
        private int m_storageKey;
        private int m_albionResources;
        private int m_midgardResources;
        private int m_hiberniaResources;
        private int m_supplies;
        private int m_reforgeAccess;
        private DateTime m_lastUpdated;

        [PrimaryKey]
        [DataElement(AllowDbNull = false, Index = true)]
        public string StorageId { get => m_storageId; set { Dirty = true; m_storageId = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public string StorageType { get => m_storageType; set { Dirty = true; m_storageType = value; } }

        [DataElement(AllowDbNull = false, Index = true)]
        public int StorageKey { get => m_storageKey; set { Dirty = true; m_storageKey = value; } }

        [DataElement(AllowDbNull = false)]
        public int AlbionResources { get => m_albionResources; set { Dirty = true; m_albionResources = value; } }

        [DataElement(AllowDbNull = false)]
        public int MidgardResources { get => m_midgardResources; set { Dirty = true; m_midgardResources = value; } }

        [DataElement(AllowDbNull = false)]
        public int HiberniaResources { get => m_hiberniaResources; set { Dirty = true; m_hiberniaResources = value; } }

        [DataElement(AllowDbNull = false)]
        public int Supplies { get => m_supplies; set { Dirty = true; m_supplies = value; } }

        [DataElement(AllowDbNull = false)]
        public int ReforgeAccess { get => m_reforgeAccess; set { Dirty = true; m_reforgeAccess = value; } }

        [DataElement(AllowDbNull = false)]
        public DateTime LastUpdated { get => m_lastUpdated; set { Dirty = true; m_lastUpdated = value; } }
    }
}
