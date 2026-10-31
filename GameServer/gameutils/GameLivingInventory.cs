using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;

namespace DOL.GS
{
	public abstract class GameLivingInventory : IGameInventory
	{
		private static readonly Logging.Logger Log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		public static FrozenSet<eInventorySlot> EquipmentSlots { get; } = new HashSet<eInventorySlot>()
		{
			eInventorySlot.Horse,
			eInventorySlot.HorseArmor,
			eInventorySlot.HorseBarding,
			eInventorySlot.RightHandWeapon,
			eInventorySlot.LeftHandWeapon,
			eInventorySlot.TwoHandWeapon,
			eInventorySlot.DistanceWeapon,
			eInventorySlot.FirstQuiver,
			eInventorySlot.SecondQuiver,
			eInventorySlot.ThirdQuiver,
			eInventorySlot.FourthQuiver,
			eInventorySlot.HeadArmor,
			eInventorySlot.HandsArmor,
			eInventorySlot.FeetArmor,
			eInventorySlot.Jewelry,
			eInventorySlot.TorsoArmor,
			eInventorySlot.Cloak,
			eInventorySlot.LegsArmor,
			eInventorySlot.ArmsArmor,
			eInventorySlot.Neck,
			eInventorySlot.Waist,
			eInventorySlot.LeftBracer,
			eInventorySlot.RightBracer,
			eInventorySlot.LeftRing,
			eInventorySlot.RightRing,
			eInventorySlot.Mythical,
		}.ToFrozenSet();

		public static FrozenSet<eInventorySlot> VisibleSlots { get; } = new HashSet<eInventorySlot>()
		{
			eInventorySlot.RightHandWeapon,
			eInventorySlot.LeftHandWeapon,
			eInventorySlot.TwoHandWeapon,
			eInventorySlot.DistanceWeapon,
			eInventorySlot.HeadArmor,
			eInventorySlot.HandsArmor,
			eInventorySlot.FeetArmor,
			eInventorySlot.TorsoArmor,
			eInventorySlot.Cloak,
			eInventorySlot.LegsArmor,
			eInventorySlot.ArmsArmor
		}.ToFrozenSet();

		private readonly Lock _inventoryLock = new();
		public Lock Lock => _inventoryLock;

		#region Constructor/Declaration/LoadDatabase/SaveDatabase

		/// <summary>
		/// The complete inventory of all living including
		/// for players the vault, the equipped items and the backpack
		/// and for mob the quest drops ect ...
		/// </summary>
		protected readonly Dictionary<eInventorySlot, DbInventoryItem> m_items = [];

		protected readonly List<DbInventoryItem> _itemsAwaitingDeletion = [];

		/// <summary>
		/// Holds all changed slots
		/// </summary>
		protected List<eInventorySlot> m_changedSlots = [];

		/// <summary>
		/// Holds the begin changes counter for slot updates
		/// </summary>
		protected int m_changesCounter;

		public virtual bool LoadFromDatabase(string inventoryId)
		{
			return false;
		}

		public virtual Task<IList> StartLoadFromDatabaseTask(string inventoryId)
		{
			return null;
		}

		public virtual bool LoadInventory(string inventoryId, IList items)
		{
			return false;
		}

		public virtual bool SaveIntoDatabase(string inventoryId)
		{
			return false;
		}

		#endregion

		#region Get Inventory Informations

		/// <summary>
		/// Counts used/free slots between min and max
		/// </summary>
		/// <param name="countUsed"></param>
		/// <param name="minSlot"></param>
		/// <param name="maxSlot"></param>
		/// <returns></returns>
		public int CountSlots(bool countUsed, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			// If lower slot is greater than upper slot, flip the values.
			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			int result = 0;

			lock (Lock)
			{
				for (eInventorySlot i = minSlot; i <= maxSlot; i++)
				{
					if (m_items.ContainsKey(i))
					{
						if (countUsed)
							result++;
					}
					else
					{
						if (!countUsed)
							result++;
					}
				}

				return result;
			}
		}

		/// <summary>
		/// Count items of some type
		/// </summary>
		/// <param name="itemtemplateID">template to count</param>
		/// <param name="minSlot">first slot</param>
		/// <param name="maxSlot">last slot</param>
		/// <returns>number of matched items found</returns>
		public int CountItemTemplate(string itemTemplateID, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			lock (Lock)
			{
				int count = 0;

				// If lower slot is greater than upper slot, flip the values.
				if (minSlot > maxSlot)
				{
					eInventorySlot tmp = minSlot;
					minSlot = maxSlot;
					maxSlot = tmp;
				}

				DbInventoryItem item;

				for (eInventorySlot i = minSlot; i <= maxSlot; i++)
				{
					if (m_items.TryGetValue(i, out item) && item.Id_nb == itemTemplateID)
					{
						count += item.Count;
					}
				}

				return count++;
			}
		}

		/// <summary>
		/// Checks if specified count of slots is free
		/// </summary>
		/// <param name="count"></param>
		/// <param name="minSlot"></param>
		/// <param name="maxSlot"></param>
		/// <returns></returns>
		public bool IsSlotsFree(int count, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			if (count < 1)
				return true;

			// If lower slot is greater than upper slot, flip the values.
			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			lock (Lock)
			{
				for (eInventorySlot i = minSlot; i <= maxSlot; i++)
				{
					if (m_items.ContainsKey(i))
						continue;

					count--;

					if (count <= 0)
						return true;
				}

				return false;
			}
		}

		/// <summary>
		/// Find the first empty slot in the inventory
		/// </summary>
		/// <param name="first">SlotPosition to start the search</param>
		/// <param name="last">SlotPosition to stop the search</param>
		/// <returns>the empty inventory slot or eInventorySlot.Invalid if they are all full</returns>
		public virtual eInventorySlot FindFirstEmptySlot(eInventorySlot first, eInventorySlot last)
		{
			return FindSlot(first, last, true, true, false, null);
		}

		/// <summary>
		/// Find the last empty slot in the inventory
		/// </summary>
		/// <param name="first">SlotPosition to start the search</param>
		/// <param name="last">SlotPosition to stop the search</param>
		/// <returns>the empty inventory slot or eInventorySlot.Invalid</returns>
		public virtual eInventorySlot FindLastEmptySlot(eInventorySlot first, eInventorySlot last)
		{
			return FindSlot(first, last, false, true, false, null);
		}

		/// <summary>
		/// Find the first full slot in the inventory
		/// </summary>
		/// <param name="first">SlotPosition to start the search</param>
		/// <param name="last">SlotPosition to stop the search</param>
		/// <returns>the empty inventory slot or eInventorySlot.Invalid</returns>
		public virtual eInventorySlot FindFirstFullSlot(eInventorySlot first, eInventorySlot last)
		{
			return FindSlot(first, last, true, false, false, null);
		}

		/// <summary>
		/// Find the last full slot in the inventory
		/// </summary>
		/// <param name="first">SlotPosition to start the search</param>
		/// <param name="last">SlotPosition to stop the search</param>
		/// <returns>the empty inventory slot or eInventorySlot.Invalid</returns>
		public virtual eInventorySlot FindLastFullSlot(eInventorySlot first, eInventorySlot last)
		{
			return FindSlot(first, last, false, false, false, null);
		}

		public virtual eInventorySlot FindFirstPartiallyFullSlot(eInventorySlot first, eInventorySlot last, DbInventoryItem item)
		{
			return FindSlot(first, last, true, false, true, item);
		}

		public virtual eInventorySlot FindLastPartiallyFullSlot(eInventorySlot first, eInventorySlot last, DbInventoryItem item)
		{
			return FindSlot(first, last, false, false, true, item);
		}

		/// <summary>
		/// Check if the slot is valid in the inventory
		/// </summary>
		/// <param name="slot">SlotPosition to check</param>
		/// <returns>the slot if it's valid or eInventorySlot.Invalid if not</returns>
		protected virtual eInventorySlot GetValidInventorySlot(eInventorySlot slot)
		{
			if ((slot >= eInventorySlot.RightHandWeapon && slot <= eInventorySlot.FourthQuiver)
			    || (slot >= eInventorySlot.HeadArmor && slot <= eInventorySlot.Neck)
			    || (slot >= eInventorySlot.HorseArmor && slot <= eInventorySlot.Horse)
			    || (slot >= eInventorySlot.Waist && slot <= eInventorySlot.Mythical)
			    || (slot == eInventorySlot.Ground)
			    // INVENTAIRE DES CHEVAUX
			    || (slot >= eInventorySlot.FirstBagHorse && slot <= eInventorySlot.LastBagHorse))
				return slot;

			return eInventorySlot.Invalid;
		}

		/// <summary>
		/// Searches between two slots for the first or last full or empty slot
		/// </summary>
		protected virtual eInventorySlot FindSlot(eInventorySlot first, eInventorySlot last, bool searchFromFirst, bool searchEmpty, bool searchPartiallyFull, DbInventoryItem item)
		{
			if (searchPartiallyFull)
			{
				if (searchEmpty)
					throw new ArgumentException($"If {nameof(searchPartiallyFull)} is true, {nameof(searchEmpty)} must be false.");

				if (item == null)
					throw new ArgumentException($"If {nameof(searchPartiallyFull)} is true, {nameof(item)} must not be null.");
			}

			lock (Lock)
			{
				first = GetValidInventorySlot(first);
				last = GetValidInventorySlot(last);

				if (first == eInventorySlot.Invalid || last == eInventorySlot.Invalid)
					return eInventorySlot.Invalid;

				if (first > last)
					(last, first) = (first, last);

				if (searchEmpty)
					return FindEmpty();
				else if (searchPartiallyFull)
					return FindPartiallyFull();
				else
					return FindPresent();
			}

			eInventorySlot FindEmpty()
			{
				for (int i = 0; i <= last - first; i++)
				{
					eInventorySlot slot = searchFromFirst ? (first + i) : (last - i);

					if (!m_items.ContainsKey(slot))
						return slot;
				}

				return eInventorySlot.Invalid;
			}

			eInventorySlot FindPartiallyFull()
			{
				for (int i = 0; i <= last - first; i++)
				{
					eInventorySlot slot = searchFromFirst ? (first + i) : (last - i);

					if (m_items.TryGetValue(slot, out DbInventoryItem otherItem))
					{
						if (otherItem.Count < otherItem.MaxCount && otherItem.Name.Equals(item.Name))
							return slot;
					}
				}

				// Return the first empty slot if we couldn't find any partially full one.
				return FindSlot(first, last, searchFromFirst, true, false, item);
			}

			eInventorySlot FindPresent()
			{
				for (int i = 0; i <= last - first; i++)
				{
					eInventorySlot slot = searchFromFirst ? first + i : last - i;

					if (m_items.ContainsKey(slot))
						return slot;
				}

				return eInventorySlot.Invalid;
			}
		}

		#endregion

		#region Find Item

		/// <summary>
		/// Get all the items in the specified range
		/// </summary>
		/// <param name="minSlot">Slot Position where begin the search</param>
		/// <param name="maxSlot">Slot Position where stop the search</param>
		/// <returns>all items found</returns>
		public virtual List<DbInventoryItem> GetItemRange(eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			minSlot = GetValidInventorySlot(minSlot);
			maxSlot = GetValidInventorySlot(maxSlot);
			if (minSlot == eInventorySlot.Invalid || maxSlot == eInventorySlot.Invalid)
				return null;

			// If lower slot is greater than upper slot, flip the values.
			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			var items = new List<DbInventoryItem>();

			lock (Lock)
			{
				DbInventoryItem item;

				for (eInventorySlot i = minSlot; i <= maxSlot; i++)
				{
					if (m_items.TryGetValue(i, out item))
					{
						items.Add(item);
					}
				}
			}

			return items;
		}

		/// <summary>Sum matching stack counts without allocating an inventory snapshot.</summary>
		/// <remarks>The predicate runs under the inventory lock and must not modify inventory.</remarks>
		internal int CountItems<TState>(eInventorySlot minSlot, eInventorySlot maxSlot, TState state,
			Func<DbInventoryItem, TState, bool> matches)
		{
			minSlot = GetValidInventorySlot(minSlot);
			maxSlot = GetValidInventorySlot(maxSlot);
			if (minSlot == eInventorySlot.Invalid || maxSlot == eInventorySlot.Invalid)
				return 0;
			if (minSlot > maxSlot)
				(minSlot, maxSlot) = (maxSlot, minSlot);

			int count = 0;
			lock (Lock)
			{
				for (eInventorySlot slot = minSlot; slot <= maxSlot; slot++)
					if (m_items.TryGetValue(slot, out DbInventoryItem item) && matches(item, state))
						count += item.Count;
			}
			return count;
		}

		/// <summary>
		/// Searches for the first occurrence of an item with given
		/// ID between specified slots
		/// </summary>
		/// <param name="uniqueID">item ID</param>
		/// <param name="minSlot">fist slot for search</param>
		/// <param name="maxSlot">last slot for search</param>
		/// <returns>found item or null</returns>
		public DbInventoryItem GetFirstItemByID(string uniqueID, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			minSlot = GetValidInventorySlot(minSlot);
			maxSlot = GetValidInventorySlot(maxSlot);
			if (minSlot == eInventorySlot.Invalid || maxSlot == eInventorySlot.Invalid)
				return null;

			// If lower slot is greater than upper slot, flip the values.
			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			lock (Lock)
			{
				DbInventoryItem item;

				for (eInventorySlot i = minSlot; i <= maxSlot; i++)
				{
					if (m_items.TryGetValue(i, out item))
					{
						if (item.Id_nb == uniqueID)
							return item;
					}
				}
			}

			return null;
		}

		/// <summary>
		/// Searches for the first occurrence of an item with given
		/// objecttype between specified slots
		/// </summary>
		/// <param name="objectType">object Type</param>
		/// <param name="minSlot">fist slot for search</param>
		/// <param name="maxSlot">last slot for search</param>
		/// <returns>found item or null</returns>
		public DbInventoryItem GetFirstItemByObjectType(int objectType, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			minSlot = GetValidInventorySlot(minSlot);
			maxSlot = GetValidInventorySlot(maxSlot);
			if (minSlot == eInventorySlot.Invalid || maxSlot == eInventorySlot.Invalid)
				return null;

			// If lower slot is greater than upper slot, flip the values.
			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			lock (Lock)
			{
				DbInventoryItem item;

				for (eInventorySlot i = minSlot; i <= maxSlot; i++)
				{
					if (m_items.TryGetValue(i, out item))
					{
						if (item.Object_Type == objectType)
							return item;
					}
				}
			}

			return null;
		}

		/// <summary>
		/// Searches for the first occurrence of an item with given
		/// name between specified slots
		/// </summary>
		/// <param name="name">name</param>
		/// <param name="minSlot">fist slot for search</param>
		/// <param name="maxSlot">last slot for search</param>
		/// <returns>found item or null</returns>
		public DbInventoryItem GetFirstItemByName(string name, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			minSlot = GetValidInventorySlot(minSlot);
			maxSlot = GetValidInventorySlot(maxSlot);
			if (minSlot == eInventorySlot.Invalid || maxSlot == eInventorySlot.Invalid)
				return null;

			// If lower slot is greater than upper slot, flip the values.
			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			lock (Lock)
			{
				DbInventoryItem item;

				for (eInventorySlot i = minSlot; i <= maxSlot; i++)
				{
					if (m_items.TryGetValue(i, out item))
					{
						if (item.Name == name)
							return item;
					}
				}
			}

			return null;
		}

		#endregion

		#region Add/Remove/Move/Get

		/// <summary>
		/// Adds an item to the inventory and DB
		/// </summary>
		/// <param name="slot"></param>
		/// <param name="item"></param>
		/// <returns>The eInventorySlot where the item has been added</returns>
		public virtual bool AddItem(eInventorySlot slot, DbInventoryItem item)
		{
			if (item == null)
				return false;

			lock (Lock)
			{
				slot = GetValidInventorySlot(slot);
				if (slot == eInventorySlot.Invalid) return false;

				if (m_items.ContainsKey(slot))
				{
					if (Log.IsErrorEnabled)
						Log.Error($"Inventory.AddItem -> Destination slot is not empty ({slot}) - {item.Id_nb}\n\n{Environment.StackTrace}");

					return false;
				}

				m_items.Add(slot, item);

				item.SlotPosition = (int)slot;

				if (item.OwnerID != null)
				{
					item.OwnerID = null; // owner ID for NPC
				}

				if (!m_changedSlots.Contains(slot))
					m_changedSlots.Add(slot);

				if (m_changesCounter <= 0)
					UpdateChangedSlots();

				return true;
			}
		}

		public virtual bool AddItemWithoutDbAddition(eInventorySlot slot, DbInventoryItem item)
		{
			return false;
		}

		/// <summary>
		/// Removes all items from the inventory
		/// </summary>
		public virtual void ClearInventory()
		{
			var tempList = new List<DbInventoryItem>(m_items.Count);
			foreach (var entry in m_items)
			{
				tempList.Add(entry.Value);
			}

			foreach (DbInventoryItem item in tempList)
			{
				RemoveItem(item);
			}
		}

		/// <summary>
		/// Removes an item from the inventory
		/// </summary>
		/// <param name="item">the item to remove</param>
		/// <returns>true if successfull</returns>
		public virtual bool RemoveItem(DbInventoryItem item)
		{
			lock (Lock)
			{
				if (item == null)
					return false;

				var slot = (eInventorySlot) item.SlotPosition;

				if (m_items.Remove(slot))
				{
					if (!m_changedSlots.Contains(slot))
						m_changedSlots.Add(slot);

					item.OwnerID = null;

					if (m_changesCounter <= 0)
						UpdateChangedSlots();

					return true;
				}
			}

			return false;
		}

		public virtual bool RemoveItemWithoutDbDeletion(DbInventoryItem item)
		{
			return false;
		}

		/// <summary>
		/// Adds count of items to the inventory item
		/// </summary>
		/// <param name="item"></param>
		/// <param name="count"></param>
		/// <returns></returns>
		public virtual bool AddCountToStack(DbInventoryItem item, int count)
		{
			if (item == null)
				return false;

			if (count <= 0)
				return false;

			lock (Lock)
			{
				var slot = (eInventorySlot) item.SlotPosition;

				if (m_items.ContainsKey(slot))
				{
					if (item.Count + count > item.MaxCount) return false;

					item.Count += count;

					if (!m_changedSlots.Contains(slot))
						m_changedSlots.Add(slot);

					if (m_changesCounter <= 0)
						UpdateChangedSlots();

					return true;
				}

				return false;
			}
		}

		/// <summary>
		/// Removes count of items from the inventory item
		/// </summary>
		/// <param name="item">the item to remove</param>
		/// <param name="count">the count of items to be removed from the stack</param>
		/// <returns>true one item removed</returns>
		public virtual bool RemoveCountFromStack(DbInventoryItem item, int count)
		{
			if (item == null)
				return false;

			if (count <= 0)
				return false;

			lock (Lock)
			{
				var slot = (eInventorySlot) item.SlotPosition;

				if (m_items.ContainsKey(slot))
				{
					if (item.Count < count)
						return false;

					item.Count -= count;

					if (item.Count == 0)
					{
						item.AllowAdd = true;
						return RemoveItem(item);
					}

					if (!m_changedSlots.Contains(slot))
						m_changedSlots.Add(slot);

					if (m_changesCounter <= 0)
						UpdateChangedSlots();

					return true;
				}

				return false;
			}
		}

		/// <summary>
		/// Get the item to the inventory in the specified slot
		/// </summary>
		/// <param name="slot">SlotPosition</param>
		/// <returns>the item in the specified slot if the slot is valid and null if not</returns>
		public virtual DbInventoryItem GetItem(eInventorySlot slot)
		{
			slot = GetValidInventorySlot(slot);
			if (slot == eInventorySlot.Invalid)
				return null;

			lock (Lock)
			{
				DbInventoryItem item;
				m_items.TryGetValue(slot, out item);
				return item;
				//else
				//	return null;
			}
		}

		public virtual bool MoveItem(eInventorySlot fromSlot, eInventorySlot toSlot, int itemCount)
		{
			lock (Lock)
			{
				fromSlot = GetValidInventorySlot(fromSlot);
				toSlot = GetValidInventorySlot(toSlot);
				if (fromSlot == eInventorySlot.Invalid || toSlot == eInventorySlot.Invalid)
					return false;

				DbInventoryItem fromItem;
				DbInventoryItem toItem;

				m_items.TryGetValue(fromSlot, out fromItem);
				m_items.TryGetValue(toSlot, out toItem);

				if (!CombineItems(fromItem, toItem) && !StackItems(fromSlot, toSlot, itemCount))
					SwapItems(fromSlot, toSlot);

				if (!m_changedSlots.Contains(fromSlot))
					m_changedSlots.Add(fromSlot);

				if (!m_changedSlots.Contains(toSlot))
					m_changedSlots.Add(toSlot);

				if (m_changesCounter <= 0)
					UpdateChangedSlots();

				return true;
			}
		}

		public virtual bool CheckItemsBeforeMovingFromOrToExternalInventory(DbInventoryItem fromItem, DbInventoryItem toItem, eInventorySlot externalSlot, eInventorySlot playerInventorySlot, int itemCount)
		{
			return true;
		}

		public virtual void OnItemMove(DbInventoryItem fromItem, DbInventoryItem toItem, eInventorySlot fromSlot, eInventorySlot toSlot) { }

		/// <summary>
		/// Get the list of all visible items
		/// </summary>
		public virtual List<DbInventoryItem> VisibleItems
		{
			get
			{
				List<DbInventoryItem> items = new(VisibleSlots.Count);

				lock (Lock)
				{
					foreach (eInventorySlot slot in VisibleSlots)
					{
						if (m_items.TryGetValue(slot, out DbInventoryItem item))
							items.Add(item);
					}
				}

				return items;
			}
		}

		/// <summary>
		/// Get the list of all equipped items
		/// </summary>
		public virtual List<DbInventoryItem> EquippedItems
		{
			get
			{
				List<DbInventoryItem> items = new(EquipmentSlots.Count);

				lock (Lock)
				{
					foreach (eInventorySlot slot in EquipmentSlots)
					{
						if (m_items.TryGetValue(slot, out DbInventoryItem item))
							items.Add(item);
					}
				}

				return items;
			}
		}

		/// <summary>
		/// Get the list of all items in the inventory
		/// </summary>
		public virtual List<DbInventoryItem> AllItems
		{
			get
			{
				lock (Lock)
				{
					return [.. m_items.Values];
				}
			}
		}

		#endregion

		#region AddTemplate/RemoveTemplate

		/// <summary>
		/// Adds needed amount of items to inventory if there
		/// is enough space else nothing is done
		/// </summary>
		/// <param name="sourceItem">The source inventory item</param>
		/// <param name="count">The count of items to add</param>
		/// <param name="minSlot">The first slot</param>
		/// <param name="maxSlot">The last slot</param>
		/// <returns>True if all items were added</returns>
		public virtual bool AddTemplate(DbInventoryItem sourceItem, int count, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			// Make sure template isn't null.
			if (sourceItem == null)
				return false;

			// Make sure we have a positive item count.
			if (count <= 0)
				return false;

			// If lower slot is greater than upper slot, flip the values.
			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			// Make sure lower slot is within inventory bounds.
			if (minSlot < eInventorySlot.Min_Inv)
				return false;

			// Make sure upper slot is within inventory bounds.
			if (maxSlot > eInventorySlot.Max_Inv)
				return false;

			lock (Lock)
			{
				var changedSlots = new Dictionary<eInventorySlot, int>(); // value: <0 = new item count; >0 = add to old
				bool fits = false;
				int itemcount = count;
				eInventorySlot i = minSlot;

				// Find open slots/existing stacks to fit in these items.
				do
				{
					// Get the current slot, make sure it's valid.
					eInventorySlot curSlot = GetValidInventorySlot(i);
					if (curSlot == eInventorySlot.Invalid)
						continue;

					DbInventoryItem curItem;

					// Make sure slot isn't empty.
					if (!m_items.TryGetValue(curSlot, out curItem))
						continue;

					// If slot isn't of the same type as our template, we can't stack, so skip.
					if (curItem.Id_nb != sourceItem.Id_nb)
						continue;

					// Can't add to an already maxed-out stack.
					if (curItem.Count >= curItem.MaxCount)
						continue;

					// Get the number of free spaces left in the given stack.
					int countFree = curItem.MaxCount - curItem.Count;

					// See if we can fit all our items in the given stack.  If not, fit what we can.
					int countAdd = count;
					if (countAdd > countFree)
						countAdd = countFree;

					// Set the number of items to add to the stack at the given slot. (positive value indicates we're adding to a stack, not to an empty slot.)
					changedSlots[curSlot] = countAdd;

					// Reduce the overall count of items we need to fit.
					count -= countAdd;

					// If we've fit everything in existing stacks, we're done trying to find matches.
					if (count == 0)
					{
						fits = true;
						break;
					}

					// Exceptional error, count should never be negative.
					if (count < 0)
					{
						throw new Exception("Count is less than zero while filling gaps, should never happen!");
					}
				} while (++i <= maxSlot);

				if (!fits)
				{
					// We couldn't manage to find existing stacks, or enough existing stacks, to add our items to.
					// We now need to find totally open slots to put our items in.
					for (i = minSlot; i <= maxSlot; i++)
					{
						// Get the current slot, make sure it's valid.
						eInventorySlot curSlot = GetValidInventorySlot(i);
						if (curSlot == eInventorySlot.Invalid)
							continue;

						// Skip any slots we already found as being occupied.
						if (changedSlots.ContainsKey(curSlot))
							continue;

						// Skip any slots that are already in use.
						if (m_items.ContainsKey(curSlot))
							continue;

						// If the max stack count is less than remaining items to add, we can only add the max
						// stack count and must find remaining slots to allocate the rest of the items to.
						int countAdd = count;
						if (countAdd > sourceItem.MaxCount)
							countAdd = sourceItem.MaxCount;

						// Set the number of items to add to the given slot. (negative amount indicates we're adding a new item, not stacking)
						changedSlots[curSlot] = -countAdd;

						// Reduce the overall count of items we need to fit.
						count -= countAdd;

						// If we've fit everything in existing stacks and open slots, we're done trying to find matches.
						if (count == 0)
						{
							fits = true;
							break;
						}

						// Exceptional error, count should never be negative.
						if (count < 0)
						{
							throw new Exception("Count is less than zero while adding new items, should never happen!");
						}
					}
				}

				// If we still weren't able to fit all the items, then this is a failed add.
				if (!fits)
					return false;

				// Add new items
				BeginChanges();

				try
				{
					foreach (var slot in changedSlots)
					{
						DbInventoryItem item;
						eInventorySlot itemSlot = slot.Key;
						int itemCount = slot.Value;

						if (itemCount > 0) // existing item should be changed
						{
							if (m_items.TryGetValue(itemSlot, out item))
							{
								AddCountToStack(item, itemCount);
							}
						}
						else if (itemCount < 0) // new item should be added
						{
							if (sourceItem.Template is DbItemUnique)
							{
								item = GameInventoryItem.Create(sourceItem);
							}
							else
							{
								item = GameInventoryItem.Create(sourceItem.Template);
							}

							item.Count = -itemCount;
							AddItem(itemSlot, item);
						}
					}
				}
				finally
				{
					CommitChanges();
				}

				return true;
			}
		}

		/// <summary>
		/// Removes needed amount of items from inventory if
		/// enough amount of items are in inventory
		/// </summary>
		/// <param name="templateID">The DbItemTemplate ID</param>
		/// <param name="count">The count of items to add</param>
		/// <param name="minSlot">The first slot</param>
		/// <param name="maxSlot">The last slot</param>
		/// <returns>True if all items were added</returns>
		public virtual bool RemoveTemplate(string templateID, int count, eInventorySlot minSlot, eInventorySlot maxSlot)
		{
			if (templateID == null)
				return false;

			if (count <= 0)
				return false;

			if (minSlot > maxSlot)
			{
				eInventorySlot tmp = minSlot;
				minSlot = maxSlot;
				maxSlot = tmp;
			}

			if (minSlot < eInventorySlot.Min_Inv) return false;
			if (maxSlot > eInventorySlot.Max_Inv) return false;

			lock (Lock)
			{
				var changedSlots = new Dictionary<DbInventoryItem, int>();
				// value: null = remove item completely; >0 = remove count from stack
				bool remove = false;

				for (eInventorySlot slot = minSlot; slot <= maxSlot; slot++)
				{
					DbInventoryItem item;

					if (!m_items.TryGetValue(slot, out item))
						continue;

					if (item.Id_nb != templateID)
						continue;

					if (count >= item.Count)
					{
						count -= item.Count;
						changedSlots.Add(item, -1); // remove completely
					}
					else
					{
						changedSlots.Add(item, count); // remove count
						count = 0;
					}

					if (count == 0)
					{
						remove = true;
						break;
					}
					else if (count < 0)
					{
						throw new Exception("Count less than zero while removing template.");
					}
				}

				if (!remove)
					return false;


				BeginChanges();

				try
				{
					foreach (var de in changedSlots)
					{
						DbInventoryItem item = de.Key;

						if (de.Value == -1)
						{
							if (!RemoveItem(item))
							{
								CommitChanges();
								throw new Exception("Error removing item.");
							}
						}
						else if (!RemoveCountFromStack(item, de.Value))
						{
							CommitChanges();
							throw new Exception("Error removing count from stack.");
						}
					}
				}
				finally
				{
					CommitChanges();
				}

				return true;
			}
		}

		#endregion

		#region Combine/Exchange/Stack Items

		/// <summary>
		/// Combine 2 items together if possible
		/// </summary>
		/// <param name="fromItem">First Item</param>
		/// <param name="toItem">Second Item</param>
		/// <returns>true if items combined successfully</returns>
		protected virtual bool CombineItems(DbInventoryItem fromItem, DbInventoryItem toItem)
		{
			return false;
		}

		/// <summary>
		/// Stack an item with another one
		/// </summary>
		/// <param name="fromSlot">First SlotPosition</param>
		/// <param name="toSlot">Second SlotPosition</param>
		/// <param name="itemCount">How many items to move</param>
		/// <returns>true if items stacked successfully</returns>
		protected virtual bool StackItems(eInventorySlot fromSlot, eInventorySlot toSlot, int itemCount)
		{
			return false;
		}

		/// <summary>
		/// Exchange one item position with another one
		/// </summary>
		/// <param name="fromSlot">First SlotPosition</param>
		/// <param name="toSlot">Second SlotPosition</param>
		/// <returns>true if items exchanged successfully</returns>
		protected virtual bool SwapItems(eInventorySlot fromSlot, eInventorySlot toSlot)
		{
			DbInventoryItem newFromItem;
			DbInventoryItem newToItem;

			m_items.TryGetValue(fromSlot, out newToItem);
			m_items.TryGetValue(toSlot, out newFromItem);

            // Make sure one of the slots has an item, otherwise there is nothing to exchange.
            if (CanSwapItems(newFromItem, newToItem) == false)
                return false;

			// Swap the items.
			m_items[fromSlot] = newFromItem;
			m_items[toSlot] = newToItem;

			// If 'toSlot' wasn't empty, adjust the slot position for the item now in 'fromSlot', otherwise clear the new slot.
			if (newFromItem != null)
			{
				newFromItem.SlotPosition = (int) fromSlot;
			}
			else
			{
				m_items.Remove(fromSlot);
			}

			// If 'fromSlot' wasn't empty, adjust the slot position for the item now in 'toSlot', otherwise clear the new slot.
			if (newToItem != null)
			{
				newToItem.SlotPosition = (int) toSlot;
			}
			else
			{
				m_items.Remove(toSlot);
			}

			return true;
		}

        protected bool CanSwapItems(DbInventoryItem newFromItem, DbInventoryItem newToItem)
        {
            return newFromItem != null || newToItem != null;
        }

		#endregion Combine/Exchange/Stack Items

		#region Encumberance

		public virtual int InventoryWeight => 0;

		public virtual bool UpdateInventoryWeight()
		{
			return false;
		}

		#endregion

		#region BeginChanges/CommitChanges/UpdateSlots

		/// <summary>
		/// Increments changes counter
		/// </summary>
		public void BeginChanges()
		{
			Interlocked.Increment(ref m_changesCounter);
		}

		/// <summary>
		/// Commits changes if all started changes are finished
		/// </summary>
		public virtual void CommitChanges()
		{
			int changes = Interlocked.Decrement(ref m_changesCounter);

			if (changes < 0)
			{
				if (Log.IsErrorEnabled)
					Log.Error($"Inventory changes counter is below zero (forgot to use BeginChanges?)!{Environment.NewLine}{Environment.StackTrace}");

				Interlocked.Exchange(ref m_changesCounter, 0);
			}

			if (changes <= 0 && m_changedSlots.Count > 0)
				UpdateChangedSlots();
		}

		/// <summary>
		/// Registers a slot as changed without going through the add/remove/move API.
		/// <para>
		/// Only the inventory API records changed slots, so code that edits an item's fields in place
		/// (spellcraft imbues, reforges, enhancements) would otherwise never flush that slot to the client.
		/// Call this after such an edit; inside a BeginChanges block the slot joins the batch, outside one it
		/// flushes immediately, exactly like a normal mutation.
		/// </para>
		/// </summary>
		public virtual void MarkSlotChanged(eInventorySlot slot)
		{
			lock (Lock)
			{
				if (!m_changedSlots.Contains(slot))
					m_changedSlots.Add(slot);

				if (m_changesCounter <= 0)
					UpdateChangedSlots();
			}
		}

		public void MarkSlotChanged(DbInventoryItem item)
		{
			if (item == null)
				return;

			MarkSlotChanged((eInventorySlot) item.SlotPosition);
		}

		/// <summary>
		/// Updates changed slots, inventory is already locked
		/// </summary>
		protected virtual void UpdateChangedSlots()
		{
			lock (Lock)
				m_changedSlots.Clear();
		}

        public virtual DbInventoryItem GetVisualItem(eInventorySlot updatedSlot)
        {
			return GetItem(updatedSlot);
        }

        #endregion

        //Defines all the slots that hold equipment
    }
}
