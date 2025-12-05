using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&camp",
		ePrivLevel.Player,
		"Supply camp commands",
		"/camp status - Show nearby camp status",
		"/camp withdraw <amount> - Withdraw supplies",
		"/camp guard <slot> - Unlock guard slot (1-3)")]
	public class CampCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "camp"))
				return;

			GamePlayer player = client.Player;

			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			string subcommand = args[1].ToLower();

			switch (subcommand)
			{
				case "status":
					ShowCampStatus(player);
					break;

				case "withdraw":
					HandleWithdraw(player, args);
					break;

				case "guard":
					HandleGuardSlot(player, args);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

		private void ShowCampStatus(GamePlayer player)
		{
			var camp = SupplyCampService.Instance.GetNearestCamp(
				player.X, player.Y, player.CurrentRegionID
			);

			if (camp == null)
			{
				player.Out.SendMessage("No supply camps nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			player.Out.SendMessage($"Supply Camp: {camp.CampName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Realm: {camp.Realm}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Guards: {camp.Guards.Count}/3", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Available Supplies: {camp.CurrentSupplies}/{camp.SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			player.Out.SendMessage("Guard Slots:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			for (int i = 0; i < camp.GuardSlots.Length; i++)
			{
				string status = camp.GuardSlots[i] == 1 ? "Unlocked" : "Empty";
				player.Out.SendMessage($"  Slot {i + 1}: {status}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void HandleWithdraw(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /camp withdraw <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int amount) || amount <= 0)
			{
				player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetNearestCamp(
				player.X, player.Y, player.CurrentRegionID, player.Realm
			);

			if (camp == null)
			{
				player.Out.SendMessage("No friendly supply camps nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!player.IsWithinRadius(camp, camp.CaptureRadius))
			{
				player.Out.SendMessage("You are too far from the camp.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			camp.WithdrawSupplies(player, amount);
		}

		private void HandleGuardSlot(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /camp guard <slot>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int slot) || slot < 1 || slot > 3)
			{
				player.Out.SendMessage("Slot must be 1, 2, or 3.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var camp = SupplyCampService.Instance.GetNearestCamp(
				player.X, player.Y, player.CurrentRegionID, player.Realm
			);

			if (camp == null)
			{
				player.Out.SendMessage("No friendly supply camps nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!player.IsWithinRadius(camp, camp.CaptureRadius))
			{
				player.Out.SendMessage("You are too far from the camp.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int slotIndex = slot - 1;
			int cost = camp.GetGuardSlotCost(slotIndex);
			camp.UnlockGuardSlot(player, slotIndex, cost);
		}
	}
}