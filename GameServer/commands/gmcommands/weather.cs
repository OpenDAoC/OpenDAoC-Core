/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
using System;

namespace DOL.GS.Commands
{
	[Cmd(
		"&weather",
		ePrivLevel.GM,
		"Sets the weather for the current region",
		"'/weather info' for information about the current weather in this region",
		"'/weather start <line> <duration> <speed> <diffusion> <intensity>' to start a storm in this region",
		"'/weather start' to start a random storm in this region",
		"'/weather restart' to restart the storm in this region",
		"'/weather stop' to stop the storm in this region",
		"'/weather fog <0-255>' to set the fog bank level in this region (until the next dawn)",
		"'/weather lightning <on|off>' to turn the current storm's lightning on or off",
		"'/weather blizzard' for this region's blizzard schedule",
		"'/weather blizzard now' to start a blizzard in this region now (no warning)",
		"'/weather blizzard skip' to end the blizzard here, or call off the next one")]
	public class WeatherCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		/// <summary>
		/// Execute Weather Command
		/// </summary>
		public void OnCommand(GameClient client, string[] args)
		{
			if (args.Length >= 2)
			{
				var action = args[1].ToLower();
				
				switch (action)
				{
					case "info":
						break;
					case "blizzard":
						Blizzard(client, args.Length > 2 ? args[2].ToLowerInvariant() : string.Empty);
						return;
					case "fog":
						if (args.Length > 2 && byte.TryParse(args[2], out var fog) &&
							GameServer.Instance.WorldManager.WeatherManager.SetFog(client.Player.CurrentRegionID, fog))
							DisplayMessage(client, "Weather (fog): Fog level set to {0} in this region.", fog);
						else
							DisplayMessage(client, "Weather (fog): Usage /weather fog <0-255>");
						break;
					case "lightning":
						if (args.Length > 2 && GameServer.Instance.WorldManager.WeatherManager.SetLightning(client.Player.CurrentRegionID,
							args[2].Equals("on", StringComparison.OrdinalIgnoreCase)))
							DisplayMessage(client, "Weather (lightning): Lightning {0}.", args[2].ToLowerInvariant());
						else
							DisplayMessage(client, "Weather (lightning): Needs a storm in this region; /weather lightning <on|off>");
						break;
					case "restart":
						if (GameServer.Instance.WorldManager.WeatherManager.RestartWeather(client.Player.CurrentRegionID))
							DisplayMessage(client, "Weather (restart): Restarting Weather in this region!");
						else
							DisplayMessage(client, "Weather (restart): Weather could not be restarted in this region!");
						break;
					case "stop":
						if (GameServer.Instance.WorldManager.WeatherManager.StopWeather(client.Player.CurrentRegionID))
							DisplayMessage(client, "Weather (stop): Weather was Stopped in this Region!");
						else
							DisplayMessage(client, "Weather (stop): Weather could not be Stopped in this Region!");
						break;
					case "start":
						if (args.Length > 2)
						{
							try
							{
								uint position = Convert.ToUInt32(args[2]);
								uint width = Convert.ToUInt32(args[3]);
								ushort speed = Convert.ToUInt16(args[4]);
								ushort diffusion = Convert.ToUInt16(args[5]);
								ushort intensity = Convert.ToUInt16(args[6]);
								if (!GameServer.Instance.WorldManager.WeatherManager.StartWeather(client.Player.CurrentRegionID, position, width, speed, diffusion, intensity))
								{
									DisplayMessage(client, "Weather (start): Weather could not be started in this Region!");
									break;
								}
							}
							catch
							{
								DisplayMessage(client, "Weather (start): Wrong Arguments...");
								DisplaySyntax(client);
								return;
							}
						}
						else
						{
							if (!GameServer.Instance.WorldManager.WeatherManager.StartWeather(client.Player.CurrentRegionID))
							{
								DisplayMessage(client, "Weather (start): Weather could not be started in this Region!");
								break;
							}
						}
						
						DisplayMessage(client, "Weather (start): The Weather has been started for this region!");
						break;
				}
				PrintInfo(client);
				return;
			}
			
			DisplaySyntax(client);
		}
		
		/// <summary>
		/// Display Weather Info to Client
		/// </summary>
		/// <param name="client"></param>
		private void Blizzard(GameClient client, string action)
		{
			var manager = GameServer.Instance.WorldManager.WeatherManager;
			var regionId = client.Player.CurrentRegionID;
			switch (action)
			{
				case "now":
					DisplayMessage(client, manager.StartBlizzardNow(regionId)
						? "Weather (blizzard): A blizzard has started in this region."
						: "Weather (blizzard): No weather in this region.");
					break;
				case "skip":
				case "stop":
					if (!manager.SkipBlizzard(regionId, out var wasRunning))
						DisplayMessage(client, "Weather (blizzard): This region has no blizzards.");
					else
						DisplayMessage(client, wasRunning
							? "Weather (blizzard): The blizzard here is over."
							: "Weather (blizzard): The next blizzard here is called off.");
					break;
			}
			var now = DateTime.UtcNow;
			var current = manager.CurrentBlizzard(regionId, now);
			if (current is { } slot)
				DisplayMessage(client, "Weather (blizzard): {0} {1:HH:mm}-{2:HH:mm} UTC, phase {3}.",
					now < slot.StartUtc ? "Warned of, " : "Now, ", slot.StartUtc, slot.EndUtc, DOL.GS.BlizzardSchedule.PhaseOf(slot, now, out _));
			var next = manager.NextBlizzard(regionId, now);
			DisplayMessage(client, next != null
				? $"Weather (blizzard): Next at {next.Value:HH:mm} UTC ({(next.Value - now).TotalMinutes:0} min)."
				: "Weather (blizzard): No blizzards scheduled for this region (blizzard_enabled, blizzard_regions).");
		}

		public void PrintInfo(GameClient client)
		{
			var weather = GameServer.Instance.WorldManager.WeatherManager[client.Player.CurrentRegionID];
			
			if (weather == null)
			{
				DisplayMessage(client, "Weather (info): No Weather Registered for current Region...");
			}
			else
			{
				if (weather.StartTime == 0)
					DisplayMessage(client, "Weather (info): Weather is stopped for current Region...");
				else
					DisplayMessage(client, "Weather (info): Current Position - {0} - {1}", weather.CurrentPosition(Scheduler.SimpleScheduler.Ticks), weather);
			}
		}
	}
}