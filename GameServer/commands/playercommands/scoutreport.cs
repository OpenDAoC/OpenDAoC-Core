namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&scoutreport",
		ePrivLevel.GM,
		"View intelligence from friendly scouting posts (Admin)",
		"/scoutreport - Show intel from all friendly posts in your region")]
	public class ScoutReportCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "scoutreport"))
				return;

			ScoutingPostService.Instance.DisplayScoutReport(client.Player);
		}
	}
}
