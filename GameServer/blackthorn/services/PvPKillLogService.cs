using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.Logging;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;

namespace DOL.GS.Services
{
	public static class PvPKillLogService
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly ConcurrentQueue<PvPKillLogEntry> _pendingKills = new();
		private const int MaxPendingKillRecords = 10000;
		private static int _pendingKillCount;
		private static long _droppedPendingKillRecords;
		private static readonly Channel<PublicActivityEvent> _killFeedEvents = Channel.CreateBounded<PublicActivityEvent>(
			new BoundedChannelOptions(500)
			{
				SingleReader = true,
				SingleWriter = false,
				FullMode = BoundedChannelFullMode.Wait
			});
		private static readonly HttpClient _killFeedHttpClient = new()
		{
			Timeout = TimeSpan.FromSeconds(3)
		};

		private const int FlushIntervalMs = 60000;
		private const int MaxBatchSize = 250;

		private static Timer _flushTimer;
		private static int _isFlushing;
		private static CancellationTokenSource _killFeedCancellation;
		private static Task _killFeedWorker;
		private static long _droppedKillFeedEvents;

		public static bool Init()
		{
			if (_flushTimer != null)
				return true;

			_flushTimer = new Timer(FlushPendingKills, null, FlushIntervalMs, FlushIntervalMs);
			_killFeedCancellation = new CancellationTokenSource();
			_killFeedWorker = Task.Run(() => DeliverKillFeedEvents(_killFeedCancellation.Token));
			log.Info("PvPKillLogService initialized");
			return true;
		}

		public static void Shutdown()
		{
			Timer timer = Interlocked.Exchange(ref _flushTimer, null);
			timer?.Change(Timeout.Infinite, Timeout.Infinite);
			timer?.Dispose();

			FlushPendingKills();

			CancellationTokenSource cancellation = Interlocked.Exchange(ref _killFeedCancellation, null);
			cancellation?.Cancel();
			_killFeedEvents.Writer.TryComplete();
			cancellation?.Dispose();
		}

		public static void RecordKill(GamePlayer killedPlayer, GamePlayer killerPlayer, int rpReward)
		{
			if (killedPlayer == null || killerPlayer == null)
				return;

			string killedIP = killedPlayer.Client?.TcpEndpointAddress ?? string.Empty;
			string killerIP = killerPlayer.Client?.TcpEndpointAddress ?? string.Empty;

			if (Interlocked.Increment(ref _pendingKillCount) <= MaxPendingKillRecords)
			{
				_pendingKills.Enqueue(new PvPKillLogEntry
				{
					DateKilled = DateTime.Now,
					KilledName = killedPlayer.Name,
					KillerName = killerPlayer.Name,
					KillerIP = killerIP,
					KilledIP = killedIP,
					KilledRealm = GlobalConstants.RealmToName(killedPlayer.Realm),
					KillerRealm = GlobalConstants.RealmToName(killerPlayer.Realm),
					RPReward = rpReward,
					SameIP = !string.IsNullOrEmpty(killedIP) && killedIP == killerIP,
					RegionName = killedPlayer.CurrentRegion?.Description ?? string.Empty,
					IsInstance = killedPlayer.CurrentRegion?.IsInstance ?? false
				});
			}
			else
			{
				Interlocked.Decrement(ref _pendingKillCount);
				long dropped = Interlocked.Increment(ref _droppedPendingKillRecords);
				if (dropped == 1 || dropped % 1000 == 0)
					log.Warn($"Dropped {dropped} PvP kill log records because the database queue is full.");
			}

			QueuePublicKillFeedEvent(killedPlayer, killerPlayer, rpReward);
		}

		private static void QueuePublicKillFeedEvent(GamePlayer killedPlayer, GamePlayer killerPlayer, int rpReward)
		{
			if (string.IsNullOrWhiteSpace(Properties.RVR_KILL_FEED_URL) ||
				string.IsNullOrWhiteSpace(Properties.RVR_KILL_FEED_SECRET) ||
				killedPlayer.Realm == eRealm.None ||
				killerPlayer.Realm == eRealm.None ||
				killedPlayer.Realm == killerPlayer.Realm ||
				IsAutoBot(killedPlayer) ||
				IsAutoBot(killerPlayer))
			{
				return;
			}

			Zone zone = killedPlayer.CurrentZone;
			Region region = killedPlayer.CurrentRegion;
			if (zone?.IsRvR != true && zone?.IsOF != true && region?.IsRvR != true)
				return;

			var killEvent = new RvrKillFeedEvent
			{
				Type = "rvr_kill",
				Id = Guid.NewGuid().ToString("N"),
				OccurredAt = DateTime.UtcNow,
				Killer = new RvrKillFeedPlayer
				{
					Name = killerPlayer.Name,
					Realm = GlobalConstants.RealmToName(killerPlayer.Realm)
				},
				Victim = new RvrKillFeedPlayer
				{
					Name = killedPlayer.Name,
					Realm = GlobalConstants.RealmToName(killedPlayer.Realm)
				},
				Zone = new RvrKillFeedZone
				{
					Id = zone?.ID ?? 0,
					Name = !string.IsNullOrWhiteSpace(zone?.Description)
						? zone.Description
						: !string.IsNullOrWhiteSpace(region?.Description) ? region.Description : "Unknown"
				},
				RealmPoints = rpReward
			};

			TryQueueKillFeedEvent(killEvent);
		}

		public static bool TryQueueTestKillFeedEvent(out string description)
		{
			description = null;
			if (string.IsNullOrWhiteSpace(Properties.RVR_KILL_FEED_URL) ||
				string.IsNullOrWhiteSpace(Properties.RVR_KILL_FEED_SECRET))
			{
				return false;
			}

			(string Name, string Realm)[] combatants =
			{
				("Aldric", "Albion"),
				("Brynja", "Midgard"),
				("Caerwyn", "Hibernia"),
				("Gareth", "Albion"),
				("Sigrun", "Midgard"),
				("Niamh", "Hibernia")
			};
			(ushort Id, string Name)[] zones =
			{
				(163, "Emain Macha"),
				(165, "Hadrian's Wall"),
				(166, "Odin's Gate"),
				(168, "Thidranki")
			};

			var killer = combatants[Random.Shared.Next(combatants.Length)];
			var victims = new List<(string Name, string Realm)>();
			foreach (var combatant in combatants)
			{
				if (combatant.Realm != killer.Realm)
					victims.Add(combatant);
			}

			var victim = victims[Random.Shared.Next(victims.Count)];
			var zone = zones[Random.Shared.Next(zones.Length)];
			var killEvent = new RvrKillFeedEvent
			{
				Type = "rvr_kill",
				Id = Guid.NewGuid().ToString("N"),
				OccurredAt = DateTime.UtcNow,
				Killer = new RvrKillFeedPlayer { Name = killer.Name, Realm = killer.Realm },
				Victim = new RvrKillFeedPlayer { Name = victim.Name, Realm = victim.Realm },
				Zone = new RvrKillFeedZone { Id = zone.Id, Name = zone.Name },
				RealmPoints = Random.Shared.Next(50, 1501)
			};

			description = $"{killer.Name} ({killer.Realm}) defeated {victim.Name} ({victim.Realm}) in {zone.Name}";
			return TryQueueKillFeedEvent(killEvent);
		}

		public static void QueueLevelUpEvent(GamePlayer player)
		{
			if (player?.Client?.Account == null ||
				IsAutoBot(player) ||
				player.Client.Account.PrivLevel != (uint)ePrivLevel.Player ||
				player.IsAnonymous ||
				player.Realm == eRealm.None ||
				string.IsNullOrWhiteSpace(Properties.RVR_KILL_FEED_URL) ||
				string.IsNullOrWhiteSpace(Properties.RVR_KILL_FEED_SECRET))
			{
				return;
			}

			TryQueueActivityEvent(new LevelUpFeedEvent
			{
				Type = "level_up",
				Id = Guid.NewGuid().ToString("N"),
				OccurredAt = DateTime.UtcNow,
				Player = new RvrKillFeedPlayer
				{
					Name = player.Name,
					Realm = GlobalConstants.RealmToName(player.Realm)
				},
				Level = player.Level,
				Zone = new RvrKillFeedZone
				{
					Id = player.CurrentZone?.ID ?? 0,
					Name = !string.IsNullOrWhiteSpace(player.CurrentZone?.Description)
						? player.CurrentZone.Description
						: !string.IsNullOrWhiteSpace(player.CurrentRegion?.Description) ? player.CurrentRegion.Description : "Unknown"
				}
			});
		}

		private static bool IsAutoBot(GamePlayer player)
		{
			return player is DOL.GS.Bots.BotPlayer bot && (bot.IsAutonomous || bot.AutoBot != null);
		}

		private static bool TryQueueKillFeedEvent(RvrKillFeedEvent killEvent)
		{
			return TryQueueActivityEvent(killEvent);
		}

		private static bool TryQueueActivityEvent(PublicActivityEvent activityEvent)
		{
			if (!_killFeedEvents.Writer.TryWrite(activityEvent))
			{
				long dropped = Interlocked.Increment(ref _droppedKillFeedEvents);
				if (dropped == 1 || dropped % 100 == 0)
					log.Warn($"Dropped {dropped} public activity events because the delivery queue is full.");
				return false;
			}

			return true;
		}

		private static async Task DeliverKillFeedEvents(CancellationToken cancellationToken)
		{
			try
			{
				await foreach (PublicActivityEvent activityEvent in _killFeedEvents.Reader.ReadAllAsync(cancellationToken))
					await DeliverActivityEvent(activityEvent, cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
			}
			catch (Exception ex)
			{
				log.Error("Public activity feed delivery worker stopped unexpectedly.", ex);
			}
		}

		private static async Task DeliverActivityEvent(PublicActivityEvent activityEvent, CancellationToken cancellationToken)
		{
			int[] retryDelaysMs = { 0, 1000, 3000, 10000 };
			string payload = JsonConvert.SerializeObject(activityEvent);

			for (int attempt = 0; attempt < retryDelaysMs.Length; attempt++)
			{
				if (retryDelaysMs[attempt] > 0)
					await Task.Delay(retryDelaysMs[attempt], cancellationToken).ConfigureAwait(false);

				try
				{
					using var request = new HttpRequestMessage(HttpMethod.Post, Properties.RVR_KILL_FEED_URL.Trim());
					request.Headers.TryAddWithoutValidation("X-Blackthorn-Kill-Secret", Properties.RVR_KILL_FEED_SECRET);
					request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

					using HttpResponseMessage response = await _killFeedHttpClient
						.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
						.ConfigureAwait(false);

					if (response.IsSuccessStatusCode)
						return;

					int statusCode = (int)response.StatusCode;
					if (statusCode < 500 && statusCode != 408 && statusCode != 429)
					{
						log.Warn($"Public activity feed rejected event {activityEvent.Id} with HTTP {statusCode}; it will not be retried.");
						return;
					}
				}
				catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
				{
					return;
				}
				catch (Exception)
				{
					if (attempt == retryDelaysMs.Length - 1)
						break;
				}
			}

			log.Warn($"Failed to deliver public activity event {activityEvent.Id} after {retryDelaysMs.Length} attempts.");
		}

		private static void FlushPendingKills(object _ = null)
		{
			if (_pendingKills.IsEmpty || Interlocked.Exchange(ref _isFlushing, 1) == 1)
				return;

			List<DbPvPKillsLog> records = new();

			try
			{
				while (records.Count < MaxBatchSize && _pendingKills.TryDequeue(out PvPKillLogEntry entry))
				{
					Interlocked.Decrement(ref _pendingKillCount);
					records.Add(new DbPvPKillsLog
					{
						DateKilled = entry.DateKilled,
						KilledName = entry.KilledName,
						KillerName = entry.KillerName,
						KillerIP = entry.KillerIP,
						KilledIP = entry.KilledIP,
						KilledRealm = entry.KilledRealm,
						KillerRealm = entry.KillerRealm,
						RPReward = entry.RPReward,
						SameIP = entry.SameIP,
						RegionName = entry.RegionName,
						IsInstance = entry.IsInstance
					});
				}

				if (records.Count == 0)
					return;

				if (!GameServer.Database.AddObject(records))
				{
					log.Warn($"Batch insert returned false for {records.Count} PvP kill log records.");
					Requeue(records);
				}
			}
			catch (Exception ex)
			{
				log.Error($"Failed to batch insert {records.Count} PvP kill log records.", ex);
				Requeue(records);
			}
			finally
			{
				Interlocked.Exchange(ref _isFlushing, 0);
			}
		}

		private static void Requeue(IEnumerable<DbPvPKillsLog> records)
		{
			foreach (DbPvPKillsLog record in records)
			{
				if (Interlocked.Increment(ref _pendingKillCount) > MaxPendingKillRecords)
				{
					Interlocked.Decrement(ref _pendingKillCount);
					long dropped = Interlocked.Increment(ref _droppedPendingKillRecords);
					if (dropped == 1 || dropped % 1000 == 0)
						log.Warn($"Dropped {dropped} PvP kill log records because the database queue is full.");
					continue;
				}

				_pendingKills.Enqueue(new PvPKillLogEntry
				{
					DateKilled = record.DateKilled,
					KilledName = record.KilledName,
					KillerName = record.KillerName,
					KillerIP = record.KillerIP,
					KilledIP = record.KilledIP,
					KilledRealm = record.KilledRealm,
					KillerRealm = record.KillerRealm,
					RPReward = record.RPReward,
					SameIP = record.SameIP,
					RegionName = record.RegionName,
					IsInstance = record.IsInstance
				});
			}
		}

		[GameServerStoppedEvent]
		public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
		{
			Shutdown();
		}

		private struct PvPKillLogEntry
		{
			public DateTime DateKilled;
			public string KilledName;
			public string KillerName;
			public string KillerIP;
			public string KilledIP;
			public string KilledRealm;
			public string KillerRealm;
			public int RPReward;
			public bool SameIP;
			public string RegionName;
			public bool IsInstance;
		}

		private abstract class PublicActivityEvent
		{
			[JsonProperty("type")]
			public string Type { get; init; }

			[JsonProperty("id")]
			public string Id { get; init; }

			[JsonProperty("occurredAt")]
			public DateTime OccurredAt { get; init; }
		}

		private sealed class RvrKillFeedEvent : PublicActivityEvent
		{

			[JsonProperty("killer")]
			public RvrKillFeedPlayer Killer { get; init; }

			[JsonProperty("victim")]
			public RvrKillFeedPlayer Victim { get; init; }

			[JsonProperty("zone")]
			public RvrKillFeedZone Zone { get; init; }

			[JsonProperty("realmPoints")]
			public int RealmPoints { get; init; }
		}

		private sealed class LevelUpFeedEvent : PublicActivityEvent
		{
			[JsonProperty("player")]
			public RvrKillFeedPlayer Player { get; init; }

			[JsonProperty("level")]
			public int Level { get; init; }

			[JsonProperty("zone")]
			public RvrKillFeedZone Zone { get; init; }
		}

		private sealed class RvrKillFeedPlayer
		{
			[JsonProperty("name")]
			public string Name { get; init; }

			[JsonProperty("realm")]
			public string Realm { get; init; }
		}

		private sealed class RvrKillFeedZone
		{
			[JsonProperty("id")]
			public ushort Id { get; init; }

			[JsonProperty("name")]
			public string Name { get; init; }
		}
	}
}
