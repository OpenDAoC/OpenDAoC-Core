using Blackthorn.GS;
using Blackthorn.GS.Tasks;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Linq;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&bttask",
		ePrivLevel.Player,
		"Displays Personal Task information and points")]
	public class BtTaskCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "bttask"))
				return;

			if (client?.Player == null)
				return;

			var btPlayer = client.Player as BTPlayer;
			if (btPlayer == null)
			{
				client.Player.Out.SendMessage("This command is only available to Blackthorn players.", eChatType.CT_System, eChatLoc.CL_PopupWindow);
				return;
			}

			if (args.Length >= 2 && string.Equals(args[1], "loot", StringComparison.OrdinalIgnoreCase))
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

				btPlayer.OnDoAction(EPlayerAction.BtTaskLootToggled, EventArgs.Empty);

            }

			List<string> msgs = new List<string>()
			{
				"=== Personal Tasks ==="
			}; 

            // Display each task
            foreach (var item in client.Player.MobTypeTaskProgressItems.OrderBy(x => x.Type))
            {
				if (item.Category ==  EBlackthornDailyTaskCategory.mobtype)
				{
					msgs.Add($"Slay {item.Current}/{item.Max} {item.Type} (Tier {item.Tier})");
				} else
                {
                    msgs.Add($"Slay {item.Current}/{item.Max} {item.Type} (Tier {item.Tier})");

                }
            }

            // Display point total
            int points = btPlayer.Settings?.FrontierMonsterSlayingPoints ?? 0;
			msgs.Add(" ");
			msgs.Add($"Total Personal Task Points: {points}");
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
			
            client.Out.SendCustomTextWindow("Personal Tasks", msgs);
        }
	}
}

