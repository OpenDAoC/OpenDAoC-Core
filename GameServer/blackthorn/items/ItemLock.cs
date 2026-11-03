using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	/// <summary>
	/// Central guard and mutation helpers for player locked items. A locked item cannot be salvaged,
	/// sold, dropped, destroyed, traded, or placed into a consignment merchant or house vault.
	/// Players never see item ids, so every message refers to the inventory slot instead.
	/// </summary>
	public static class ItemLock
	{
		public static bool IsBlocked(GamePlayer player, DbInventoryItem item, string action, bool mute = false)
		{
			if (item == null)
				return false;

			if (QuestItemProtection.IsProtected(item))
			{
				QuestItemProtection.Mark(item);
				if (!mute && player != null)
					player.Out.SendMessage($"{item.GetName(0, true)} is a quest item and cannot be {action}.",
						eChatType.CT_Important, eChatLoc.CL_SystemWindow);

				return true;
			}

			if (!item.IsLocked)
				return false;

			if (!mute && player != null)
			{
				player.Out.SendMessage($"{item.GetName(0, true)} is locked and cannot be {action}. It is in slot {item.SlotPosition} - use /lockitem off {item.SlotPosition} to unlock it.",
					eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			return true;
		}

		/// <summary>
		/// Applies the lock state to an item the player owns and persists it. Returns false when the state
		/// was already the requested one, so callers can report a no-op.
		/// </summary>
		public static bool SetLocked(GamePlayer player, DbInventoryItem item, bool locked, bool notify = true)
		{
			if (item == null)
				return false;

			if (QuestItemProtection.IsProtected(item))
			{
				QuestItemProtection.Mark(item);
				if (!locked && notify && player != null)
					player.Out.SendMessage($"{item.GetName(0, true)} is a quest item and cannot be unlocked.",
						eChatType.CT_Important, eChatLoc.CL_SystemWindow);

				return false;
			}

			if (item.IsLocked == locked)
			{
				if (notify && player != null)
				{
					player.Out.SendMessage($"{item.GetName(0, true)} in slot {item.SlotPosition} is already {StateName(locked)}.",
						eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}

				return false;
			}

			item.IsLocked = locked;
			GameServer.Database.SaveObject(item);

			// The lock state is written straight onto the item, which the add/remove/move API never sees,
			// so the slot has to be flagged by hand for the client to get an update carrying the new state.
			player?.Inventory.MarkSlotChanged(item);

			if (notify && player != null)
			{
				player.Out.SendMessage($"{item.GetName(0, true)} in slot {item.SlotPosition} is now {StateName(locked)}.",
					eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			return true;
		}

		/// <summary>
		/// Locks or unlocks the item in the given inventory slot. Used by the /lockitem command.
		/// </summary>
		public static bool SetLockedBySlot(GamePlayer player, eInventorySlot slot, bool locked)
		{
			DbInventoryItem item = player?.Inventory.GetItem(slot);

			if (item == null)
			{
				player?.Out.SendMessage($"There is no item in slot {(int) slot}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				return false;
			}

			return SetLocked(player, item, locked);
		}

		/// <summary>
		/// Flips the lock state of the item with the given object id. Used by the launcher, which works with
		/// ids rather than slots. Returns the affected item so callers can report its slot back.
		/// </summary>
		public static DbInventoryItem ToggleLockedByObjectId(GamePlayer player, string objectId, bool notify = false)
		{
			DbInventoryItem item = FindOwnedItem(player, objectId);

			if (item == null)
				return null;

			SetLocked(player, item, !item.IsLocked, notify);
			return item;
		}

		/// <summary>
		/// Finds an item the player currently holds (backpack, equipment or vault) by its object id.
		/// </summary>
		public static DbInventoryItem FindOwnedItem(GamePlayer player, string objectId)
		{
			if (player == null || string.IsNullOrWhiteSpace(objectId))
				return null;

			List<DbInventoryItem> items = player.Inventory.AllItems;

			for (int i = 0; i < items.Count; i++)
			{
				DbInventoryItem item = items[i];

				if (item.ObjectId == objectId && item.OwnerID == player.InternalID)
					return item;
			}

			return null;
		}

		private static string StateName(bool locked)
		{
			return locked ? "locked" : "unlocked";
		}
	}
}
