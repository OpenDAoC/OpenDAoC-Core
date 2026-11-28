using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Scheduler;

namespace DOL.GS
{
	/// <summary>
	/// WeatherManager class handle current weather in compatible Regions.
	/// </summary>
	public sealed class WeatherManager
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		/// <summary>
		/// Sync Lock Object
		/// </summary>
		private readonly Lock _lock = new();

		/// <summary>
		/// Server Scheduler Reference
		/// </summary>
		private SimpleScheduler Scheduler { get; set; }
		
		/// <summary>
		/// Default Weather Check Timer Interval
		/// </summary>
		private int DefaultTimerInterval { get { return Math.Max(1000, ServerProperties.Properties.WEATHER_CHECK_INTERVAL); } }
		
		/// <summary>
		/// Default Weather Chance
		/// </summary>
		private int DefaultWeatherChance { get { return Math.Min(99, ServerProperties.Properties.WEATHER_CHANCE); } }
		
		/// <summary>
		/// Log Weather Change to Info Logger
		/// </summary>
		private bool EventLogWeather { get { return ServerProperties.Properties.WEATHER_LOG_EVENTS; } }
		
		/// <summary>
		/// Dictionary of Regions to be handled.
		/// </summary>
		private Dictionary<ushort, RegionWeather> RegionsWeather { get; set; }
		
		/// <summary>
		/// Dictionary of Region's Tasks.
		/// </summary>
		private Dictionary<ushort, ScheduledTask> RegionsTasks { get; set; }
		
		/// <summary>
		/// Retrieve Region Weather from Region ID
		/// </summary>
		public RegionWeather this[ushort regionId]
		{
			get
			{
				RegionWeather weather;
				lock (_lock)
					RegionsWeather.TryGetValue(regionId, out weather);
				
				return weather;
			}
		}
		
		/// <summary>
		/// Create a new Instance of <see cref="WeatherManager"/>
		/// </summary>
		public WeatherManager(SimpleScheduler Scheduler)
		{
			this.Scheduler = Scheduler;
			RegionsWeather = new Dictionary<ushort, RegionWeather>();
			RegionsTasks = new Dictionary<ushort, ScheduledTask>();

			GameEventMgr.AddHandler(RegionEvent.RegionStart, OnRegionStart);
			GameEventMgr.AddHandler(RegionEvent.RegionStop, OnRegionStop);
			GameEventMgr.AddHandler(RegionEvent.PlayerEnter, OnPlayerEnter);
			FogTask = Scheduler.Start(OnFogTick, FogTickInterval);
			BlizzardTask = Scheduler.Start(OnBlizzardTick, BlizzardTickInterval);
		}

		#region Dawn fog
		/// <summary>
		/// Dawn fog check interval (ms). A game day is an hour at the default speed.
		/// </summary>
		private const int FogTickInterval = 20 * 1000;

		/// <summary>
		/// Chance (percent) that a region's morning is foggy.
		/// </summary>
		private const int MorningFogChance = 40;

		/// <summary>
		/// Peak fog bank level (0..255) of a foggy morning. Was 140..255, which players found too thick.
		/// </summary>
		private const int MorningFogMin = 90;
		private const int MorningFogMax = 180;

		private ScheduledTask FogTask { get; set; }

		/// <summary>
		/// Per region: tonight's roll (peak fog level, 0 = clear morning) and the hour last seen.
		/// </summary>
		private readonly Dictionary<ushort, (byte peak, double hour, bool manual)> _fogDays = new();

		private static double Smooth(double a, double b, double x)
		{
			var t = Math.Clamp((x - a) / (b - a), 0, 1);
			return t * t * (3 - 2 * t);
		}

		/// <summary>
		/// Fog follows each region's game clock: rolled once a night, thickest before
		/// sunrise, burnt off by mid-morning. Every player in the region gets the same.
		/// </summary>
		private bool? _snowEnabledSent;

		private int OnFogTick()
		{
			try
			{
				// weather_snow_enabled changed: everyone in the world gets fresh weather (its
				// packet carries the setting), so snow goes or comes back at once.
				var snowEnabled = ServerProperties.Properties.WEATHER_SNOW_ENABLED;
				if (_snowEnabledSent is { } sent && sent != snowEnabled)
				{
					foreach (var player in ClientService.Instance.GetPlayers())
						SendWeatherUpdate(player.CurrentRegionID, player);
				}
				_snowEnabledSent = snowEnabled;

				List<RegionWeather> regions;
				lock (_lock)
					regions = RegionsWeather.Values.ToList();
				foreach (var weather in regions)
				{
					var regionId = weather.Region.ID;
					var hour = weather.Region.GameTime / 3600000.0;
					byte peak;
					bool manual;
					lock (_lock)
					{
						var known = _fogDays.TryGetValue(regionId, out var day);
						manual = known && day.manual;
						peak = day.peak;
						if (!known || (day.hour < 2 && hour >= 2))
						{
							peak = Util.Chance(MorningFogChance) ? (byte)Util.Random(MorningFogMin, MorningFogMax) : (byte)0;
							manual = false;
						}
						_fogDays[regionId] = (peak, hour, manual);
					}
					if (manual)
						continue;
					var curve = Smooth(3, 5.5, hour) * (1 - Smooth(7.5, 10, hour));
					var level = (byte)Math.Round(peak * curve);
					if (Math.Abs(level - weather.Fog) >= 6 || (level == 0) != (weather.Fog == 0))
					{
						weather.Fog = level;
						foreach (var player in weather.Region.Objects.OfType<GamePlayer>())
							SendWeatherUpdate(weather, player);
					}
				}
			}
			catch (Exception ex)
			{
				if (log.IsErrorEnabled)
					log.Error("Exception in Weather Manager fog tick: ", ex);
			}
			return FogTickInterval;
		}

		/// <summary>
		/// Set a region's fog bank level (0..255) until the next dawn roll; GM tool.
		/// </summary>
		public bool SetFog(ushort regionId, byte level)
		{
			var weather = this[regionId];
			if (weather == null)
				return false;
			lock (_lock)
				_fogDays[regionId] = (level, weather.Region.GameTime / 3600000.0, true);
			weather.Fog = level;
			foreach (var player in weather.Region.Objects.OfType<GamePlayer>())
				SendWeatherUpdate(weather, player);
			return true;
		}

		/// <summary>
		/// Turn the current storm's lightning on (new seed) or off; GM tool.
		/// </summary>
		public bool SetLightning(ushort regionId, bool on)
		{
			var weather = this[regionId];
			if (weather == null || weather.StartTime == 0)
				return false;
			weather.Lightning = on ? (byte)Util.Random(1, 127) : (byte)0;
			foreach (var player in weather.Region.Objects.OfType<GamePlayer>())
				SendWeatherUpdate(weather, player);
			return true;
		}
		#endregion
		
		/// <summary>
		/// Start a Random Weather for Region
		/// </summary>
		/// <param name="regionId">Region ID where weather must be changed</param>
		/// <returns>True if weather was changed</returns>
		#region Blizzards
		private const int BlizzardTickInterval = 10 * 1000;

		private ScheduledTask BlizzardTask { get; set; }

		private sealed class BlizzardState
		{
			public long? Warned;
			public long? Started;
			public BlizzardSchedule.Slot? Forced;
			public readonly HashSet<long> Skipped = new();
			public readonly Dictionary<GamePlayer, bool> SentClear = new();
		}

		private readonly Dictionary<ushort, BlizzardState> _blizzards = new();

		private (string key, BlizzardSchedule schedule, ushort[] regions) _blizzardConfig;

		/// <summary>The schedule and its regions, rebuilt when the server properties change.</summary>
		private (BlizzardSchedule schedule, ushort[] regions) BlizzardConfig()
		{
			var text = ServerProperties.Properties.BLIZZARD_REGIONS ?? string.Empty;
			var rarity = ServerProperties.Properties.BLIZZARD_REGION_RARITY ?? string.Empty;
			var key = string.Join("|", text, ServerProperties.Properties.BLIZZARD_INTERVAL_MIN,
				ServerProperties.Properties.BLIZZARD_INTERVAL_MAX, ServerProperties.Properties.BLIZZARD_DURATION, rarity);
			var config = _blizzardConfig;
			if (config.key != key)
			{
				var regions = text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
					.Select(x => ushort.TryParse(x, out var id) ? id : (ushort)0).Where(id => id != 0).Distinct().ToArray();
				// region:N pairs: that region keeps only every Nth of its blizzards.
				var every = new int[regions.Length];
				foreach (var pair in rarity.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
				{
					var parts = pair.Split(':');
					if (parts.Length == 2 && ushort.TryParse(parts[0], out var region) && int.TryParse(parts[1], out var n))
					{
						var lane = Array.IndexOf(regions, region);
						if (lane >= 0)
							every[lane] = Math.Max(1, n);
					}
				}
				config = (key, new BlizzardSchedule(regions.Length, ServerProperties.Properties.BLIZZARD_INTERVAL_MIN,
					ServerProperties.Properties.BLIZZARD_INTERVAL_MAX, ServerProperties.Properties.BLIZZARD_DURATION, everyNth: every), regions);
				_blizzardConfig = config;
			}
			return (config.schedule, config.regions);
		}

		private BlizzardState StateOf(ushort regionId)
		{
			lock (_lock)
			{
				if (!_blizzards.TryGetValue(regionId, out var state))
					_blizzards[regionId] = state = new BlizzardState();
				return state;
			}
		}

		private static string _clearZonesText;
		private static HashSet<ushort> _clearZones = new();

		/// <summary>
		/// Zones a blizzard never reaches: blizzard_clear_zones (Muspelheim: snow must not lie
		/// on its lava). The frontier gets the blizzard like the rest of the realm.
		/// </summary>
		public static bool StaysClear(Zone zone)
		{
			if (zone == null)
				return false;
			var text = ServerProperties.Properties.BLIZZARD_CLEAR_ZONES ?? string.Empty;
			if (!ReferenceEquals(text, _clearZonesText))
			{
				var ids = new HashSet<ushort>();
				foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
					if (ushort.TryParse(part, out var id))
						ids.Add(id);
				_clearZones = ids;
				_clearZonesText = text;
			}
			return _clearZones.Contains(zone.ID);
		}

		private static bool StaysClear(GamePlayer player)
		{
			return StaysClear(player.CurrentZone);
		}

		/// <summary>The realm's name for messages ("over Albion").</summary>
		public static string BlizzardAreaName(Region region)
		{
			return region.ID switch
			{
				239 => "Albion",
				240 => "Midgard",
				241 => "Hibernia",
				_ => region.Description,
			};
		}

		/// <summary>
		/// The blizzard now going on (or warned of) in this region, with GM overrides applied;
		/// null when there is none, or for a region without scheduled blizzards.
		/// </summary>
		public BlizzardSchedule.Slot? CurrentBlizzard(ushort regionId, DateTime utc)
		{
			if (!ServerProperties.Properties.BLIZZARD_ENABLED)
				return null;
			var (schedule, regions) = BlizzardConfig();
			var lane = Array.IndexOf(regions, regionId);
			BlizzardState state;
			lock (_lock)
			{
				// Only regions with a schedule or a GM's blizzard have a state.
				if (!_blizzards.TryGetValue(regionId, out state))
				{
					if (lane < 0)
						return null;
					_blizzards[regionId] = state = new BlizzardState();
				}
				if (state.Forced is { } forced && utc < forced.EndUtc)
					return forced;
				if (lane < 0)
					return null;
				var slot = schedule.Current(lane, utc);
				return slot != null && !state.Skipped.Contains(slot.Value.Index) ? slot : null;
			}
		}

		/// <summary>When the next scheduled blizzard starts in this region (null: none here).</summary>
		public DateTime? NextBlizzard(ushort regionId, DateTime utc)
		{
			if (!ServerProperties.Properties.BLIZZARD_ENABLED)
				return null;
			var (schedule, regions) = BlizzardConfig();
			var lane = Array.IndexOf(regions, regionId);
			if (lane < 0)
				return null;
			var state = StateOf(regionId);
			var slot = schedule.Next(lane, utc);
			lock (_lock)
			{
				while (state.Skipped.Contains(slot.Index))
					slot = schedule.Next(lane, slot.StartUtc);
			}
			return slot.StartUtc;
		}

		/// <summary>Regions with scheduled blizzards.</summary>
		public IReadOnlyList<ushort> BlizzardRegions => ServerProperties.Properties.BLIZZARD_ENABLED ? BlizzardConfig().regions : Array.Empty<ushort>();

		/// <summary>A blizzard going on, or one due within the hour: no random storm then.</summary>
		private bool BlizzardSoon(ushort regionId, DateTime utc)
		{
			if (CurrentBlizzard(regionId, utc) != null)
				return true;
			var next = NextBlizzard(regionId, utc);
			return next != null && next.Value - utc < TimeSpan.FromHours(1);
		}

		/// <summary>GM: a blizzard right now (no warning), for the usual length. Any region.</summary>
		public bool StartBlizzardNow(ushort regionId)
		{
			if (this[regionId] == null)
				return false;
			var (schedule, regions) = BlizzardConfig();
			var now = DateTime.UtcNow;
			var lane = Math.Max(0, Array.IndexOf(regions, regionId));
			var state = StateOf(regionId);
			lock (_lock)
			{
				var forced = new BlizzardSchedule.Slot(lane, -1 - now.Ticks, now, now + schedule.Duration);
				state.Forced = forced;
				state.Warned = forced.Index;
			}
			OnBlizzardRegion(regionId, now, true);
			return true;
		}

		/// <summary>GM: end the blizzard going on, or else call off the next one.</summary>
		public bool SkipBlizzard(ushort regionId, out bool wasRunning)
		{
			wasRunning = false;
			if (this[regionId] == null)
				return false;
			var (schedule, regions) = BlizzardConfig();
			var lane = Array.IndexOf(regions, regionId);
			var state = StateOf(regionId);
			var now = DateTime.UtcNow;
			lock (_lock)
			{
				if (state.Forced is { } forced && now < forced.EndUtc)
				{
					state.Forced = null;
					wasRunning = true;
				}
				else if (lane >= 0)
				{
					var current = schedule.Current(lane, now);
					if (current != null && !state.Skipped.Contains(current.Value.Index))
					{
						state.Skipped.Add(current.Value.Index);
						wasRunning = true;
					}
					else
					{
						var next = schedule.Next(lane, now);
						while (state.Skipped.Contains(next.Index))
							next = schedule.Next(lane, next.StartUtc);
						state.Skipped.Add(next.Index);
					}
				}
				else
					return false;
			}
			OnBlizzardRegion(regionId, now, true);
			return true;
		}

		private int OnBlizzardTick()
		{
			try
			{
				var now = DateTime.UtcNow;
				var configured = BlizzardRegions;
				List<ushort> regions;
				lock (_lock)
					regions = RegionsWeather.Keys.Where(id => _blizzards.ContainsKey(id) || configured.Contains(id)).ToList();
				foreach (var regionId in regions)
					OnBlizzardRegion(regionId, now, false);
			}
			catch (Exception ex)
			{
				if (log.IsErrorEnabled)
					log.Error("Exception in Weather Manager blizzard tick: ", ex);
			}
			return BlizzardTickInterval;
		}

		private void OnBlizzardRegion(ushort regionId, DateTime now, bool byGm)
		{
			var weather = this[regionId];
			if (weather == null)
				return;
			var state = StateOf(regionId);
			var slot = CurrentBlizzard(regionId, now);
			var progress = 0.0;
			var phase = slot == null ? BlizzardSchedule.Phase.None : BlizzardSchedule.PhaseOf(slot.Value, now, out progress);
			var area = BlizzardAreaName(weather.Region);

			if (phase == BlizzardSchedule.Phase.Warning && state.Warned != slot.Value.Index)
			{
				state.Warned = slot.Value.Index;
				Tell(weather, $"Dark clouds are gathering over {area}. A blizzard will sweep in within ten minutes.");
			}

			if (phase is BlizzardSchedule.Phase.BuildUp or BlizzardSchedule.Phase.Peak or BlizzardSchedule.Phase.Taper)
			{
				var intensity = BlizzardSchedule.Intensity(phase, progress);
				if (!weather.Scheduled)
				{
					ChangeWeather(regionId, w =>
					{
						// One storm over the whole region, barely moving: the blizzard covers
						// the realm's lands for its whole length.
						var width = w.WeatherMaxPosition - w.WeatherMinPosition + 40000;
						w.CreateWeather(w.WeatherMaxPosition + 20000, width, 1, intensity, 16000, SimpleScheduler.Ticks);
						w.Lightning = 0;
						w.Snow = true;
						w.Scheduled = true;
					});
					lock (_lock)
						state.SentClear.Clear();
					if (state.Started != slot.Value.Index)
					{
						state.Started = slot.Value.Index;
						Tell(weather, $"Snow begins to fall across {area}. A blizzard is rolling in!");
						if (EventLogWeather && log.IsInfoEnabled)
							log.InfoFormat("Blizzard started in region {0} ({1}){2}, until {3:HH:mm} UTC", weather.Region.ID, area, byGm ? " by a GM" : string.Empty, slot.Value.EndUtc);
					}
				}
				else if (intensity != weather.Intensity)
				{
					weather.SetIntensity(intensity);
					foreach (var player in weather.Region.Objects.OfType<GamePlayer>())
						SendWeatherUpdate(weather, player);
				}
				ResendAtClearZones(weather, state);
				return;
			}

			if (weather.Scheduled)
			{
				ChangeWeather(regionId, StopWeather);
				Tell(weather, $"The blizzard over {area} has blown itself out.");
				if (EventLogWeather && log.IsInfoEnabled)
					log.InfoFormat("Blizzard ended in region {0} ({1}){2}", weather.Region.ID, area, byGm ? " by a GM" : string.Empty);
			}
			lock (_lock)
			{
				state.SentClear.Clear();
				if (state.Forced is { } forced && now >= forced.EndUtc)
					state.Forced = null;
			}
		}

		/// <summary>Players crossing into or out of a zone that stays clear (Muspelheim) get the weather of where they now are.</summary>
		private void ResendAtClearZones(RegionWeather weather, BlizzardState state)
		{
			var players = weather.Region.Objects.OfType<GamePlayer>().ToHashSet();
			var changed = new List<GamePlayer>();
			lock (_lock)
			{
				foreach (var gone in state.SentClear.Keys.Where(p => !players.Contains(p)).ToList())
					state.SentClear.Remove(gone);
				foreach (var player in players)
				{
					var clear = StaysClear(player);
					// First sight: ChangeWeather or OnPlayerEnter already sent this player the right weather.
					if (state.SentClear.TryGetValue(player, out var sent) && sent != clear)
						changed.Add(player);
					state.SentClear[player] = clear;
				}
			}
			foreach (var player in changed)
				SendWeatherUpdate(weather, player);
		}

		/// <summary>Blizzard news, for players outside the clear zones (it never snows there).</summary>
		private static void Tell(RegionWeather weather, string message)
		{
			foreach (var player in weather.Region.Objects.OfType<GamePlayer>())
				if (!StaysClear(player))
					player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// A player crossed a zone border inside a region with a blizzard: into or out of a
		/// clear zone (Muspelheim), they get that side's weather at once (not at the next 10 s tick).
		/// </summary>
		public void OnPlayerZoneChanged(GamePlayer player, Zone oldZone, Zone newZone)
		{
			if (player == null || newZone?.ZoneRegion == null || oldZone?.ZoneRegion != newZone.ZoneRegion)
				return;
			if (StaysClear(oldZone) == StaysClear(newZone))
				return;
			var weather = this[newZone.ZoneRegion.ID];
			if (weather == null || !weather.Scheduled)
				return;
			BlizzardState state;
			lock (_lock)
			{
				if (_blizzards.TryGetValue(newZone.ZoneRegion.ID, out state))
					state.SentClear[player] = StaysClear(newZone);
			}
			SendWeatherUpdate(weather, player);
		}
		#endregion

		public bool StartWeather(ushort regionId)
		{
			return ChangeWeather(regionId, weather => weather.CreateWeather(SimpleScheduler.Ticks));
		}
		
		/// <summary>
		/// Start a Parametrized Weather for Region
		/// </summary>
		/// <param name="regionId">Region ID where weather must be changed</param>
		/// <param name="position">Weather Position</param>
		/// <param name="width">Weather Width</param>
		/// <param name="speed">Weather Speed</param>
		/// <param name="diffusion">Weather Diffusion</param>
		/// <param name="intensity">Weather Intensity</param>
		/// <returns>True if weather was changed</returns>
		public bool StartWeather(ushort regionId, uint position, uint width, ushort speed, ushort diffusion, ushort intensity)
		{
			return ChangeWeather(regionId, weather => weather.CreateWeather(position, width, speed, intensity, diffusion, SimpleScheduler.Ticks));
		}
		
		/// <summary>
		/// Restart Weather for Region
		/// </summary>
		/// <param name="regionId">Region ID where weather must be restarted</param>
		/// <returns>True if weather was restarted</returns>
		public bool RestartWeather(ushort regionId)
		{
			return ChangeWeather(regionId, weather => weather.CreateWeather(weather.Position, weather.Width, weather.Speed, weather.Intensity, weather.FogDiffusion, SimpleScheduler.Ticks));
		}
		
		/// <summary>
		/// Stop Weather for Region
		/// </summary>
		/// <param name="regionId">Region ID where weather must be stopped</param>
		/// <returns>True if weather was stopped</returns>
		public bool StopWeather(ushort regionId)
		{
			return ChangeWeather(regionId, StopWeather);
		}
		
		/// <summary>
		/// Change Current Weather in Region
		/// </summary>
		/// <param name="regionId">Region ID where weather is changed</param>
		/// <param name="change">Weather Object to change</param>
		/// <returns>true if Weather changed</returns>
		public bool ChangeWeather(ushort regionId, Action<RegionWeather> change)
		{
			ScheduledTask task;
			lock (_lock)
			{
				if (RegionsTasks.TryGetValue(regionId, out task))
					RegionsTasks.Remove(regionId);
			}
			
			// Stopping Timer is locking on Task Thread
			if (task != null)
				task.Stop();
			
			lock (_lock)
			{
				RegionWeather weather;
				if (!RegionsWeather.TryGetValue(regionId, out weather))
					return false;
				
				if (RegionsTasks.ContainsKey(regionId))
					return false;
				
				try
				{
					change(weather);
				}
				catch (Exception ex)
				{
					if (log.IsErrorEnabled)
						log.Error("Exception While Changing Weather: ", ex);
				}
				
				// scope copy for thread safety
				var region = regionId;
				
				if (weather.StartTime != 0)
				{
					StartWeather(weather);
					RegionsTasks.Add(region, Scheduler.Start(() => OnWeatherTick(region), weather.Duration));
				}
				else
				{
					RegionsTasks.Add(region, Scheduler.Start(() => OnWeatherTick(region), DefaultTimerInterval));
				}
			}
			
			return true;
		}
		
		#region Update Handlers
		/// <summary>
		/// Stop Weather from given Weather Object
		/// </summary>
		/// <param name="weather">Weather to Stop</param>
		private void StopWeather(RegionWeather weather)
		{
			var weatherCurrentPosition = weather.CurrentPosition(SimpleScheduler.Ticks);
			// if (EventLogWeather && log.IsInfoEnabled)
			// log.InfoFormat("Weather Stopped in Region {0} (ID {1}) CurrentPosition : {2}\n{3}", weather.Region.Description, weather.Region.ID, weatherCurrentPosition, weather);

			var scheduled = weather.Scheduled;
			weather.Clear();

			foreach (var player in weather.Region.Objects.OfType<GamePlayer>())
			{
				SendWeatherUpdate(weather, player);
				
				if (!scheduled && player.X > weatherCurrentPosition - weather.Width && player.X < weatherCurrentPosition)
					player.Out.SendMessage("The sky clears up again as the storm clouds disperse!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}
		}
		
		/// <summary>
		/// Start Weather according given Weather Object
		/// </summary>
		/// <param name="weather">Weather to Start</param>
		private void StartWeather(RegionWeather weather)
		{
			if (EventLogWeather && log.IsInfoEnabled)
				log.InfoFormat("Weather Started in Region {0} (ID {1})\n{2}", weather.Region.Description, weather.Region.ID, weather);
			
			foreach (var player in weather.Region.Objects.OfType<GamePlayer>())
				SendWeatherUpdate(weather, player);
		}
		
		/// <summary>
		/// Send Weather Update for this Region's Player
		/// </summary>
		/// <param name="regionId">Region ID of Player</param>
		/// <param name="player">Player</param>
		private void SendWeatherUpdate(ushort regionId, GamePlayer player)
		{
			// A region without weather (dungeons are never registered) gets clear weather: no
			// packet at all left the client with the last region's storm, fog bank, lightning
			// seed and snow bit.
			var current = this[regionId];
			if (current != null)
				SendWeatherUpdate(current, player);
			else if (player != null && player.ObjectState == GameObject.eObjectState.Active)
				player.Out.SendWeather(0, 0, 0, 0, 0, 0);
		}
		
		/// <summary>
		/// Send Weather Update to Player
		/// </summary>
		/// <param name="weather">Weather to send</param>
		/// <param name="player">Player Targeted</param>
		private void SendWeatherUpdate(RegionWeather weather, GamePlayer player)
		{
			if (player == null || player.ObjectState != GameObject.eObjectState.Active)
				return;
			
			// Blizzards stop at blizzard_clear_zones (Muspelheim's lava): those zones in the
			// region stay clear; the frontier gets the blizzard. The snow bit
			// with no storm tells the launcher's client to melt settled snow at once there.
			if (weather.Scheduled && StaysClear(player))
				player.Out.SendWeather(0, 0, 0, 0, 0, (ushort)((weather.Fog << 8) | 0x80));
			else if (weather.StartTime == 0)
				player.Out.SendWeather(0, 0, 0, 0, 0, (ushort)(weather.Fog << 8));
			else
				player.Out.SendWeather(weather.CurrentPosition(SimpleScheduler.Ticks), weather.Width, weather.Speed, weather.FogDiffusion, weather.Intensity, weather.Effects);
		}
		#endregion
		
		#region Event Handlers
		
		/// <summary>
		/// Weather Tick happen when Default Timer is Off or When Weather is Finished.
		/// </summary>
		/// <param name="regionId">Region Id of the Weather</param>
		/// <returns>Delay Time for next Tick</returns>
		private int OnWeatherTick(ushort regionId)
		{
			try
			{
				var weather = this[regionId];
				
				if (weather == null)
					return 0;

				// A blizzard runs on its own schedule (OnBlizzardTick); no random storm
				// starts during one or in the hour before.
				if (weather.Scheduled)
					return DefaultTimerInterval;
				if (BlizzardSoon(regionId, DateTime.UtcNow))
				{
					if (weather.StartTime != 0)
						StopWeather(weather);
					return DefaultTimerInterval;
				}
				
				if (!Util.Chance(DefaultWeatherChance))
				{
					if (weather.StartTime != 0)
						StopWeather(weather);
					
					return DefaultTimerInterval;
				}
				
				weather.CreateWeather(SimpleScheduler.Ticks);
				StartWeather(weather);
				
				return weather.Duration;
			}
			catch (Exception ex)
			{
				if (log.IsErrorEnabled)
					log.Error("Exception in Weather Manager On Tick: ", ex);
				
				return DefaultTimerInterval;
			}
		}
				
		/// <summary>
		/// When Region Start, Register to WeatherManager
		/// </summary>
		private void OnRegionStart(DOLEvent e, object sender, EventArgs arguments)
		{
			var region = sender as Region;
			
			if (region != null && !region.IsDungeon)
				RegisterRegion(region);
		}

		/// <summary>
		/// When Region Stop, unRegister to WeatherManager
		/// </summary>
		private void OnRegionStop(DOLEvent e, object sender, EventArgs arguments)
		{
			var region = sender as Region;
			
			if (region != null && !region.IsDungeon)
				UnRegisterRegion(region);
		}
		
		/// <summary>
		/// When Player Enter Region, Refresh Current Weather
		/// </summary>
		private void OnPlayerEnter(DOLEvent e, object sender, EventArgs arguments)
		{
			var region = sender as Region;
			var args = arguments as RegionPlayerEventArgs;
			
			if (region != null && args != null)
				SendWeatherUpdate(region.ID, args.Player);
		}
		#endregion
		
		#region Registering
		/// <summary>
		/// Register a new Region to Weather Manager
		/// Should not be used Externally
		/// </summary>
		/// <param name="region"></param>
		public void RegisterRegion(Region region)
		{
			lock (_lock)
			{
				if (!RegionsWeather.ContainsKey(region.ID))
				{
					try
					{
						// scope copy for thread safety
						var regionId = region.ID;

						if (region.Zones.Any())
                        {
							RegionsWeather.Add(regionId, new RegionWeather(region));
							RegionsTasks.Add(regionId, Scheduler.Start(() => OnWeatherTick(regionId), 1));
						}
						
						
					}
					catch (Exception ex)
					{
						if (log.IsErrorEnabled)
							log.ErrorFormat("Error While Registering Region's Weather : {0} (ID:{1})\n{2}", region.Description, region.ID, ex);
					}
				}
				else
				{
					if (log.IsWarnEnabled)
						log.WarnFormat("Trying to Add Region {0} (ID:{1}) to WeatherManager while already Registered!", region.Description, region.ID);
				}
			}
		}
		
		/// <summary>
		/// UnRegister a Stopped Region from Weather Manager
		/// Should not be used Externally
		/// </summary>
		/// <param name="region"></param>
		public void UnRegisterRegion(Region region)
		{
			ScheduledTask task;
			lock (_lock)
			{
				if (RegionsTasks.TryGetValue(region.ID, out task))
					RegionsTasks.Remove(region.ID);
			}
			
			// Stopping Timer is locking on Task Thread
			if (task != null)
				task.Stop();
			
			lock (_lock)
			{
				RegionWeather weather;
				if (RegionsWeather.TryGetValue(region.ID, out weather))
				{
					RegionsWeather.Remove(region.ID);
					
					if (weather.StartTime != 0)
						StopWeather(weather);
				}
				else
				{
					if (log.IsWarnEnabled)
						log.WarnFormat("Trying to Remove Region {0} (ID:{1}) from WeatherManager but was not registered!", region.Description, region.ID);
				}
			}
		}
		#endregion	
	}
}
