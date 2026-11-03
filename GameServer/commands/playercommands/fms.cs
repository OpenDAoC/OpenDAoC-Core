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
		"Displays Personal Task information")]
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

			List<string> msgs = BuildTaskLines(client.Player.GetMobTypeTaskProgressSnapshot());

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

		public static List<string> BuildTaskLines(IEnumerable<TaskCurrentTypeProgressItem> progressItems)
		{
			List<string> msgs = new List<string>()
			{
				"=== Personal Tasks ==="
			};

			if (progressItems == null)
			{
				return msgs;
			}

			var orderedItems = progressItems
				.Where(item => item != null)
				.OrderBy(item => item.Type)
				.ToList();
			var creatureTypeItems = orderedItems
				.Where(item => item.Category == EBlackthornDailyTaskCategory.mobtype)
				.ToList();
			var otherItems = orderedItems
				.Where(item => item.Category != EBlackthornDailyTaskCategory.mobtype)
				.ToList();

			AddTaskLines(msgs, creatureTypeItems);

			if (creatureTypeItems.Count > 0 && otherItems.Count > 0)
			{
				msgs.Add(" ");
			}

			AddTaskLines(msgs, otherItems);

			return msgs;
		}

		private static void AddTaskLines(List<string> msgs, IEnumerable<TaskCurrentTypeProgressItem> items)
		{
			foreach (var item in items)
			{
				msgs.Add($"Slay {item.Current}/{item.Max} {item.Type} (Tier {item.Tier})");
			}
		}
	}
}
