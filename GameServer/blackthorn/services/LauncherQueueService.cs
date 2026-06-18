using BlackthornLauncher;
using DOL.Events;
using DOL.GS.API.Realtime;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DOL.GS
{
    public sealed class LauncherQueueService
    {
        private enum QueueEntryState
        {
            Waiting = 0,
            Ready = 1
        }

        private sealed class QueueEntry
        {
            public string AccountName { get; init; }
            public string Token { get; set; }
            public DateTime LastTouchedUtc { get; set; }
            public DateTime? GrantExpiresAtUtc { get; set; }
            public QueueEntryState State { get; set; }
            public LinkedListNode<string> WaitNode { get; set; }
            public QueueStateUpdateMessage LastPublishedSnapshot { get; set; }
        }

        private sealed class QueueNotification
        {
            public string Token { get; init; }
            public QueueStateUpdateMessage Message { get; init; }
        }

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly object _sync = new();
        private readonly Dictionary<string, QueueEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<string> _waitOrder = new();
        private readonly Timer _maintenanceTimer;

        public static LauncherQueueService Instance { get; } = new();

        private LauncherQueueService()
        {
            _maintenanceTimer = new Timer(_ => RunMaintenance(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
            GameEventMgr.AddHandler(GameClientEvent.Disconnected, OnClientDisconnected);
            GameEventMgr.AddHandler(GameClientEvent.StateChanged, OnClientStateChanged);
        }

        public QueueStateUpdateMessage RequestAdmission(string accountName, string token, bool bypassQueue)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return CreateEmptySnapshot();
            }

            QueueStateUpdateMessage snapshot;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                RemoveStaleEntriesUnsafe();

                if (bypassQueue || !IsQueueEnabled)
                {
                    RemoveEntryUnsafe(accountName);
                    snapshot = bypassQueue ? CreateBypassSnapshotUnsafe(token) : CreateFreeSnapshotUnsafe(token);
                }
                else
                {
                    QueueEntry entry = GetOrCreateEntryUnsafe(accountName, token);
                    entry.Token = token;
                    entry.LastTouchedUtc = DateTime.UtcNow;

                    if (entry.State == QueueEntryState.Ready && entry.GrantExpiresAtUtc > DateTime.UtcNow)
                    {
                        snapshot = CreateSnapshotUnsafe(entry, token);
                    }
                    else if (HasImmediateCapacityUnsafe())
                    {
                        GrantEntryUnsafe(entry);
                        snapshot = CreateSnapshotUnsafe(entry, token);
                    }
                    else
                    {
                        EnsureWaitingUnsafe(entry);
                        PromoteWaitingUnsafe();
                        snapshot = CreateSnapshotUnsafe(entry, token);
                    }
                }
            }

            PublishNotifications(BuildNotifications());
            return snapshot;
        }

        public QueueStateUpdateMessage GetSnapshot(string accountName, string token)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return CreateEmptySnapshot();
            }

            QueueStateUpdateMessage snapshot;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                RemoveStaleEntriesUnsafe();

                if (_entries.TryGetValue(accountName, out QueueEntry entry))
                {
                    entry.Token = token;
                    entry.LastTouchedUtc = DateTime.UtcNow;
                    PromoteWaitingUnsafe();
                    snapshot = CreateSnapshotUnsafe(entry, token);
                }
                else
                {
                    snapshot = CreateFreeSnapshotUnsafe(token);
                }
            }

            return snapshot;
        }

        public void Leave(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return;
            }

            lock (_sync)
            {
                RemoveEntryUnsafe(accountName);
                PromoteWaitingUnsafe();
            }

            PublishNotifications(BuildNotifications());
        }

		public bool CanAttemptLogin(string accountName, bool bypassQueue)
		{
            if (bypassQueue)
            {
                return true;
            }

			if (!IsQueueEnabled)
			{
				return Properties.MAX_PLAYERS < 0 || GetEffectiveClientCount() < Properties.MAX_PLAYERS;
			}

            if (string.IsNullOrWhiteSpace(accountName))
            {
                return HasImmediateCapacity();
            }

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                RemoveStaleEntriesUnsafe();

                if (_entries.TryGetValue(accountName, out QueueEntry entry) &&
                    entry.State == QueueEntryState.Ready &&
                    entry.GrantExpiresAtUtc > DateTime.UtcNow)
                {
                    return true;
                }

                return HasImmediateCapacityUnsafe();
            }
        }

        public bool TryAuthorizeLogin(string accountName, bool bypassQueue)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return !IsQueueEnabled || HasImmediateCapacity();
            }

            bool authorized;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                RemoveStaleEntriesUnsafe();

				if (bypassQueue)
				{
					RemoveEntryUnsafe(accountName);
					authorized = true;
				}
				else if (!IsQueueEnabled)
				{
					RemoveEntryUnsafe(accountName);
					authorized = Properties.MAX_PLAYERS < 0 || GetEffectiveClientCount() < Properties.MAX_PLAYERS;
				}
                else if (_entries.TryGetValue(accountName, out QueueEntry entry) &&
                    entry.State == QueueEntryState.Ready &&
                    entry.GrantExpiresAtUtc > DateTime.UtcNow)
                {
                    RemoveEntryUnsafe(accountName);
                    authorized = true;
                }
                else if (HasImmediateCapacityUnsafe())
                {
                    RemoveEntryUnsafe(accountName);
                    authorized = true;
                }
                else
                {
                    authorized = false;
                }

                PromoteWaitingUnsafe();
            }

            PublishNotifications(BuildNotifications());
            return authorized;
        }

        public void NotifyLauncherConnected(string accountName, string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            QueueStateUpdateMessage snapshot = GetSnapshot(accountName, token);
            _ = LauncherSignalRNotifier.NotifyQueueStateUpdatedAsync(token, snapshot);

            lock (_sync)
            {
                if (_entries.TryGetValue(accountName, out QueueEntry entry))
                {
                    entry.LastPublishedSnapshot = CloneSnapshot(snapshot);
                }
            }
        }

        public QueueAdminStatus GetAdminStatus()
        {
            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                RemoveStaleEntriesUnsafe();
                PromoteWaitingUnsafe();

                DateTime now = DateTime.UtcNow;
                return new QueueAdminStatus
                {
                    QueueEnabled = IsQueueEnabled,
                    MaxPlayers = Properties.MAX_PLAYERS,
                    ActiveClients = GetEffectiveClientCount(),
                    QueuedPlayers = _entries.Values.Count(entry => entry.State == QueueEntryState.Waiting),
                    ReadyPlayers = _entries.Values.Count(entry => entry.State == QueueEntryState.Ready && entry.GrantExpiresAtUtc > now),
                    TotalEntries = _entries.Count
                };
            }
        }

		public void SetQueueEnabled(bool enabled)
		{
			List<QueueNotification> notifications;

			if (!ServerProperties.Properties.TrySetPropertyValue("enable_login_queue", enabled))
			{
				log.Error($"Failed to persist enable_login_queue change to {enabled}");
				return;
			}

			lock (_sync)
			{
				if (!enabled && _entries.Count > 0)
				{
					notifications = _entries.Values
                        .Where(entry => !string.IsNullOrWhiteSpace(entry.Token))
                        .Select(entry => new QueueNotification
                        {
                            Token = entry.Token,
                            Message = new QueueStateUpdateMessage
                            {
                                QueueEnabled = false,
                                InQueue = false,
                                ReadyToEnter = false,
                                Position = 0,
                                WaitingCount = 0,
                    ActiveClients = GetEffectiveClientCount(),
                                Capacity = Properties.MAX_PLAYERS,
                                GrantExpiresAtUtc = null
                            }
                        })
                        .ToList();

                    foreach (QueueEntry entry in _entries.Values)
                    {
                        entry.State = QueueEntryState.Waiting;
                        entry.GrantExpiresAtUtc = null;
                        entry.WaitNode = null;
                    }

                    _entries.Clear();
                    _waitOrder.Clear();
                    goto publish;
                }

                PromoteWaitingUnsafe();
                notifications = BuildNotificationsUnsafe();
            }

        publish:
            PublishNotifications(notifications);
        }

		public void SetMaxPlayers(int maxPlayers)
		{
			List<QueueNotification> notifications;

			if (!ServerProperties.Properties.TrySetPropertyValue("max_players", maxPlayers))
			{
				log.Error($"Failed to persist max_players change to {maxPlayers}");
				return;
			}

			lock (_sync)
			{
				PromoteWaitingUnsafe();
				notifications = BuildNotificationsUnsafe();
			}

            PublishNotifications(notifications);
        }

        private void RunMaintenance()
        {
            try
            {
                lock (_sync)
                {
                    PruneExpiredGrantsUnsafe();
                    RemoveStaleEntriesUnsafe();
                    PromoteWaitingUnsafe();
                }

                PublishNotifications(BuildNotifications());
            }
            catch (Exception ex)
            {
                log.Error("Launcher queue maintenance failed", ex);
            }
        }

        private void OnClientDisconnected(DOLEvent e, object sender, EventArgs args)
        {
            RunMaintenance();
        }

        private void OnClientStateChanged(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GameClient client &&
                client.ClientState is GameClient.eClientState.CharScreen or GameClient.eClientState.Disconnected)
            {
                RunMaintenance();
            }
        }

        private bool HasImmediateCapacity()
        {
            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                RemoveStaleEntriesUnsafe();
                return HasImmediateCapacityUnsafe();
            }
        }

		private bool HasImmediateCapacityUnsafe()
		{
			if (Properties.MAX_PLAYERS < 0)
			{
				return true;
			}

            int reserved = _entries.Values.Count(entry =>
                entry.State == QueueEntryState.Ready &&
                entry.GrantExpiresAtUtc > DateTime.UtcNow);

            return GetEffectiveClientCount() + reserved < Properties.MAX_PLAYERS;
		}

        private QueueEntry GetOrCreateEntryUnsafe(string accountName, string token)
        {
            if (_entries.TryGetValue(accountName, out QueueEntry existing))
            {
                return existing;
            }

            QueueEntry entry = new()
            {
                AccountName = accountName,
                Token = token,
                LastTouchedUtc = DateTime.UtcNow,
                State = QueueEntryState.Waiting
            };

            _entries[accountName] = entry;
            return entry;
        }

        private void EnsureWaitingUnsafe(QueueEntry entry)
        {
            entry.State = QueueEntryState.Waiting;
            entry.GrantExpiresAtUtc = null;

            if (entry.WaitNode == null)
            {
                entry.WaitNode = _waitOrder.AddLast(entry.AccountName);
            }
        }

        private void GrantEntryUnsafe(QueueEntry entry)
        {
            if (entry.WaitNode != null)
            {
                _waitOrder.Remove(entry.WaitNode);
                entry.WaitNode = null;
            }

            entry.State = QueueEntryState.Ready;
            entry.GrantExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(15, Properties.LOGIN_QUEUE_GRANT_SECONDS));
            entry.LastTouchedUtc = DateTime.UtcNow;
        }

        private void PromoteWaitingUnsafe()
        {
            if (!IsQueueEnabled)
            {
                return;
            }

            while (_waitOrder.First != null && HasImmediateCapacityUnsafe())
            {
                string accountName = _waitOrder.First.Value;
                if (!_entries.TryGetValue(accountName, out QueueEntry entry))
                {
                    _waitOrder.RemoveFirst();
                    continue;
                }

                GrantEntryUnsafe(entry);
            }
        }

        private void PruneExpiredGrantsUnsafe()
        {
            DateTime now = DateTime.UtcNow;
            foreach (QueueEntry entry in _entries.Values.ToList())
            {
                if (entry.State == QueueEntryState.Ready && entry.GrantExpiresAtUtc <= now)
                {
                    entry.State = QueueEntryState.Waiting;
                    entry.GrantExpiresAtUtc = null;
                    if (entry.WaitNode == null)
                    {
                        entry.WaitNode = _waitOrder.AddFirst(entry.AccountName);
                    }
                }
            }
        }

        private void RemoveStaleEntriesUnsafe()
        {
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-Math.Max(30, Properties.LOGIN_QUEUE_STALE_SECONDS));

            foreach (QueueEntry entry in _entries.Values.ToList())
            {
                bool hasLauncherConnection = !string.IsNullOrWhiteSpace(entry.Token) && BlackthornWebSocket.HasActiveLauncherConnection(entry.Token);
                if (hasLauncherConnection || entry.LastTouchedUtc >= cutoff)
                {
                    continue;
                }

                RemoveEntryUnsafe(entry.AccountName);
            }
        }

        private void RemoveEntryUnsafe(string accountName)
        {
            if (!_entries.TryGetValue(accountName, out QueueEntry entry))
            {
                return;
            }

            if (entry.WaitNode != null)
            {
                _waitOrder.Remove(entry.WaitNode);
                entry.WaitNode = null;
            }

            _entries.Remove(accountName);
        }

        private List<QueueNotification> BuildNotifications()
        {
            lock (_sync)
            {
                return BuildNotificationsUnsafe();
            }
        }

        private List<QueueNotification> BuildNotificationsUnsafe()
        {
            List<QueueNotification> notifications = new(_entries.Count);

            foreach (QueueEntry entry in _entries.Values)
            {
                if (string.IsNullOrWhiteSpace(entry.Token))
                {
                    continue;
                }

                QueueStateUpdateMessage snapshot = CreateSnapshotUnsafe(entry, entry.Token);
                if (SnapshotsEqual(entry.LastPublishedSnapshot, snapshot))
                {
                    continue;
                }

                entry.LastPublishedSnapshot = CloneSnapshot(snapshot);
                notifications.Add(new QueueNotification
                {
                    Token = entry.Token,
                    Message = snapshot
                });
            }

            return notifications;
        }

        private QueueStateUpdateMessage CreateSnapshotUnsafe(QueueEntry entry, string token)
        {
            if (entry == null)
            {
                return CreateFreeSnapshotUnsafe(token);
            }

            return new QueueStateUpdateMessage
            {
                QueueEnabled = IsQueueEnabled,
                InQueue = entry.State == QueueEntryState.Waiting,
                ReadyToEnter = entry.State == QueueEntryState.Ready,
                Position = entry.State == QueueEntryState.Waiting ? GetQueuePositionUnsafe(entry.AccountName) : 0,
                WaitingCount = _waitOrder.Count,
                                ActiveClients = GetEffectiveClientCount(),
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = entry.GrantExpiresAtUtc,
            };
        }

        private QueueStateUpdateMessage CreateFreeSnapshotUnsafe(string token)
        {
            return new QueueStateUpdateMessage
            {
                QueueEnabled = IsQueueEnabled,
                InQueue = false,
                ReadyToEnter = HasImmediateCapacityUnsafe(),
                Position = 0,
                WaitingCount = _waitOrder.Count,
                ActiveClients = GetEffectiveClientCount(),
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = null,
            };
        }

        private QueueStateUpdateMessage CreateBypassSnapshotUnsafe(string token)
        {
            return new QueueStateUpdateMessage
            {
                QueueEnabled = IsQueueEnabled,
                InQueue = false,
                ReadyToEnter = true,
                Position = 0,
                WaitingCount = _waitOrder.Count,
                ActiveClients = GetEffectiveClientCount(),
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = null,
            };
        }

		private static QueueStateUpdateMessage CreateEmptySnapshot()
		{
			return new QueueStateUpdateMessage
			{
				QueueEnabled = IsQueueEnabled,
				InQueue = false,
				ReadyToEnter = false,
				Position = 0,
                WaitingCount = 0,
                ActiveClients = GetEffectiveClientCount(),
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = null
            };
        }

        private int GetQueuePositionUnsafe(string accountName)
        {
            int position = 1;
            for (LinkedListNode<string> node = _waitOrder.First; node != null; node = node.Next)
            {
                if (string.Equals(node.Value, accountName, StringComparison.OrdinalIgnoreCase))
                {
                    return position;
                }

                position++;
            }

            return 0;
        }

        private static void PublishNotifications(IEnumerable<QueueNotification> notifications)
        {
            foreach (QueueNotification notification in notifications)
            {
                _ = LauncherSignalRNotifier.NotifyQueueStateUpdatedAsync(notification.Token, notification.Message);
            }
        }

        private static bool SnapshotsEqual(QueueStateUpdateMessage left, QueueStateUpdateMessage right)
        {
            if (left == null || right == null)
            {
                return left == right;
            }

            return left.QueueEnabled == right.QueueEnabled &&
                left.InQueue == right.InQueue &&
                left.ReadyToEnter == right.ReadyToEnter &&
                left.Position == right.Position &&
                left.WaitingCount == right.WaitingCount &&
                left.ActiveClients == right.ActiveClients &&
                left.Capacity == right.Capacity &&
                left.GrantExpiresAtUtc == right.GrantExpiresAtUtc;
        }

        private static QueueStateUpdateMessage CloneSnapshot(QueueStateUpdateMessage snapshot)
        {
            if (snapshot == null)
            {
                return null;
            }

            return new QueueStateUpdateMessage
            {
                QueueEnabled = snapshot.QueueEnabled,
                InQueue = snapshot.InQueue,
                ReadyToEnter = snapshot.ReadyToEnter,
                Position = snapshot.Position,
                WaitingCount = snapshot.WaitingCount,
                ActiveClients = snapshot.ActiveClients,
                Capacity = snapshot.Capacity,
                GrantExpiresAtUtc = snapshot.GrantExpiresAtUtc
            };
        }

		private static bool IsQueueEnabled => Properties.ENABLE_LOGIN_QUEUE;

		private static bool CountsTowardsCapacity(GameClient client, object _)
		{
			return client?.Account != null &&
				client.Account.PrivLevel <= 1 &&
				!client.Account.IsTester;
		}

		private static int GetEffectiveClientCount()
		{
			return ClientService.Instance.GetClients<object>(CountsTowardsCapacity, null).Count;
		}
    }

    public sealed class QueueAdminStatus
    {
        public bool QueueEnabled { get; set; }
        public int MaxPlayers { get; set; }
        public int ActiveClients { get; set; }
        public int QueuedPlayers { get; set; }
        public int ReadyPlayers { get; set; }
        public int TotalEntries { get; set; }
    }
}
