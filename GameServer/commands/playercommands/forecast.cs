using System;

namespace DOL.GS.Commands
{
	[CmdAttribute("&forecast",
		ePrivLevel.Player,
		"When the next blizzard comes to each realm",
		"/forecast")]
	public class ForecastCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "forecast"))
				return;
			var weather = GameServer.Instance.WorldManager.WeatherManager;
			var regions = weather.BlizzardRegions;
			if (regions.Count == 0)
			{
				DisplayMessage(client, "No blizzards are expected.");
				return;
			}
			var now = DateTime.UtcNow;
			foreach (var regionId in regions)
			{
				var region = WorldMgr.GetRegion(regionId);
				if (region == null)
					continue;
				var name = WeatherManager.BlizzardAreaName(region);
				var current = weather.CurrentBlizzard(regionId, now);
				if (current is { } slot && now >= slot.StartUtc)
				{
					DisplayMessage(client, "{0}: a blizzard now, clearing in {1} ({2:HH:mm} UTC).", name, Span(slot.EndUtc - now), slot.EndUtc);
					continue;
				}
				var next = current?.StartUtc ?? weather.NextBlizzard(regionId, now);
				if (next != null)
					DisplayMessage(client, "{0}: next blizzard in {1} ({2:HH:mm} UTC).", name, Span(next.Value - now), next.Value);
			}
		}

		private static string Span(TimeSpan span)
		{
			if (span < TimeSpan.FromMinutes(1))
				return "less than a minute";
			var hours = (int) span.TotalHours;
			return hours > 0 ? $"{hours} h {span.Minutes} min" : $"{span.Minutes} min";
		}
	}
}
