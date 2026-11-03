using DOL.Database.Attributes;
using System;

namespace DOL.Database
{
    [DataTable(TableName = "CraftOrders")]
    public class DbCraftOrder : DataObject
    {
        public DbCraftOrder()
        {
            AllowAdd = true;
            AllowDelete = true;
        }

        private string m_ordererName;
        private int m_realmId;
        private string m_itemIdNb;
        private string m_itemName;
        private string m_itemStats;
        private int m_quantity;
        private long m_pricePerUnit;
        private long m_totalEscrowed;
        private string m_status;
        private string m_assignedTo;
        private DateTime m_assignedAt;
        private DateTime m_createdAt;
        private DateTime m_updatedAt;

        [DataElement(AllowDbNull = false, Index = true, Varchar = 64)]
        public string OrdererName
        {
            get => m_ordererName;
            set { Dirty = true; m_ordererName = value; }
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public int RealmId
        {
            get => m_realmId;
            set { Dirty = true; m_realmId = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string ItemIdNb
        {
            get => m_itemIdNb;
            set { Dirty = true; m_itemIdNb = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 128)]
        public string ItemName
        {
            get => m_itemName;
            set { Dirty = true; m_itemName = value; }
        }

        // Stored as JSON string; no Varchar cap → TEXT in MySQL
        [DataElement(AllowDbNull = true)]
        public string ItemStats
        {
            get => m_itemStats;
            set { Dirty = true; m_itemStats = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int Quantity
        {
            get => m_quantity;
            set { Dirty = true; m_quantity = value; }
        }

        [DataElement(AllowDbNull = false)]
        public long PricePerUnit
        {
            get => m_pricePerUnit;
            set { Dirty = true; m_pricePerUnit = value; }
        }

        [DataElement(AllowDbNull = false)]
        public long TotalEscrowed
        {
            get => m_totalEscrowed;
            set { Dirty = true; m_totalEscrowed = value; }
        }

        /// <summary>Values: open | assigned | fulfilled | cancelled</summary>
        [DataElement(AllowDbNull = false, Index = true, Varchar = 16)]
        public string Status
        {
            get => m_status;
            set { Dirty = true; m_status = value; }
        }

        [DataElement(AllowDbNull = true, Index = true, Varchar = 64)]
        public string AssignedTo
        {
            get => m_assignedTo;
            set { Dirty = true; m_assignedTo = value; }
        }

        /// <summary>DateTime.MinValue when not yet assigned.</summary>
        [DataElement(AllowDbNull = false)]
        public DateTime AssignedAt
        {
            get => m_assignedAt;
            set { Dirty = true; m_assignedAt = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt
        {
            get => m_createdAt;
            set { Dirty = true; m_createdAt = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime UpdatedAt
        {
            get => m_updatedAt;
            set { Dirty = true; m_updatedAt = value; }
        }

        private string m_templateName;
        private long m_pendingPrice;
        private string m_pendingPriceCrafterId;
        private string m_pendingPriceCrafterName;

        [DataElement(AllowDbNull = true, Varchar = 128)]
        public string TemplateName
        {
            get => m_templateName;
            set { Dirty = true; m_templateName = value; }
        }

        /// <summary>Pending price quote in copper. 0 means no active quote.</summary>
        [DataElement(AllowDbNull = false)]
        public long PendingPrice
        {
            get => m_pendingPrice;
            set { Dirty = true; m_pendingPrice = value; }
        }

        [DataElement(AllowDbNull = true, Varchar = 128)]
        public string PendingPriceCrafterId
        {
            get => m_pendingPriceCrafterId;
            set { Dirty = true; m_pendingPriceCrafterId = value; }
        }

        [DataElement(AllowDbNull = true, Varchar = 64)]
        public string PendingPriceCrafterName
        {
            get => m_pendingPriceCrafterName;
            set { Dirty = true; m_pendingPriceCrafterName = value; }
        }
    }
}
