using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&keepsupply",
		ePrivLevel.Player,
		"Deposit or withdraw supplies at keeps",
		"/keepsupply <deposit|withdraw> <amount>")]
	public class KeepSupplyCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			GamePlayer player = client.Player as GamePlayer;
			string subcommand = args[1].ToLower();

			switch (subcommand)
			{
				case "deposit":
					HandleDeposit(player, args);
					break;
				case "withdraw":
					HandleWithdraw(player, args);
					break;
				default:
					DisplaySyntax(client);
					break;
			}
		}

		private void HandleDeposit(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				DisplayMessage(player, "Usage: /keepsupply deposit <amount>");
				return;
			}

			if (!int.TryParse(args[2], out int amount) || amount <= 0)
			{
				DisplayMessage(player, "Invalid amount.");
				return;
			}

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepCloseToSpot(player.CurrentRegionID, player, 3000);
			if (keep == null || keep.Realm != player.Realm)
			{
				DisplayMessage(player, "No friendly keep nearby.");
				return;
			}

			if (!SupplyCurrency.HasEnoughSupplies(player, amount))
			{
				DisplayMessage(player, "You don't have enough supplies!");
				return;
			}

			int keepCapacity = KeepSupplyStorage.GetCapacity(keep);
			int keepCurrent = KeepSupplyStorage.GetSupplies(keep);
			int keepSpace = keepCapacity - keepCurrent;

			if (keepSpace <= 0)
			{
				DisplayMessage(player, "The keep supply storage is full!");
				return;
			}

			int toDeposit = System.Math.Min(amount, keepSpace);

			SupplyCurrency.RemoveSupplies(player, toDeposit);
			KeepSupplyStorage.AddSupplies(keep, toDeposit);

			DisplayMessage(player, $"You deposited {toDeposit} supplies to {keep.Name}.");
		}

		private void HandleWithdraw(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				DisplayMessage(player, "Usage: /keepsupply withdraw <amount>");
				return;
			}

			if (!int.TryParse(args[2], out int amount) || amount <= 0)
			{
				DisplayMessage(player, "Invalid amount.");
				return;
			}

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepCloseToSpot(player.CurrentRegionID, player, 3000);
			if (keep == null || keep.Realm != player.Realm)
			{
				DisplayMessage(player, "No friendly keep nearby.");
				return;
			}

			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			if (keepSupplies < amount)
			{
				DisplayMessage(player, $"The keep only has {keepSupplies} supplies available.");
				return;
			}

			int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);
			int playerCurrent = SupplyCurrency.GetPlayerSupplies(player);
			int playerSpace = playerCapacity - playerCurrent;

			if (playerSpace <= 0)
			{
				DisplayMessage(player, "You are already at maximum supply capacity!");
				return;
			}

			int toWithdraw = System.Math.Min(amount, System.Math.Min(keepSupplies, playerSpace));

			KeepSupplyStorage.RemoveSupplies(keep, toWithdraw);
			SupplyCurrency.AddSupplies(player, toWithdraw);

			DisplayMessage(player, $"You withdrew {toWithdraw} supplies from {keep.Name}.");
		}
	}
}
