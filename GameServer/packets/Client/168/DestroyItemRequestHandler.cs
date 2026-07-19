using DOL.Database;
using DOL.GS.Services;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.DestroyItemRequest, "Handles destroy item requests from client", eClientStatus.PlayerInGame)]
	public class DestroyItemRequestHandler : PacketHandler
	{
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			packet.Skip(4);
			int slot = packet.ReadShort();
			DbInventoryItem item = client.Player.Inventory.GetItem((eInventorySlot)slot);
			DestroyItem(client.Player, item);
		}

		/// <summary>
		/// Runs the item destruction a player performs from the inventory: rejects indestructible, relic and
		/// equipped items, then removes the item, logs the action and marks it deleted. Returns true if destroyed.
		/// </summary>
		public static bool DestroyItem(GamePlayer player, DbInventoryItem item)
		{
			if (item == null)
				return false;

			if (ItemLock.IsBlocked(player, item, "destroyed"))
				return false;

			if (item.IsIndestructible)
			{
				player.Out.SendMessage($"You can't destroy {item.GetName(0, false)}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			if (item.Id_nb == "ARelic")
			{
				player.Out.SendMessage("You cannot destroy a relic!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			if (player.Inventory.EquippedItems.Contains(item))
			{
				player.Out.SendMessage("You cannot destroy an equipped item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			int slot = item.SlotPosition;

			if (player.Inventory.RemoveItem(item))
			{
				player.Out.SendMessage($"You destroy the {item.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				InventoryLogging.LogInventoryAction(player, "(destroy)", eInventoryActionType.Other, item.Template, item.Count);
				if (AuditLogService.IsHighUtility(item))
				{
					AuditLogService.Record(player, AuditLogService.HighUtilityItemDestroyed, new
					{
						player = AuditLogService.SnapshotPlayer(player),
						item = AuditLogService.SnapshotItem(item),
						slot
					});
				}

				// Mark item as deleted in database
				QualityAssessmentService.MarkItemAsDeleted(item);
				return true;
			}

			return false;
		}
	}
}
