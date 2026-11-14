using System;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&siegeaward",
		ePrivLevel.Player,
		"Shows your siege participation rewards and the realm's keep ownership bonus",
		"/siegeaward - list your open siege awards",
		"/siegeaward bonus - show your realm's contribution bonus from keep ownership")]
	public class SiegeAwardCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			GamePlayer player = client.Player;

			if (args.Length > 1 && args[1].Equals("bonus", StringComparison.OrdinalIgnoreCase))
			{
				RealmOwnershipBonus.Result bonus = RealmOwnershipBonus.Calculate(player.Realm);
				Send(player, $"Keep ownership contribution bonus: +{bonus.Percent}%");

				foreach (string line in bonus.Breakdown)
					Send(player, "  " + line);

				return;
			}

			if (SiegeAwardService.TryGetParticipation(player.ObjectId, out SiegeAwardService.ActiveSiege siege, out int points))
			{
				bool qualified = points >= SiegeAwardService.QualifyingPoints;
				Send(player, $"Siege of {siege.KeepName}: {points}/{SiegeAwardService.QualifyingPoints} participation points{(qualified ? " (qualified)" : "")}.");
			}

			var awards = SiegeAwardService.GetOpenAwards(player.ObjectId);

			if (awards.Count == 0)
			{
				Send(player, "You have no open siege awards.");
				return;
			}

			foreach (DbSiegeAward award in awards)
			{
				string keep = GameServer.KeepManager.GetKeepByID(award.KeepID)?.Name ?? $"keep {award.KeepID}";
				string kind = award.Kind == 0 ? "siege" : "upgrade";
				string state = ((SiegeAwardState)award.State).ToString();
				string next = award.State == (int)SiegeAwardState.Active ? $", next in {Math.Max(0, (int)(award.NextPayAt - DateTime.UtcNow).TotalMinutes)} min" : "";
				Send(player, $"{keep} ({kind}): {award.Earned}/{award.Total} RP, {award.InstallmentsPaid}/{SiegeAwardService.Installments} paid, {state}{next} [{SiegeAwardService.DescribeBonus(award)}]");
			}
		}

		private static void Send(GamePlayer player, string message)
		{
			player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}
