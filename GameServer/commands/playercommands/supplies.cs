using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using System.Linq;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&supplies",
		ePrivLevel.Player,
		"Shows your current supplies and capacity")]
	public class SuppliesCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "supplies"))
				return;

			GamePlayer player = client.Player;
			int current = SupplyCurrency.GetPlayerSupplies(player);
			int capacity = SupplyCurrency.GetPlayerCapacity(player);

			player.Out.SendMessage($"You are carrying {current}/{capacity} supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}

	[CmdAttribute(
		"&keepsupplies",
		ePrivLevel.Player,
		"Shows all keeps and their supply status")]
	public class KeepSuppliesCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "keepsupplies"))
				return;

			GamePlayer player = client.Player;

			var keeps = GameServer.KeepManager.GetAllKeeps()
				.Where(k => k.Realm == player.Realm && k.Region == player.CurrentRegionID)
				.OrderBy(k => k.Name)
				.ToList();

			if (keeps.Count == 0)
			{
				player.Out.SendMessage("No keeps found in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			var output = new System.Collections.Generic.List<string>();
			output.Add("Keep Supply Status");
			output.Add("==================");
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
	}
}