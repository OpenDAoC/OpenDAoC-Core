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

