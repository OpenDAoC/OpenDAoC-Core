using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&gmkeep",
		ePrivLevel.GM,
		"GM keep commands",
		"/gmkeep addsupplies <amount> - Add supplies to nearest keep")]
	public class GMKeepCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			GamePlayer player = client.Player;

			if (args.Length < 2)
			{
				DisplaySyntax(client);
				return;
			}

			string subcommand = args[1].ToLower();

			switch (subcommand)
			{
				case "addsupplies":
					AddKeepSupplies(player, args);
					break;

				default:
					DisplaySyntax(client);
					break;
			}
		}

		private void AddKeepSupplies(GamePlayer player, string[] args)
		{
			if (args.Length < 3)
			{
				player.Out.SendMessage("Usage: /gmkeep addsupplies <amount>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!int.TryParse(args[2], out int amount))
			{
				player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, 50000);

			if (keep == null)
			{
				player.Out.SendMessage("No keeps nearby.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			KeepSupplyStorage.AddSupplies(keep, amount);

			int current = KeepSupplyStorage.GetSupplies(keep);
			int max = KeepSupplyStorage.GetCapacity(keep);

			player.Out.SendMessage($"Added {amount} supplies to {keep.Name}. New total: {current}/{max}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}