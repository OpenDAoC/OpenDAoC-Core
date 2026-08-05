using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using System.Linq;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&supply",
		ePrivLevel.Player,
		"Manage supplies at keeps and camps",
		"/supply - Show command options",
		"/supply info - Show your current supplies",
		"/supply keeps - Show all friendly keep supply status",
		"/supply camp - Show nearby camp status",
		"/supply deposit <amount> - Deposit supplies at nearby keep",
		"/supply withdraw <amount> - Withdraw supplies from nearby keep or camp",
		"/supply upgrade - Upgrade nearby keep using supplies",
		"/supply guard <slot> - Unlock guard slot at nearby camp (1-3)")]
	public class SupplyCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "supply"))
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
				case "info":
					ShowPlayerSupplies(player);
					break;

				case "keeps":
					ShowKeepSupplies(player);
					break;

				case "camp":
					ShowCampStatus(player);
					break;

				case "deposit":
					HandleDeposit(player, args);
					break;

				case "withdraw":
					HandleWithdraw(player, args);
					break;

				case "upgrade":
					HandleUpgrade(player);
					break;

				case "guard":
					HandleGuardSlot(player, args);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

		#region Player Supplies

		private void ShowPlayerSupplies(GamePlayer player)
		{
			int current = SupplyCurrency.GetPlayerSupplies(player);
			int capacity = SupplyCurrency.GetPlayerCapacity(player);
			player.Out.SendMessage($"You are carrying {current}/{capacity} supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		#endregion

		#region Keep Commands

		private void ShowKeepSupplies(GamePlayer player)
		{
			var keeps = GameServer.KeepManager.GetAllKeeps()
				.Where(k => k.Realm == player.Realm && k.Region == player.CurrentRegionID)
				.OrderBy(k => k.Name)
				.ToList();

			if (keeps.Count == 0)
			{
				player.Out.SendMessage("No friendly keeps found in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int friendlyCamps = SupplyCampService.Instance.GetCampsByRegion(player.CurrentRegionID)
				.Count(c => c.Realm == player.Realm);

			var output = new System.Collections.Generic.List<string>();
			output.Add("Keep Supply Status");
			output.Add("==================");
			output.Add("");
			output.Add($"Supply camps your realm holds in this frontier: {friendlyCamps}");
			output.Add(friendlyCamps > 0
				? $"Each keep below passively generates {friendlyCamps} supplies per tick."
				: "Keeps here generate no supplies passively - your realm holds no supply camps in this frontier. Capture camps here, or haul supplies in by hand.");
			output.Add("");

			foreach (var keep in keeps)
			{
				int current = KeepSupplyStorage.GetSupplies(keep);
				int max = KeepSupplyStorage.GetCapacity(keep);
				int percent = max > 0 ? (current * 100) / max : 0;

				string status = percent >= 75 ? "High" : percent >= 50 ? "Med" : percent >= 25 ? "Low" : "Critical";

				output.Add($"{keep.Name}:");
				output.Add($"  Supplies: {current}/{max} ({percent}%)");
				output.Add($"  Status: {status}");
				output.Add("");
			}

			player.Out.SendCustomTextWindow("Keep Supplies", output);
		}

		private void HandleDeposit(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply deposit <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int amount) || amount <= 0)
			{
				player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 3000);
			if (keep == null || keep.Realm != player.Realm)
			{
				player.Out.SendMessage("No friendly keep nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!SupplyCurrency.HasEnoughSupplies(player, amount))
			{
				player.Out.SendMessage("You don't have enough supplies!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int keepCapacity = KeepSupplyStorage.GetCapacity(keep);
			int keepCurrent = KeepSupplyStorage.GetSupplies(keep);
			int keepSpace = keepCapacity - keepCurrent;

			if (keepSpace <= 0)
			{
				player.Out.SendMessage("The keep supply storage is full!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int toDeposit = System.Math.Min(amount, keepSpace);

			SupplyCurrency.RemoveSupplies(player, toDeposit);
			KeepSupplyStorage.AddSupplies(keep, toDeposit);

			// Only award contribution for supplies the player actually brought in.
			if (player is BTPlayer btPlayer && btPlayer.FrontierParticipant.RecordKeepSupplyDeposit(toDeposit) > 0)
				FrontierParticipationService.PlayerSuppliesKeep(btPlayer);

			player.Out.SendMessage($"You deposited {toDeposit} supplies to {keep.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void HandleUpgrade(GamePlayer player)
		{
			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 3000);
			if (keep == null || keep.Realm != player.Realm)
			{
				player.Out.SendMessage("No friendly keep nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (keep.Guild == null)
			{
				player.Out.SendMessage("This keep is not claimed by a guild.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (player.Guild != keep.Guild)
			{
				player.Out.SendMessage("Your guild does not own this keep.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!player.Guild.HasRank(player, Guild.eRank.Upgrade))
			{
				player.Out.SendMessage("You do not have permission to upgrade keeps for your guild.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (keep.Level >= ServerProperties.Properties.MAX_KEEP_LEVEL)
			{
				player.Out.SendMessage("This keep is already at maximum level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int supplyCost = AbstractGameKeep.GetUpgradeSupplyCost(keep.Level);
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);

			if (keepSupplies < supplyCost)
			{
				player.Out.SendMessage($"Keep upgrade requires {supplyCost} supplies. Keep has {keepSupplies} supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			KeepSupplyStorage.RemoveSupplies(keep, supplyCost);
			keep.ChangeLevel((byte)(keep.Level + 1));

			player.Out.SendMessage($"You upgraded {keep.Name} to level {keep.Level} using {supplyCost} supplies!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Guild.SendMessageToGuildMembers($"{player.Name} upgraded {keep.Name} to level {keep.Level}!", eChatType.CT_Guild, eChatLoc.CL_ChatWindow);
		}

		#endregion

		#region Camp Commands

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
			player.Out.SendMessage($"Realm: {GlobalConstants.RealmToName(camp.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Guards: {camp.Guards.Count}/3", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Available Supplies: {camp.CurrentSupplies}/{camp.SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			// Show capture cooldown if active
			int cooldownRemaining = camp.GetCaptureCooldownRemaining();
			if (cooldownRemaining > 0)
			{
				int minutes = cooldownRemaining / 60;
				int seconds = cooldownRemaining % 60;
				string timeStr = minutes > 0 ? $"{minutes}m {seconds}s" : $"{seconds}s";
				player.Out.SendMessage($"Capture Immunity: {timeStr} remaining", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			player.Out.SendMessage("Guard Slots:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			for (int i = 0; i < camp.GuardSlots.Length; i++)
			{
				string status = camp.GuardSlots[i] == 1 ? "Unlocked" : "Empty";
				player.Out.SendMessage($"  Slot {i + 1}: {status}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private void HandleGuardSlot(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply guard <slot>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

		#endregion

		#region Smart Withdraw (Keep or Camp)

		private void HandleWithdraw(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /supply withdraw <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int amount) || amount <= 0)
			{
				player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Check for nearby keep first
			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 3000);
			if (keep != null && keep.Realm == player.Realm)
			{
				WithdrawFromKeep(player, keep, amount);
				return;
			}

			// Check for nearby camp
			var camp = SupplyCampService.Instance.GetNearestCamp(
				player.X, player.Y, player.CurrentRegionID, player.Realm
			);

			if (camp != null && player.IsWithinRadius(camp, camp.CaptureRadius))
			{
				camp.WithdrawSupplies(player, amount);
				return;
			}

			player.Out.SendMessage("No friendly keep or supply camp nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void WithdrawFromKeep(GamePlayer player, AbstractGameKeep keep, int amount)
		{
			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			if (keepSupplies < amount)
			{
				player.Out.SendMessage($"The keep only has {keepSupplies} supplies available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);
			int playerCurrent = SupplyCurrency.GetPlayerSupplies(player);
			int playerSpace = playerCapacity - playerCurrent;

			if (playerSpace <= 0)
			{
				player.Out.SendMessage("You are already at maximum supply capacity!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int toWithdraw = System.Math.Min(amount, System.Math.Min(keepSupplies, playerSpace));

			KeepSupplyStorage.RemoveSupplies(keep, toWithdraw);
			SupplyCurrency.AddSupplies(player, toWithdraw);

			if (player is BTPlayer btPlayer)
				btPlayer.FrontierParticipant.RecordKeepSupplyWithdrawal(toWithdraw);

			player.Out.SendMessage($"You withdrew {toWithdraw} supplies from {keep.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		#endregion
	}
}
