using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS.Services
{
	public static class PvPKillLogService
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly ConcurrentQueue<PvPKillLogEntry> _pendingKills = new();

		private const int FlushIntervalMs = 60000;
		private const int MaxBatchSize = 250;

		private static Timer _flushTimer;
		private static int _isFlushing;

		public static bool Init()
		{
			if (_flushTimer != null)
				return true;

			_flushTimer = new Timer(FlushPendingKills, null, FlushIntervalMs, FlushIntervalMs);
			log.Info("PvPKillLogService initialized");
			return true;
		}

		public static void Shutdown()
		{
			Timer timer = Interlocked.Exchange(ref _flushTimer, null);
			timer?.Change(Timeout.Infinite, Timeout.Infinite);
			timer?.Dispose();

			FlushPendingKills();
		}

		public static void RecordKill(GamePlayer killedPlayer, GamePlayer killerPlayer, int rpReward)
		{
			if (killedPlayer == null || killerPlayer == null)
				return;

			string killedIP = killedPlayer.Client?.TcpEndpointAddress ?? string.Empty;
			string killerIP = killerPlayer.Client?.TcpEndpointAddress ?? string.Empty;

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

		private static void FlushPendingKills(object _ = null)
		{
			if (_pendingKills.IsEmpty || Interlocked.Exchange(ref _isFlushing, 1) == 1)
				return;

			List<DbPvPKillsLog> records = new();

			try
			{
				while (records.Count < MaxBatchSize && _pendingKills.TryDequeue(out PvPKillLogEntry entry))
				{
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
	}
}
