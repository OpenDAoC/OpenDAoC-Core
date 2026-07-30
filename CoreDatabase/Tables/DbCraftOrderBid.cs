using DOL.Database.Attributes;
using System;

namespace DOL.Database
{
    /// <summary>
    /// A crafter's price bid on a craft order.
    ///
    /// An order holds at most CraftOrderHelper.MaxBidsPerOrder bids and at most one per account:
    /// a crafter who bids again replaces their own bid rather than taking a second slot.
    /// Bids are deleted once the order leaves the bidding states.
    /// </summary>
    [DataTable(TableName = "CraftOrderBids")]
    public class DbCraftOrderBid : DataObject
    {
        public DbCraftOrderBid()
        {
            AllowAdd = true;
            AllowDelete = true;
        }

        private string m_orderId;
        private string m_crafterId;
        private string m_crafterName;
        private string m_crafterAccountName;
        private long m_priceCopper;
        private DateTime m_createdAt;

        /// <summary>CraftOrders table ObjectId reference.</summary>
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string OrderId
        {
            get => m_orderId;
            set { Dirty = true; m_orderId = value; }
        }

        /// <summary>
        /// Crafter character ObjectId. This is the key the buyer accepts or declines a bid by,
        /// so it is what the client is given to identify a bid.
        /// </summary>
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string CrafterId
        {
            get => m_crafterId;
            set { Dirty = true; m_crafterId = value; }
        }

        [DataElement(AllowDbNull = false, Varchar = 64)]
        public string CrafterName
        {
            get => m_crafterName;
            set { Dirty = true; m_crafterName = value; }
        }

        /// <summary>
        /// Dedup key for the one-bid-per-account rule. Nullable because a bid migrated from the
        /// pre-multi-bid PendingPrice columns may not resolve to a character row any more.
        /// </summary>
        [DataElement(AllowDbNull = true, Index = true, Varchar = 255)]
        public string CrafterAccountName
        {
            get => m_crafterAccountName;
            set { Dirty = true; m_crafterAccountName = value; }
        }

        [DataElement(AllowDbNull = false)]
        public long PriceCopper
        {
            get => m_priceCopper;
            set { Dirty = true; m_priceCopper = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt
        {
            get => m_createdAt;
            set { Dirty = true; m_createdAt = value; }
        }
    }
}
