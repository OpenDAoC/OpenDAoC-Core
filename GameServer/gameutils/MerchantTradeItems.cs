using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;

namespace DOL.GS
{
	public enum eMerchantWindowSlot : int
	{
		FirstEmptyInPage = -2,
		Invalid = -1,

		FirstInPage = 0,
		LastInPage = MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS - 1,
	}

	public class MerchantRow
	{
		
		public DbMerchantItem DbMerchantItem
		{
			get;
			set;
		}
        public DbItemTemplate DbItemTemplate
		{
			get;
			set;
		}
	}
	/// <summary>
	/// This class represents a full merchant item list
	/// and contains functions that can be used to
	/// add and remove items
	/// </summary>
	public class MerchantTradeItems
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		/// <summary>
		/// The maximum number of items on one page
		/// </summary>
		public const byte MAX_ITEM_IN_TRADEWINDOWS = 30;

		/// <summary>
		/// The maximum number of pages supported by clients
		/// </summary>
		public const int MAX_PAGES_IN_TRADEWINDOWS = 5;

        #region Constructor/Declaration

        // for client one page is 30 items, just need to use scrollbar to see them all
        // item30 will be on page 0
        // item31 will be on page 1



        protected List<MerchantRow> MerchantItems
        {
            get;
            set;
        } = null;


        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="itemsListId"></param>
        public MerchantTradeItems(string itemsListId)
		{
			m_itemsListID = itemsListId;
			if (!string.IsNullOrEmpty(m_itemsListID))
			{
				LoadMerchantData();

            }
        }
		public void LoadMerchantData()
		{
            MerchantItems = new();

            List<DbMerchantItem> dbMerchantItems = DOLDB<DbMerchantItem>.SelectObjects(DB.Column("ItemListID").IsEqualTo(m_itemsListID)).ToList();
            foreach (DbMerchantItem merchantItem in dbMerchantItems)
            {
                DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(merchantItem.ItemTemplateID);
                if (item != null)
                {
                    MerchantItems.Add(new MerchantRow()
                    {
                        DbMerchantItem = merchantItem,
                        DbItemTemplate = item
                    });
                }
                else if (merchantItem.ItemTemplateID.Contains("#") || merchantItem.ItemTemplateID.StartsWith("Unique_")) //uniqueitem
                {
                    item = GameServer.Database.FindObjectByKey<DbItemUnique>(merchantItem.ItemTemplateID);
					if (item != null)
					{
						MerchantItems.Add(new MerchantRow()
						{
							DbMerchantItem = merchantItem,
							DbItemTemplate = item
						});
					} else
					{
						log.Error($"LoadMerchantData - missing item to add - {merchantItem.ItemTemplateID}");
					}
                }

            }
        }

		/// <summary>
		/// Item list id
		/// </summary>
		protected string m_itemsListID;

		/// <summary>
		/// Item list id
		/// </summary>
		public string ItemsListID
		{
			get { return m_itemsListID; }
		}

		/// <summary>
		/// Holds item template instances defined with script
		/// </summary>
		//protected HybridDictionary m_usedItemsTemplates = new HybridDictionary();
		private readonly Lock _lock = new();

		#endregion

		#region Add Trade Item

		/// <summary>
		/// Adds an item to the merchant item list
		/// </summary>
		/// <param name="page">Zero-based page number</param>
		/// <param name="slot">Zero-based slot number</param>
		/// <param name="item">The item template to add</param>
		public virtual bool AddTradeItem(int page, eMerchantWindowSlot slot, DbItemTemplate item)
		{
			lock (_lock)
			{
				if (item == null)
				{
					return false;
				}

				eMerchantWindowSlot pageSlot = GetValidSlot(page, slot);

				if (pageSlot == eMerchantWindowSlot.Invalid)
				{
					log.ErrorFormat("Invalid slot {0} specified for page {1} of TradeItemList {2}", slot, page, ItemsListID);
					return false;
				}
				//todo implement
               // MerchantItems.Add(())

            }

			return true;
		}
        public virtual bool AddTradeItem( MerchantRow row)
        {
            lock (_lock)
            {
				MerchantItems.Add(row);
                //todo implement
                // MerchantItems.Add(())

            }

            return true;
        }

        /// <summary>
        /// Removes an item from trade window
        /// </summary>
        /// <param name="page">Zero-based page number</param>
        /// <param name="slot">Zero-based slot number</param>
        /// <returns>true if removed</returns>
        public virtual bool RemoveTradeItem(int page, eMerchantWindowSlot slot)
		{
			lock (_lock)
			{
				slot = GetValidSlot(page, slot);
				if (slot == eMerchantWindowSlot.Invalid) return false;
				MerchantItems.RemoveAll(A => A.DbMerchantItem.PageNumber == page && A.DbMerchantItem.SlotPosition == (int)slot);
				return true;
			}
		}

		#endregion

		#region Get Inventory Informations

		/// <summary>
		/// Get the list of all items in the specified page by slot
		/// </summary>
		public virtual Dictionary<int, MerchantRow> GetItemsInPage(int page)
		{
			Dictionary<int, MerchantRow> pageItems = new Dictionary<int, MerchantRow>();
			foreach (var row in MerchantItems.Where(a => a.DbMerchantItem.PageNumber == page))
			{
				pageItems[row.DbMerchantItem.SlotPosition] = row;
			}
			return pageItems;
        }

        /// <summary>
        /// Get the item in the specified page and slot
        /// </summary>
        /// <param name="page">The item page</param>
        /// <param name="slot">The item slot</param>
        /// <returns>Item template or null</returns>
        public virtual DbItemTemplate GetItem(int page, eMerchantWindowSlot slot)
		{
			try
			{
				slot = GetValidSlot(page, slot);
				if (slot == eMerchantWindowSlot.Invalid) return null;

				DbItemTemplate item;
				lock (_lock)
				{
					return MerchantItems.FirstOrDefault(a => a.DbMerchantItem.SlotPosition == (int)slot && a.DbMerchantItem.PageNumber == page)?.DbItemTemplate;
				}
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error("Loading merchant items list (" + m_itemsListID + ") page (" + page + ") slot (" + slot + "): ", e);
				return null;
			}
		}

		/// <summary>
		/// Gets a copy of all intems in trade window
		/// </summary>
		/// <returns>A list where key is the slot position and value is the DbItemTemplate</returns>
		public virtual List<DbItemTemplate> GetAllItems()
		{
			return MerchantItems.Select(a => a.DbItemTemplate).ToList();
		}

        public virtual List<MerchantRow> GetAllMerchantData()
        {
			return MerchantItems.ToList();
        }

        /// <summary>
        /// Check if the slot is valid
        /// </summary>
        /// <param name="page">Zero-based page number</param>
        /// <param name="slot">SlotPosition to check</param>
        /// <returns>the slot if it's valid or eMerchantWindowSlot.Invalid if not</returns>
        public virtual eMerchantWindowSlot GetValidSlot(int page, eMerchantWindowSlot slot)
		{
			if (page < 0 || page >= MAX_PAGES_IN_TRADEWINDOWS) return eMerchantWindowSlot.Invalid;

			if (slot == eMerchantWindowSlot.FirstEmptyInPage)
			{
				IDictionary itemsInPage = GetItemsInPage(page);
				for (int i = (int)eMerchantWindowSlot.FirstInPage; i < (int)eMerchantWindowSlot.LastInPage; i++)
				{
					if (!itemsInPage.Contains(i))
						return ((eMerchantWindowSlot)i);
				}
				return eMerchantWindowSlot.Invalid;
			}

			if (slot < eMerchantWindowSlot.FirstInPage || slot > eMerchantWindowSlot.LastInPage)
				return eMerchantWindowSlot.Invalid;

			return slot;
		}

		#endregion
	}
}