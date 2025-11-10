using Blackthorn.GS;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Linq;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&fms",
		ePrivLevel.Player,
		"Displays Frontier Monster Slaying quest information and points")]
	public class FmsCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "fms"))
				return;

			if (client?.Player == null)
				return;

			var btPlayer = client.Player as BTPlayer;
			if (btPlayer == null)
			{
				client.Player.Out.SendMessage("This command is only available to Blackthorn players.", eChatType.CT_System, eChatLoc.CL_PopupWindow);
				return;
			}

			if (args.Length >= 3 && args[2] == "loot")
            {
                bool turnedOn = btPlayer.TempProperties.GetProperty<bool>("FMS_SEE_LOOT");
				btPlayer.TempProperties.SetProperty("FMS_SEE_LOOT", !turnedOn);
				bool newValue = !turnedOn;
				if (newValue)
				{
					btPlayer.Out.SendMessage($"You will now see what loot other players get!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
				} else
                {
                    btPlayer.Out.SendMessage($"You will no longer see what loot other players get!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);

                }

            }

			List<string> msgs = new List<string>()
			{
				"=== Frontier Monster Slaying ==="
			};

            // Get all MobTypeQuests
            var mobTypeQuests = btPlayer.QuestList.Keys
				.OfType<MobTypeQuest>()
				.OrderBy(q => q.MobType)
				.ToList();

			if (mobTypeQuests.Count == 0)
			{
				btPlayer.Out.SendMessage("You have no active monster slaying quests.", eChatType.CT_System, eChatLoc.CL_PopupWindow);
			}
			else
			{
				// Display each quest
				foreach (var quest in mobTypeQuests)
				{
					// Get the first step/goal which contains the Current and Target values
					var step = quest.Goals?.FirstOrDefault() as Step_MobTypeQuest;
					if (step != null)
					{
						msgs.Add($"Slay {step.Current}/{step.Target} {quest.MobType} (Tier {quest.Tier})");
					}
					else
					{
						//btPlayer.Out.SendMessage($"{quest.MobType}: Quest step not found", eChatType.CT_System, eChatLoc.CL_PopupWindow);
					}
				}
            } 

            // Display point total
            int points = btPlayer.Settings?.FrontierMonsterSlayingPoints ?? 0;
			msgs.Add(" ");
			msgs.Add($"Total Frontier Slaying Points: {points}");
			msgs.Add($"Gain 1 point for each task you complete");
			msgs.Add($"Points can be exchanged for rewards at Thidranki Faste, Caer Benowyc, Bledmeer Faste or Dun Crauchon.");
			
			// Calculate time until next tier reset (4:00 AM UTC)
			DateTime now = DateTime.UtcNow;
			DateTime nextReset = new DateTime(now.Year, now.Month, now.Day, 4, 0, 0, DateTimeKind.Utc);
			
			// If it's already past 4 AM today, the next reset is tomorrow
			if (now.Hour >= 4)
			{
				nextReset = nextReset.AddDays(1);
			}
			
			TimeSpan timeUntilReset = nextReset - now;
			int hoursUntilReset = (int)timeUntilReset.TotalHours;
			int minutesUntilReset = timeUntilReset.Minutes;
			
			msgs.Add(" ");
			msgs.Add($"Next tier reset in {hoursUntilReset} hours and {minutesUntilReset} minutes");
			
            client.Out.SendCustomTextWindow("Frontier Monster Slaying", msgs);
        }
	}
}

