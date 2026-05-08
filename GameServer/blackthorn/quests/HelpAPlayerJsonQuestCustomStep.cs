using System.Collections.Generic;
using DOL.GS;
using Newtonsoft.Json;

namespace Blackthorn.GS
{
	[JsonQuestCustomStep("HelpAPlayer")]
	public sealed class HelpAPlayerJsonQuestCustomStep : IJsonQuestCustomStep
	{
		private const string GroupRequirementPredicate = @"player => {
			if (player == null || player.Group == null)
			{
				return false;
			}

			foreach (GamePlayer member in player.Group.GetPlayersInTheGroup())
			{
				if (member != null && member != player)
				{
					return true;
				}
			}

			return false;
		}";

		public JsonQuestCustomStepDefinition Build(JsonQuestCustomStepContext context)
		{
			return new JsonQuestCustomStepDefinition
			{
				Triggers = new List<JsonQuestCustomTriggerDefinition>
				{
					new()
					{
						TriggerType = EPlayerAction.LevelUp.GetStringValue(),
						PlayerPredicate = GroupRequirementPredicate,
						Metadata = JsonConvert.SerializeObject(new
						{
							prerequisiteFailMessage = "You must be grouped with another player when you level up to complete this step."
						}),
						Results = new List<JsonQuestCustomTriggerResultDefinition>
						{
							new()
							{
								Type = ETriggerResult.AdvanceQuestStep.GetStringValue(),
							},
						},
					},
				},
			};
		}
	}
}