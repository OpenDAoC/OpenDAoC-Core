using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&scoutreport",
		ePrivLevel.Player,
		"View intelligence from friendly scouting posts",
		"/scoutreport - Show intel from all friendly posts in your region")]
	public class ScoutReportCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "scoutreport"))
				return;

			GamePlayer player = client.Player;

			// Get intel from all friendly posts
			var reports = ScoutingPostService.Instance.GetIntelForPlayer(player);

			if (reports.Count == 0)
			{
				player.Out.SendMessage("No friendly scouting posts in this region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int totalSightings = reports.Sum(r => r.Sightings.Count);
			int observerGroupSize = player.Group?.MemberCount ?? 1;

			player.Out.SendMessage("=== Scouting Report ===", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Detecting enemy groups larger than {observerGroupSize} players", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			foreach (var report in reports)
			{
				player.Out.SendMessage($"[{report.PostName}] ({GlobalConstants.RealmToName(report.PostRealm)})", eChatType.CT_System, eChatLoc.CL_SystemWindow);

				if (report.Sightings.Count == 0)
				{
					player.Out.SendMessage("  No threats detected", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
				else
				{
					foreach (var sighting in report.Sightings.OrderBy(s => s.DistanceUnits))
					{
						string message = $"  - {sighting.GroupSizeDescription} to the {sighting.Direction}, {sighting.Distance}";

						if (!string.IsNullOrEmpty(sighting.Landmark))
						{
							message += $", {sighting.Landmark}";
						}

						player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
					}
				}

				player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			player.Out.SendMessage($"Total: {totalSightings} enemy group(s) detected", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
		}
	}
}
