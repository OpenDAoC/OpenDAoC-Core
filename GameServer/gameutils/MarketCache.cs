using System.Collections.Generic;
using System.Threading;
using System.Linq;
using DOL.Database;

namespace DOL.GS
{
	public class MarketCache
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		private static Dictionary<string, DbInventoryItem> m_itemCache = null;

		// Indexes for fast filtering
		private static Dictionary<int, List<DbInventoryItem>> m_itemsByItemType = null;
		private static Dictionary<int, List<DbInventoryItem>> m_itemsByObjectType = null;
		private static Dictionary<int, HashSet<DbInventoryItem>> m_craftedItems = null;
		private static Dictionary<int, HashSet<DbInventoryItem>> m_itemsWithProcs = null;
		private static Dictionary<int, HashSet<DbInventoryItem>> m_itemsWithVisuals = null;

		private static readonly Lock _cacheLock = new();

		/// <summary>
		/// Return a List of all items in the cache
		/// </summary>
		public static List<DbInventoryItem> Items
		{
			get { return new List<DbInventoryItem>(m_itemCache.Values); }
		}


		/// <summary>
		/// Load or reload all items into the market cache
		/// </summary>
		public static bool Initialize()
		{
			log.Info("Building Market Cache with indexes....");
			try
			{
				m_itemCache = new Dictionary<string, DbInventoryItem>();
				m_itemsByItemType = new Dictionary<int, List<DbInventoryItem>>();
				m_itemsByObjectType = new Dictionary<int, List<DbInventoryItem>>();
				m_craftedItems = new Dictionary<int, HashSet<DbInventoryItem>>();
				m_itemsWithProcs = new Dictionary<int, HashSet<DbInventoryItem>>();
				m_itemsWithVisuals = new Dictionary<int, HashSet<DbInventoryItem>>();

				var filterBySlot = DB.Column("SlotPosition").IsGreaterOrEqualTo((int)eInventorySlot.Consignment_First).And(DB.Column("SlotPosition").IsLessOrEqualTo((int)eInventorySlot.Consignment_Last));
				var list = DOLDB<DbInventoryItem>.SelectObjects(filterBySlot); // [BT] Removed DB.Column("OwnerLot").IsGreaterThan(0) from the filter
				//var list = DOLDB<DbInventoryItem>.SelectAllObjects();
				
				foreach (DbInventoryItem item in list)
				{
					GameInventoryItem playerItem = GameInventoryItem.Create(item);
					if (playerItem == null) continue;
					
					m_itemCache.Add(item.ObjectId, playerItem);
					
					// Build indexes
					AddToListIndex(m_itemsByItemType, item.Item_Type, playerItem);
					AddToListIndex(m_itemsByObjectType, item.Object_Type, playerItem);
					
					// Index crafted items
					if (item.IsCrafted)
					{
						AddToHashSetIndex(m_craftedItems, 1, playerItem);
					}
					
					// Index items with procs
					if (item.ProcSpellID > 0 || item.ProcSpellID1 > 0)
					{
						AddToHashSetIndex(m_itemsWithProcs, 1, playerItem);
					}
					
					// Index items with visual effects
					if (item.Effect > 0)
					{
						AddToHashSetIndex(m_itemsWithVisuals, 1, playerItem);
					}
				}

				log.Info($"Market Cache initialized with {m_itemCache.Count} items and {m_itemsByItemType.Count} ItemType indexes, {m_itemsByObjectType.Count} ObjectType indexes.");
			}
			catch
			{
				return false;
			}

			return true;
		}

		private static void AddToListIndex(Dictionary<int, List<DbInventoryItem>> index, int key, DbInventoryItem item)
		{
			if (!index.ContainsKey(key))
			{
				index[key] = new List<DbInventoryItem>();
			}
			index[key].Add(item);
		}

		private static void AddToHashSetIndex(Dictionary<int, HashSet<DbInventoryItem>> index, int key, DbInventoryItem item)
		{
			if (!index.ContainsKey(key))
			{
				index[key] = new HashSet<DbInventoryItem>();
			}
			index[key].Add(item);
		}

		/// <summary>
		/// Add an item to the market cache
		/// </summary>
		/// <param name="item"></param>
		/// <returns></returns>
		public static bool AddItem(DbInventoryItem item)
		{
			bool added = false;

			if (item != null && item.OwnerID != null)
			{
				lock (_cacheLock)
				{
					if (m_itemCache.ContainsKey(item.ObjectId) == false)
					{
						m_itemCache.Add(item.ObjectId, item);
						
						// Update indexes
						AddToListIndex(m_itemsByItemType, item.Item_Type, item);
						AddToListIndex(m_itemsByObjectType, item.Object_Type, item);
						
						if (item.IsCrafted)
						{
							AddToHashSetIndex(m_craftedItems, 1, item);
						}
						
						if (item.ProcSpellID > 0 || item.ProcSpellID1 > 0)
						{
							AddToHashSetIndex(m_itemsWithProcs, 1, item);
						}
						
						if (item.Effect > 0)
						{
							AddToHashSetIndex(m_itemsWithVisuals, 1, item);
						}
						
						added = true;
					}
					else
					{
						log.Error("Attempted to add duplicate item to Market Cache " + item.ObjectId);
					}
				}
			}

			return added;
		}

		/// <summary>
		/// Remove an item from the market cache
		/// </summary>
		/// <param name="item"></param>
		/// <returns></returns>
		public static bool RemoveItem(DbInventoryItem item)
		{
			if (item == null)
				return false;

			lock (_cacheLock)
			{
				bool removed = m_itemCache.Remove(item.ObjectId);
				
				if (removed)
				{
					// Update indexes
					RemoveFromListIndex(m_itemsByItemType, item.Item_Type, item);
					RemoveFromListIndex(m_itemsByObjectType, item.Object_Type, item);
					RemoveFromHashSetIndex(m_craftedItems, 1, item);
					RemoveFromHashSetIndex(m_itemsWithProcs, 1, item);
					RemoveFromHashSetIndex(m_itemsWithVisuals, 1, item);
				}
				
				return removed;
			}
		}

		private static void RemoveFromListIndex(Dictionary<int, List<DbInventoryItem>> index, int key, DbInventoryItem item)
		{
			if (index.ContainsKey(key))
			{
				index[key].Remove(item);
				if (index[key].Count == 0)
				{
					index.Remove(key);
				}
			}
		}

		private static void RemoveFromHashSetIndex(Dictionary<int, HashSet<DbInventoryItem>> index, int key, DbInventoryItem item)
		{
			if (index.ContainsKey(key))
			{
				index[key].Remove(item);
				if (index[key].Count == 0)
				{
					index.Remove(key);
				}
			}
		}

		public static bool HasItem(DbInventoryItem item)
		{
			bool hasitem = false;

			if (item != null)
			{
				lock (_cacheLock)
				{
					if (m_itemCache.ContainsKey(item.ObjectId))
					{
						hasitem = true;
					}
				}
			}

			return hasitem;
		}

		/// <summary>
		/// Get items by Item_Type - Fast indexed lookup
		/// </summary>
		public static IEnumerable<DbInventoryItem> GetItemsByItemType(int itemType)
		{
			lock (_cacheLock)
			{
				return m_itemsByItemType.TryGetValue(itemType, out var items) ? items.ToList() : Enumerable.Empty<DbInventoryItem>();
			}
		}

		/// <summary>
		/// Get items by Object_Type - Fast indexed lookup
		/// </summary>
		public static IEnumerable<DbInventoryItem> GetItemsByObjectType(int objectType)
		{
			lock (_cacheLock)
			{
				return m_itemsByObjectType.TryGetValue(objectType, out var items) ? items.ToList() : Enumerable.Empty<DbInventoryItem>();
			}
		}

		/// <summary>
		/// Get crafted items - Fast indexed lookup
		/// </summary>
		public static IEnumerable<DbInventoryItem> GetCraftedItems()
		{
			lock (_cacheLock)
			{
				return m_craftedItems.TryGetValue(1, out var items) ? items.ToList() : Enumerable.Empty<DbInventoryItem>();
			}
		}

		/// <summary>
		/// Get items with procs - Fast indexed lookup
		/// </summary>
		public static IEnumerable<DbInventoryItem> GetItemsWithProcs()
		{
			lock (_cacheLock)
			{
				return m_itemsWithProcs.TryGetValue(1, out var items) ? items.ToList() : Enumerable.Empty<DbInventoryItem>();
			}
		}

		/// <summary>
		/// Get items with visual effects - Fast indexed lookup
		/// </summary>
		public static IEnumerable<DbInventoryItem> GetItemsWithVisuals()
		{
			lock (_cacheLock)
			{
				return m_itemsWithVisuals.TryGetValue(1, out var items) ? items.ToList() : Enumerable.Empty<DbInventoryItem>();
			}
		}

		/// <summary>
		/// Get items by multiple Item_Types at once - Fast indexed lookup
		/// </summary>
		public static IEnumerable<DbInventoryItem> GetItemsByItemTypes(params int[] itemTypes)
		{
			lock (_cacheLock)
			{
				var result = new List<DbInventoryItem>();
				foreach (var itemType in itemTypes)
				{
					if (m_itemsByItemType.TryGetValue(itemType, out var items))
					{
						result.AddRange(items);
					}
				}
				return result;
			}
		}
	}
}
