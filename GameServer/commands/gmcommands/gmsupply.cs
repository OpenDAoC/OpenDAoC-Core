using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&gmsupply",
		ePrivLevel.GM,
		"Manage player supplies",
		"/gmsupply add <amount>",
		"/gmsupply set <amount>")]
	public class GMSupplyCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length < 3)
			{
				DisplaySyntax(client);
				return;
			}

			GamePlayer player = client.Player;
			string subcommand = args[1].ToLower();

			if (!int.TryParse(args[2], out int amount))
			{
				DisplayMessage(player, "Invalid amount.");
				return;
			}

			switch (subcommand)
			{
				case "add":
					SupplyCurrency.AddSupplies(player, amount);
					int current = SupplyCurrency.GetPlayerSupplies(player);
					int capacity = SupplyCurrency.GetPlayerCapacity(player);
					DisplayMessage(player, $"Added {amount} supplies. You now have {current}/{capacity} supplies.");
					break;

				case "set":
					SupplyCurrency.SetPlayerSupplies(player, amount);
					DisplayMessage(player, $"Set supplies to {amount}.");
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}
	}
}