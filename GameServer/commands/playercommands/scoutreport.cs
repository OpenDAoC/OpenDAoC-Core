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

			ScoutingPostService.Instance.DisplayScoutReport(client.Player);
		}
	}
}
