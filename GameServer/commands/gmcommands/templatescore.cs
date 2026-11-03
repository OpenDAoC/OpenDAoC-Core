using System;
using DOL.GS.Services;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&templatescore",
		ePrivLevel.GM,
		"Displays template completeness score for the player",
		"/templatescore - shows your template score")]
	public class TemplateScoreCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			try
			{
				GamePlayer player = client.Player;

				if (player == null)
				{
					DisplayMessage(client, "Player not found.");
					return;
				}

				double score = TemplateScoreCalculator.CalculateTemplateScore(player);

				DisplayMessage(client, $"Template Score: {score:F1}%");
			}
			catch (Exception ex)
			{
				DisplayMessage(client, $"Error: {ex.Message}");
			}
		}
	}
}
