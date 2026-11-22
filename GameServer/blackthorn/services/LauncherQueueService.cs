using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.API.Realtime;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
            public bool IsReconnectReservation { get; set; }
            public LinkedListNode<string> WaitNode { get; set; }
            public int QueuePosition { get; set; }
            public long ReadySequence { get; set; }
            public QueueStateUpdateMessage LastPublishedSnapshot { get; set; }
        }

        private sealed class QueueNotification
        {
            public string AccountName { get; init; }
            public string Token { get; init; }
            public QueueStateUpdateMessage Message { get; set; }
            public bool IsQueueReset { get; init; }

            // Set when the entry was dropped for being stale. The launcher may still be showing a
            // queue position, so it is told the entry is gone once it is reachable again.
            public bool IsStaleRemoval { get; init; }
            public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
        }

        private readonly struct DisconnectClassification
        {
            public bool IsLinkDeath { get; }
            public DateTime DetectedAtUtc { get; }

            public DisconnectClassification(bool isLinkDeath, DateTime detectedAtUtc)
            {
                IsLinkDeath = isLinkDeath;
                DetectedAtUtc = detectedAtUtc;
            }
        }

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly object _sync = new();
        private readonly Dictionary<string, QueueEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<string> _waitOrder = new();
        private readonly Timer _maintenanceTimer;
        private readonly HashSet<string> _activeLoginAdmissions = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _queueNotificationsInFlight = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, QueueNotification> _queueResetNotifications = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _loginAdmissionExpirations = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _reconnectReservations = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _reconnectLoginAdmissions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<GameClient, DisconnectClassification> _disconnectClassifications = new();
        private readonly List<string> _expiredLoginAdmissionAccounts = new();
        private readonly List<string> _expiredReconnectReservationAccounts = new();
        private readonly List<GameClient> _expiredDisconnectClassifications = new();
        private readonly List<string> _staleAccountNames = new();
        private long _nextReadySequence;
        private int _maintenanceRunning;

        public static LauncherQueueService Instance { get; } = new();

        public static bool IsQueueBypassAccount(DbAccount account)
        {
            return IsQueueBypassPrivilege(account?.PrivLevel);
        }

        public static bool IsQueueBypassPrivilege(int? privilegeLevel)
        {
            return privilegeLevel.GetValueOrDefault() > 1;
        }

        public static bool IsQueueBypassPrivilege(uint? privilegeLevel)
        {
            return privilegeLevel.GetValueOrDefault() > 1;
        }

        private LauncherQueueService()
        {
            _maintenanceTimer = new Timer(_ => RunMaintenance(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
            GameEventMgr.AddHandler(GameClientEvent.Disconnected, OnClientDisconnected);
            GameEventMgr.AddHandler(GameClientEvent.StateChanged, OnClientStateChanged);
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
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
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                RevalidateReadyEntriesUnsafe();
                _queueResetNotifications.Remove(accountName);

                if (bypassQueue || !IsQueueEnabled)
                {
                    RemoveEntryUnsafe(accountName);
                    RemoveReconnectAdmissionUnsafe(accountName);
                    snapshot = bypassQueue ? CreateBypassSnapshotUnsafe(token) : CreateFreeSnapshotUnsafe(token);
                }
                else
                {
                    DateTime now = DateTime.UtcNow;
                    QueueEntry entry;

                    if (TryTakeReconnectReservationUnsafe(accountName, now, out DateTime reservationExpiresAtUtc))
                    {
                        RemoveEntryUnsafe(accountName);
                        entry = GetOrCreateEntryUnsafe(accountName, token);
                        entry.Token = token;
                        entry.LastTouchedUtc = now;
                        GrantEntryUnsafe(entry, reservationExpiresAtUtc, true);
                        snapshot = CreateSnapshotUnsafe(entry, token);
                    }
                    else
                    {
                        entry = GetOrCreateEntryUnsafe(accountName, token);
                        entry.Token = token;
                        entry.LastTouchedUtc = now;
                        PromoteWaitingUnsafe();
                        UpdateWaitingPositionsUnsafe();

                        if (entry.State == QueueEntryState.Ready && entry.GrantExpiresAtUtc > now)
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
            }

            PublishNotifications(BuildNotifications());
            return snapshot;
        }

        public QueueStateUpdateMessage GetSnapshot(string accountName, string token, bool bypassQueue = false)
        {
			if (bypassQueue)
            {
                return RequestAdmission(accountName, token, bypassQueue: true);
            }

            return GetSnapshotInternal(accountName, token, publishPromotions: true);
        }

        private QueueStateUpdateMessage GetSnapshotInternal(string accountName, string token, bool publishPromotions)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return CreateEmptySnapshot();
            }

            QueueStateUpdateMessage snapshot;
            List<QueueNotification> notifications = null;
            bool promoted;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                bool stateChanged = RevalidateReadyEntriesUnsafe();
                promoted = PromoteWaitingUnsafe();

                if (_entries.TryGetValue(accountName, out QueueEntry entry))
                {
                    entry.Token = token;
                    entry.LastTouchedUtc = DateTime.UtcNow;
                    UpdateWaitingPositionsUnsafe();
                    snapshot = CreateSnapshotUnsafe(entry, token);

                    if (publishPromotions && (promoted || stateChanged))
                    {
                        notifications = BuildNotificationsUnsafe();
                    }
                }
                else if (!IsQueueEnabled)
                {
                    snapshot = CreateFreeSnapshotUnsafe(token);
                }
                else if (TryGetReconnectReservationUnsafe(accountName, DateTime.UtcNow, out DateTime reservationExpiresAtUtc) &&
                    CanUseReconnectReservationUnsafe(accountName, DateTime.UtcNow))
                {
                    snapshot = CreateReconnectReservationSnapshotUnsafe(token, reservationExpiresAtUtc);
                }
                else
                {
                    snapshot = CreateNotAdmittedSnapshotUnsafe(token);
                }

                if (publishPromotions && !snapshot.InQueue && !snapshot.ReadyToEnter &&
                    _queueResetNotifications.TryGetValue(accountName, out QueueNotification pendingReset) &&
                    pendingReset.IsStaleRemoval)
                {
                    _queueResetNotifications.Remove(accountName);
                }
            }

            PublishNotifications(notifications);
            return snapshot;
        }

        public QueueStateUpdateMessage Leave(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return CreateEmptySnapshot();
            }

            QueueStateUpdateMessage snapshot;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveEntryUnsafe(accountName);
                RemoveReconnectAdmissionUnsafe(accountName);
                PromoteWaitingUnsafe();
                snapshot = CreateLeftSnapshotUnsafe();
            }

            PublishNotifications(BuildNotifications());
            return snapshot;
        }

		public bool CanAttemptLogin(string accountName, bool bypassQueue)
        {
            if (bypassQueue)
            {
                if (!string.IsNullOrWhiteSpace(accountName))
                {
                    lock (_sync)
                    {
                        RemoveEntryUnsafe(accountName);
                        RemoveReconnectAdmissionUnsafe(accountName);
                    }
                }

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

            List<QueueNotification> notifications = null;
            bool allowed;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                bool stateChanged = RevalidateReadyEntriesUnsafe();
                bool promoted = PromoteWaitingUnsafe();

                if (_activeLoginAdmissions.Contains(accountName))
                {
                    allowed = true;
                }
                else if (TryGetReconnectReservationUnsafe(accountName, DateTime.UtcNow, out _) &&
                    TryConsumeReconnectReservationForLoginUnsafe(accountName))
                {
                    allowed = true;
                    promoted = true;
                }
                else if (_entries.TryGetValue(accountName, out QueueEntry entry) &&
                    entry.State == QueueEntryState.Ready &&
                    entry.GrantExpiresAtUtc > DateTime.UtcNow)
                {
                    int previousAdmissionCount = _activeLoginAdmissions.Count;
                    allowed = TryReserveLoginAdmissionUnsafe(accountName, reservedPlayerSlotsToRelease: 1);
                    if (!allowed)
                    {
                        stateChanged |= RequeueReadyEntryUnsafe(entry);
                    }
                    if (allowed && entry.IsReconnectReservation)
                    {
                        TrackReconnectLoginAdmissionUnsafe(entry);
                        promoted = true;
                    }
                    promoted |= previousAdmissionCount != _activeLoginAdmissions.Count;
                }
                else if (_waitOrder.First == null && HasImmediateCapacityUnsafe())
                {
                    int previousAdmissionCount = _activeLoginAdmissions.Count;
                    allowed = TryReserveLoginAdmissionUnsafe(accountName);
                    promoted |= previousAdmissionCount != _activeLoginAdmissions.Count;
                }
                else
                {
                    allowed = false;
                }

                if (promoted || stateChanged)
                {
                    notifications = BuildNotificationsUnsafe();
                }
            }

            PublishNotifications(notifications);
            return allowed;
        }

        public bool TryAuthorizeLogin(string accountName, bool bypassQueue)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return bypassQueue || !IsQueueEnabled || HasImmediateCapacity();
            }

            bool authorized;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                RevalidateReadyEntriesUnsafe();

				if (bypassQueue)
				{
					RemoveEntryUnsafe(accountName);
					RemoveReconnectAdmissionUnsafe(accountName);
					authorized = true;
				}
                else if (!IsQueueEnabled)
                {
					RemoveEntryUnsafe(accountName);
					authorized = Properties.MAX_PLAYERS < 0 || GetEffectiveClientCount() < Properties.MAX_PLAYERS;
				}
                else if (_activeLoginAdmissions.Contains(accountName))
                {
                    RemoveEntryUnsafe(accountName);
                    authorized = true;
                }
                else if (TryGetReconnectReservationUnsafe(accountName, DateTime.UtcNow, out _) &&
                    TryConsumeReconnectReservationForLoginUnsafe(accountName))
                {
                    RemoveEntryUnsafe(accountName);
                    authorized = true;
                }
                else
                {
                    // Promote the FIFO head before allowing any unqueued/direct login
                    // to use currently available admission capacity.
                    PromoteWaitingUnsafe();

                    if (_entries.TryGetValue(accountName, out QueueEntry entry) &&
                        entry.State == QueueEntryState.Ready &&
                        entry.GrantExpiresAtUtc > DateTime.UtcNow)
                    {
                        authorized = TryReserveLoginAdmissionUnsafe(accountName, reservedPlayerSlotsToRelease: 1);
                        if (!authorized)
                        {
                            RequeueReadyEntryUnsafe(entry);
                        }
                        if (authorized)
                        {
                            if (entry.IsReconnectReservation)
                            {
                                TrackReconnectLoginAdmissionUnsafe(entry);
                            }

                            RemoveEntryUnsafe(accountName);
                        }
                    }
                    else if (_waitOrder.First == null && HasImmediateCapacityUnsafe())
                    {
                        authorized = TryReserveLoginAdmissionUnsafe(accountName);
                        if (authorized)
                        {
                            RemoveEntryUnsafe(accountName);
                        }
                    }
                    else
                    {
                        authorized = false;
                    }
                }

                PromoteWaitingUnsafe();
            }

            PublishNotifications(BuildNotifications());
            return authorized;
        }

        public void ReleaseLoginAdmission(string accountName, bool preserveReconnectReservation = false)
        {
            if (string.IsNullOrWhiteSpace(accountName))
            {
                return;
            }

            lock (_sync)
            {
                PruneExpiredReconnectReservationsUnsafe();
                bool stateChanged = RemoveLoginAdmissionUnsafe(accountName);

                if (preserveReconnectReservation &&
                    _reconnectLoginAdmissions.TryGetValue(accountName, out DateTime reconnectExpiresAtUtc))
                {
                    RemoveEntryUnsafe(accountName);
                    _reconnectLoginAdmissions.Remove(accountName);
                    if (reconnectExpiresAtUtc > DateTime.UtcNow)
                    {
                        _reconnectReservations[accountName] = reconnectExpiresAtUtc;
                        stateChanged = true;
                    }
                }
                else if (!preserveReconnectReservation)
                {
                    stateChanged |= _reconnectLoginAdmissions.Remove(accountName);
                    stateChanged |= _reconnectReservations.Remove(accountName);
                }

                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                stateChanged |= PromoteWaitingUnsafe();

                if (!stateChanged)
                {
                    return;
                }
            }

            PublishNotifications(BuildNotifications());
        }

        public void NotifyLauncherConnected(string accountName, string token, int? privilegeLevel)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            // Connecting SignalR is not queue admission. Only restore a state
            // that was already created by /queue/enter; a fresh launcher session
            // must wait until the user explicitly presses Play/Enter the Realm.
            QueueStateUpdateMessage snapshot = GetSnapshotInternal(accountName, token, publishPromotions: false);
            if (snapshot.QueueEnabled && (snapshot.InQueue || snapshot.ReadyToEnter))
            {
                PublishNotifications(new List<QueueNotification>
                {
                    new QueueNotification
                    {
                        AccountName = accountName,
                        Token = token,
                        Message = snapshot
                    }
                });
            }
        }

        public QueueStateUpdateMessage RefreshLauncherQueueState(string accountName, string token)
        {
            if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(token))
            {
                return CreateEmptySnapshot();
            }

            return GetSnapshotInternal(accountName, token, publishPromotions: true);
        }

        public QueueAdminStatus GetAdminStatus()
        {
            QueueAdminStatus status;
            List<QueueNotification> notifications;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                bool promoted = PromoteWaitingUnsafe();

                DateTime now = DateTime.UtcNow;
                int queuedPlayers = 0;
                int readyPlayers = IsQueueEnabled ? _reconnectReservations.Count : 0;
                int reservedPlayerSlots = IsQueueEnabled ? CountReservedPlayerSlotsUnsafe(now) : 0;

                foreach (QueueEntry entry in _entries.Values)
                {
                    if (entry.State == QueueEntryState.Waiting &&
                        !_activeLoginAdmissions.Contains(entry.AccountName))
                    {
                        queuedPlayers++;
                    }
                }

                readyPlayers += CountReadyEntriesUnsafe(now);

                status = new QueueAdminStatus
                {
                    QueueEnabled = IsQueueEnabled,
                    MaxPlayers = Properties.MAX_PLAYERS,
                    ActiveClients = GetEffectiveClientCount(),
                    QueuedPlayers = queuedPlayers,
                    ReadyPlayers = readyPlayers,
                    LoggingInPlayers = GetActiveLoginAdmissionsUnsafe(),
                    ReservedPlayerSlots = reservedPlayerSlots,
                    WaitListNodes = _waitOrder.Count
                };

                notifications = promoted ? BuildNotificationsUnsafe() : null;
            }

            PublishNotifications(notifications);
            return status;
        }

		public void SetQueueEnabled(bool enabled)
		{
			List<QueueNotification> notifications = null;

			if (!ServerProperties.Properties.TrySetPropertyValue("enable_login_queue", enabled))
			{
				log.Error($"Failed to persist enable_login_queue change to {enabled}");
				return;
			}

			lock (_sync)
			{
				PruneExpiredGrantsUnsafe();
				PruneExpiredReconnectReservationsUnsafe();

				if (!enabled)
				{
					_reconnectReservations.Clear();
					_reconnectLoginAdmissions.Clear();
					_activeLoginAdmissions.Clear();
					_loginAdmissionExpirations.Clear();
					_disconnectClassifications.Clear();
				}

				if (!enabled && _entries.Count > 0)
				{
                    int activeClients = GetEffectiveClientCount();
                    notifications = null;

                    foreach (QueueEntry entry in _entries.Values)
                    {
                        if (string.IsNullOrWhiteSpace(entry.Token))
                        {
                            continue;
                        }

                        notifications ??= new List<QueueNotification>();
                        QueueNotification notification = new QueueNotification
                        {
                            AccountName = entry.AccountName,
                            Token = entry.Token,
                            Message = new QueueStateUpdateMessage
                            {
                                QueueEnabled = false,
                                InQueue = false,
                                ReadyToEnter = false,
                                Position = 0,
                                WaitingCount = 0,
                                ActiveLoginAdmissions = 0,
                                LoginAdmissionCapacity = 0,
                                ActiveClients = activeClients,
                                Capacity = Properties.MAX_PLAYERS,
                                GrantExpiresAtUtc = null
                            },
                            IsQueueReset = true
                        };

                        _queueResetNotifications[entry.AccountName] = notification;
                        if (_queueNotificationsInFlight.Add(entry.AccountName))
                        {
                            notifications.Add(notification);
                        }
                    }

                    _entries.Clear();
                    _waitOrder.Clear();
                }

                if (enabled)
                {
                    UpdateQueueResetNotificationsForEnabledStateUnsafe();
                    PromoteWaitingUnsafe();
                    notifications = BuildNotificationsUnsafe();
                }
                else
                {
                    notifications ??= BuildNotificationsUnsafe();
                }
            }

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
				PruneExpiredGrantsUnsafe();
				PruneExpiredReconnectReservationsUnsafe();
				RemoveStaleEntriesUnsafe();
				RevalidateReadyEntriesUnsafe();
				PromoteWaitingUnsafe();
				notifications = BuildNotificationsUnsafe();
			}

            PublishNotifications(notifications);
        }

        public bool SetIntegerQueueProperty(string propertyName, int value)
        {
            if (!Properties.TrySetPropertyValue(propertyName, value))
            {
                log.Error($"Failed to persist queue property {propertyName} change to {value}");
                return false;
            }

            List<QueueNotification> notifications;

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                RevalidateReadyEntriesUnsafe();
                PromoteWaitingUnsafe();
                notifications = BuildNotificationsUnsafe();
            }

            PublishNotifications(notifications);
            return true;
        }

        private void RunMaintenance()
        {
            if (Interlocked.Exchange(ref _maintenanceRunning, 1) != 0)
            {
                return;
            }

            try
            {
                lock (_sync)
                {
                    PruneExpiredGrantsUnsafe();
                    PruneExpiredReconnectReservationsUnsafe();
                    RemoveStaleEntriesUnsafe();
                    RevalidateReadyEntriesUnsafe();
                    PromoteWaitingUnsafe();
                }

                PublishNotifications(BuildNotifications());
            }
            catch (Exception ex)
            {
                log.Error("Launcher queue maintenance failed", ex);
            }
            finally
            {
                Volatile.Write(ref _maintenanceRunning, 0);
            }
        }

        private void OnClientDisconnected(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GameClient client)
            {
                HandleClientDisconnected(client);
            }
        }

        private void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (!IsQueueEnabled || sender is not GamePlayer player || player.Client?.Account == null)
            {
                return;
            }

            bool isLinkDeath = player.IsLinkDeathTimerRunning ||
                player.Client.ClientState is GameClient.eClientState.Linkdead;

            lock (_sync)
            {
                _disconnectClassifications[player.Client] = new DisconnectClassification(isLinkDeath, DateTime.UtcNow);
            }
        }

        private void OnClientStateChanged(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GameClient client &&
                client.ClientState is GameClient.eClientState.CharScreen)
            {
                ReleaseLoginAdmission(client.Account?.Name);
            }
        }

        private bool HasImmediateCapacity()
        {
            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveStaleEntriesUnsafe();
                return HasImmediateCapacityUnsafe();
            }
        }

		private bool HasImmediateCapacityUnsafe()
		{
			bool queueEnabled = IsQueueEnabled;
            int reservedPlayerSlots = queueEnabled ? CountReservedPlayerSlotsUnsafe(DateTime.UtcNow) : 0;
            int activeClients = Properties.MAX_PLAYERS >= 0 ? GetEffectiveClientCount() : 0;

            return HasImmediateCapacityUnsafe(activeClients, reservedPlayerSlots, queueEnabled);
		}

        private bool HasImmediateCapacityUnsafe(int activeClients, int reservedPlayerSlots, bool queueEnabled)
        {
            int activeAdmissions = queueEnabled ? _activeLoginAdmissions.Count : 0;

            if (queueEnabled && Properties.LOGIN_QUEUE_CONCURRENT_LOGINS >= 0 &&
                activeAdmissions + reservedPlayerSlots >= Properties.LOGIN_QUEUE_CONCURRENT_LOGINS)
            {
                return false;
            }

            if (Properties.MAX_PLAYERS >= 0 &&
                activeClients + reservedPlayerSlots + activeAdmissions >= Properties.MAX_PLAYERS)
            {
                return false;
            }

			if (!queueEnabled || Properties.LOGIN_QUEUE_CONCURRENT_LOGINS < 0)
			{
				return true;
			}

            return _activeLoginAdmissions.Count + reservedPlayerSlots < Properties.LOGIN_QUEUE_CONCURRENT_LOGINS;
        }

        private int CountReadyEntriesUnsafe(DateTime now)
        {
            int count = 0;

            foreach (QueueEntry entry in _entries.Values)
            {
                if (entry.State == QueueEntryState.Ready &&
                    entry.GrantExpiresAtUtc > now &&
                    !_activeLoginAdmissions.Contains(entry.AccountName))
                {
                    count++;
                }
            }

            return count;
        }

        private int CountReservedPlayerSlotsUnsafe(DateTime now)
        {
            return CountReadyEntriesUnsafe(now) + _reconnectReservations.Count;
        }

        private bool TryReserveLoginAdmissionUnsafe(string accountName, int reservedPlayerSlotsToRelease = 0)
        {
            if (!IsQueueEnabled)
            {
                return true;
            }

            if (_activeLoginAdmissions.Contains(accountName))
            {
                _loginAdmissionExpirations[accountName] = GetLoginAdmissionExpiryUtc();
                return true;
            }

            if (!HasLoginAdmissionCapacityUnsafe(reservedPlayerSlotsToRelease))
            {
                return false;
            }

            TrackLoginAdmissionUnsafe(accountName, GetLoginAdmissionExpiryUtc());
            return true;
        }

        private bool HasLoginAdmissionCapacityUnsafe(int reservedPlayerSlotsToRelease)
        {
            int reservedPlayerSlots = CountReservedPlayerSlotsUnsafe(DateTime.UtcNow) - Math.Max(0, reservedPlayerSlotsToRelease);
            if (reservedPlayerSlots < 0)
            {
                reservedPlayerSlots = 0;
            }

            if (Properties.LOGIN_QUEUE_CONCURRENT_LOGINS >= 0 &&
                _activeLoginAdmissions.Count + reservedPlayerSlots >= Properties.LOGIN_QUEUE_CONCURRENT_LOGINS)
            {
                return false;
            }

            if (Properties.MAX_PLAYERS < 0)
            {
                return true;
            }

            return GetEffectiveClientCount() + reservedPlayerSlots + _activeLoginAdmissions.Count < Properties.MAX_PLAYERS;
        }

        private void TrackLoginAdmissionUnsafe(string accountName, DateTime expiresAtUtc)
        {
            _activeLoginAdmissions.Add(accountName);
            _loginAdmissionExpirations[accountName] = expiresAtUtc;
        }

        private static DateTime GetLoginAdmissionExpiryUtc()
        {
            return DateTime.UtcNow.AddSeconds(Math.Max(30, Properties.LOGIN_QUEUE_GRANT_SECONDS));
        }

        private QueueEntry GetOrCreateEntryUnsafe(string accountName, string token)
        {
            if (_entries.TryGetValue(accountName, out QueueEntry existing))
            {
                if (existing.State == QueueEntryState.Waiting && existing.WaitNode == null)
                {
                    EnsureWaitingUnsafe(existing);
                }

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
            EnsureWaitingUnsafe(entry);
            return entry;
        }

        private void EnsureWaitingUnsafe(QueueEntry entry)
        {
            entry.State = QueueEntryState.Waiting;
            entry.GrantExpiresAtUtc = null;
            entry.IsReconnectReservation = false;
            entry.ReadySequence = 0;

            if (entry.WaitNode == null)
            {
                entry.WaitNode = _waitOrder.AddLast(entry.AccountName);
                entry.QueuePosition = _waitOrder.Count;
            }
        }

        private void GrantEntryUnsafe(QueueEntry entry, DateTime? grantExpiresAtUtc = null, bool isReconnectReservation = false)
        {
            if (entry.WaitNode != null)
            {
                _waitOrder.Remove(entry.WaitNode);
                entry.WaitNode = null;
            }

            entry.State = QueueEntryState.Ready;
            entry.GrantExpiresAtUtc = grantExpiresAtUtc ?? DateTime.UtcNow.AddSeconds(Math.Max(15, Properties.LOGIN_QUEUE_GRANT_SECONDS));
            entry.IsReconnectReservation = isReconnectReservation;
            entry.LastTouchedUtc = DateTime.UtcNow;
            entry.QueuePosition = 0;
            entry.ReadySequence = ++_nextReadySequence;
        }

        private bool RequeueReadyEntryUnsafe(QueueEntry entry)
        {
            if (entry == null ||
                entry.State != QueueEntryState.Ready ||
                _activeLoginAdmissions.Contains(entry.AccountName))
            {
                return false;
            }

            EnsureWaitingUnsafe(entry);
            entry.LastTouchedUtc = DateTime.UtcNow;
            return true;
        }

        private bool RevalidateReadyEntriesUnsafe()
        {
            if (!IsQueueEnabled)
            {
                return false;
            }

            DateTime now = DateTime.UtcNow;
            int readyCount = CountReadyEntriesUnsafe(now);
            if (readyCount == 0)
            {
                return false;
            }

            int maximumReadyEntries = int.MaxValue;
            if (Properties.MAX_PLAYERS >= 0)
            {
                maximumReadyEntries = Properties.MAX_PLAYERS -
                    GetEffectiveClientCount() -
                    _activeLoginAdmissions.Count -
                    _reconnectReservations.Count;
            }

            if (Properties.LOGIN_QUEUE_CONCURRENT_LOGINS >= 0)
            {
                int maximumConcurrentReadyEntries = Properties.LOGIN_QUEUE_CONCURRENT_LOGINS -
                    _activeLoginAdmissions.Count -
                    _reconnectReservations.Count;
                maximumReadyEntries = Math.Min(maximumReadyEntries, maximumConcurrentReadyEntries);
            }

            if (maximumReadyEntries < 0)
            {
                maximumReadyEntries = 0;
            }

            int entriesToRequeue = readyCount - maximumReadyEntries;
            if (entriesToRequeue <= 0)
            {
                return false;
            }

            List<QueueEntry> readyEntries = new(readyCount);
            foreach (QueueEntry entry in _entries.Values)
            {
                if (entry.State == QueueEntryState.Ready &&
                    entry.GrantExpiresAtUtc > now &&
                    !_activeLoginAdmissions.Contains(entry.AccountName))
                {
                    readyEntries.Add(entry);
                }
            }

            readyEntries.Sort(static (left, right) => right.ReadySequence.CompareTo(left.ReadySequence));

            bool changed = false;
            int requeued = 0;
            foreach (QueueEntry entry in readyEntries)
            {
                if (requeued >= entriesToRequeue)
                {
                    break;
                }

                changed |= RequeueReadyEntryUnsafe(entry);
                requeued++;
            }

            return changed;
        }

        private bool PromoteWaitingUnsafe()
        {
            bool repaired = RepairWaitingOrderUnsafe();

            if (!IsQueueEnabled || _waitOrder.First == null)
            {
                return repaired;
            }

            bool promoted = false;
            int activeClients = Properties.MAX_PLAYERS >= 0 ? GetEffectiveClientCount() : 0;
            int reservedPlayerSlots = CountReservedPlayerSlotsUnsafe(DateTime.UtcNow);

            while (_waitOrder.First != null && HasImmediateCapacityUnsafe(activeClients, reservedPlayerSlots, true))
            {
                string accountName = _waitOrder.First.Value;
                if (!_entries.TryGetValue(accountName, out QueueEntry entry))
                {
                    _waitOrder.RemoveFirst();
                    continue;
                }

                GrantEntryUnsafe(entry);
                reservedPlayerSlots++;
                promoted = true;
            }

            return promoted || repaired;
        }

        private bool RepairWaitingOrderUnsafe()
        {
            bool repaired = false;

            foreach (QueueEntry entry in _entries.Values)
            {
                if (entry.State == QueueEntryState.Waiting && entry.WaitNode == null)
                {
                    EnsureWaitingUnsafe(entry);
                    repaired = true;
                }
            }

            LinkedListNode<string> node = _waitOrder.First;
            while (node != null)
            {
                LinkedListNode<string> next = node.Next;
                if (!_entries.TryGetValue(node.Value, out QueueEntry entry) ||
                    entry.State != QueueEntryState.Waiting ||
                    entry.WaitNode != node)
                {
                    _waitOrder.Remove(node);
                    if (entry != null && entry.WaitNode == node)
                    {
                        entry.WaitNode = null;
                    }

                    repaired = true;
                }

                node = next;
            }

            return repaired;
        }

        private void PruneExpiredGrantsUnsafe()
        {
            DateTime now = DateTime.UtcNow;
            bool admissionsClosed = IsQueueEnabled && Properties.LOGIN_QUEUE_CONCURRENT_LOGINS == 0;

            foreach (QueueEntry entry in _entries.Values)
            {
                // A runtime capacity change to zero must revoke any grants
                // created before the change. Otherwise RequestAdmission would
                // return the old Ready state before checking capacity.
                if (entry.State == QueueEntryState.Ready &&
                    (entry.GrantExpiresAtUtc <= now || admissionsClosed))
                {
                    entry.State = QueueEntryState.Waiting;
                    entry.GrantExpiresAtUtc = null;
                    entry.IsReconnectReservation = false;
                    if (entry.WaitNode == null)
                    {
                        entry.WaitNode = _waitOrder.AddLast(entry.AccountName);
                    }

                    entry.QueuePosition = 0;
                }
            }
        }

        private void PruneExpiredReconnectReservationsUnsafe()
        {
            DateTime now = DateTime.UtcNow;
            _expiredReconnectReservationAccounts.Clear();

            foreach (KeyValuePair<string, DateTime> reservation in _reconnectReservations)
            {
                if (reservation.Value <= now)
                {
                    _expiredReconnectReservationAccounts.Add(reservation.Key);
                }
            }

            foreach (string accountName in _expiredReconnectReservationAccounts)
            {
                _reconnectReservations.Remove(accountName);
            }

            _expiredReconnectReservationAccounts.Clear();

            _expiredLoginAdmissionAccounts.Clear();
            foreach (KeyValuePair<string, DateTime> admission in _loginAdmissionExpirations)
            {
                if (admission.Value <= now)
                {
                    _expiredLoginAdmissionAccounts.Add(admission.Key);
                }
            }

            foreach (string accountName in _expiredLoginAdmissionAccounts)
            {
                RemoveLoginAdmissionUnsafe(accountName);
                _reconnectLoginAdmissions.Remove(accountName);
            }

            _expiredLoginAdmissionAccounts.Clear();

            foreach (KeyValuePair<string, DateTime> admission in _reconnectLoginAdmissions)
            {
                if (admission.Value <= now)
                {
                    _expiredReconnectReservationAccounts.Add(admission.Key);
                }
            }

            foreach (string accountName in _expiredReconnectReservationAccounts)
            {
                _reconnectLoginAdmissions.Remove(accountName);
                RemoveLoginAdmissionUnsafe(accountName);
            }

            DateTime classificationCutoff = now.AddSeconds(-Math.Max(60, Properties.LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS));
            _expiredDisconnectClassifications.Clear();

            foreach (KeyValuePair<GameClient, DisconnectClassification> classification in _disconnectClassifications)
            {
                if (classification.Value.DetectedAtUtc <= classificationCutoff)
                {
                    _expiredDisconnectClassifications.Add(classification.Key);
                }
            }

            foreach (GameClient client in _expiredDisconnectClassifications)
            {
                _disconnectClassifications.Remove(client);
            }
        }

        private void RemoveStaleEntriesUnsafe()
        {
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-Math.Max(30, Properties.LOGIN_QUEUE_STALE_SECONDS));
            _staleAccountNames.Clear();

            foreach (QueueEntry entry in _entries.Values)
            {
                if (entry.LastTouchedUtc >= cutoff)
                {
                    continue;
                }

                bool hasLauncherConnection = !string.IsNullOrWhiteSpace(entry.Token) && BlackthornWebSocket.HasActiveLauncherConnection(entry.Token);
                if (hasLauncherConnection)
                {
                    continue;
                }

                _staleAccountNames.Add(entry.AccountName);
            }

            foreach (string accountName in _staleAccountNames)
            {
                string token = _entries.TryGetValue(accountName, out QueueEntry staleEntry) ? staleEntry.Token : null;
                RemoveEntryUnsafe(accountName);

                // Nothing else tells the launcher its entry is gone, so it would keep showing
                // its last queue position forever. Deliver a "not queued" state when it is back.
                if (IsQueueEnabled && !string.IsNullOrWhiteSpace(token))
                {
                    _queueResetNotifications[accountName] = new QueueNotification
                    {
                        AccountName = accountName,
                        Token = token,
                        Message = CreateNotAdmittedSnapshotUnsafe(token),
                        IsQueueReset = true,
                        IsStaleRemoval = true
                    };
                }
            }

            PruneStaleRemovalNotificationsUnsafe();
        }

        private void PruneStaleRemovalNotificationsUnsafe()
        {
            if (_queueResetNotifications.Count == 0)
            {
                return;
            }

            DateTime cutoff = DateTime.UtcNow.AddSeconds(-Math.Max(30, Properties.LOGIN_QUEUE_STALE_SECONDS));
            _staleAccountNames.Clear();

            foreach (QueueNotification notification in _queueResetNotifications.Values)
            {
                if (notification.IsStaleRemoval && notification.CreatedAtUtc < cutoff)
                {
                    _staleAccountNames.Add(notification.AccountName);
                }
            }

            foreach (string accountName in _staleAccountNames)
            {
                _queueResetNotifications.Remove(accountName);
            }

            _staleAccountNames.Clear();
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

            entry.QueuePosition = 0;
            _entries.Remove(accountName);
        }

        private void RemoveReconnectAdmissionUnsafe(string accountName)
        {
            _reconnectReservations.Remove(accountName);
            if (_reconnectLoginAdmissions.Remove(accountName))
            {
                RemoveLoginAdmissionUnsafe(accountName);
            }
        }

        private bool RemoveLoginAdmissionUnsafe(string accountName)
        {
            bool removed = _activeLoginAdmissions.Remove(accountName);
            _loginAdmissionExpirations.Remove(accountName);
            return removed;
        }

        private bool TryGetReconnectReservationUnsafe(string accountName, DateTime now, out DateTime expiresAtUtc)
        {
            if (_reconnectReservations.TryGetValue(accountName, out expiresAtUtc) && expiresAtUtc > now)
            {
                return true;
            }

            expiresAtUtc = default;
            return false;
        }

        private bool TryTakeReconnectReservationUnsafe(string accountName, DateTime now, out DateTime expiresAtUtc)
        {
            if (!TryGetReconnectReservationUnsafe(accountName, now, out expiresAtUtc))
            {
                return false;
            }

            if (!CanUseReconnectReservationUnsafe(accountName, now))
            {
                expiresAtUtc = default;
                return false;
            }

            _reconnectReservations.Remove(accountName);
            return true;
        }

        private bool CanUseReconnectReservationUnsafe(string accountName, DateTime now)
        {
            if (!IsQueueEnabled || Properties.LOGIN_QUEUE_CONCURRENT_LOGINS == 0)
            {
                return false;
            }

            int reservedPlayerSlots = CountReadyEntriesUnsafe(now) + _reconnectReservations.Count - 1;
            int activeAdmissions = _activeLoginAdmissions.Count;

            if (Properties.LOGIN_QUEUE_CONCURRENT_LOGINS >= 0 &&
                activeAdmissions + reservedPlayerSlots >= Properties.LOGIN_QUEUE_CONCURRENT_LOGINS)
            {
                return false;
            }

            if (Properties.MAX_PLAYERS >= 0 &&
                GetEffectiveClientCount() + reservedPlayerSlots + activeAdmissions >= Properties.MAX_PLAYERS)
            {
                return false;
            }

            return true;
        }

        private bool TryConsumeReconnectReservationForLoginUnsafe(string accountName)
        {
            DateTime now = DateTime.UtcNow;
            if (!TryGetReconnectReservationUnsafe(accountName, now, out DateTime reservationExpiresAtUtc) ||
                !CanUseReconnectReservationUnsafe(accountName, now))
            {
                return false;
            }

            if (!TryReserveLoginAdmissionUnsafe(accountName, reservedPlayerSlotsToRelease: 1))
            {
                return false;
            }

            // Keep reconnect admissions tracked even when the global handshake
            // throttle is disabled, so TryAuthorizeLogin can consume this one-time grant.
            TrackLoginAdmissionUnsafe(accountName, reservationExpiresAtUtc);
            _reconnectLoginAdmissions[accountName] = reservationExpiresAtUtc;
            _reconnectReservations.Remove(accountName);
            return true;
        }

        private void TrackReconnectLoginAdmissionUnsafe(QueueEntry entry)
        {
            if (entry?.GrantExpiresAtUtc is not DateTime reconnectExpiresAtUtc)
            {
                return;
            }

            TrackLoginAdmissionUnsafe(entry.AccountName, reconnectExpiresAtUtc);
            _reconnectLoginAdmissions[entry.AccountName] = reconnectExpiresAtUtc;
        }

        private void HandleClientDisconnected(GameClient client)
        {
            string accountName = client.Account?.Name;
            if (string.IsNullOrWhiteSpace(accountName))
            {
                lock (_sync)
                {
                    _disconnectClassifications.Remove(client);
                }

                return;
            }

            lock (_sync)
            {
                PruneExpiredGrantsUnsafe();
                PruneExpiredReconnectReservationsUnsafe();
                RemoveLoginAdmissionUnsafe(accountName);

                bool isLinkDeathDisconnect = _disconnectClassifications.TryGetValue(client, out DisconnectClassification classification) &&
                    classification.IsLinkDeath;
                _disconnectClassifications.Remove(client);

                bool hadReconnectLoginAdmission = _reconnectLoginAdmissions.Remove(accountName);

                bool reserveReconnectSpot = IsQueueEnabled &&
                    isLinkDeathDisconnect &&
                    client.Player != null &&
                    client.Account.PrivLevel <= 1;

                if (reserveReconnectSpot)
                {
                    RemoveEntryUnsafe(accountName);
                    _reconnectReservations[accountName] = DateTime.UtcNow.AddSeconds(Math.Max(1, Properties.LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS));
                }
                else if (client.Player == null && hadReconnectLoginAdmission)
                {
                    RemoveEntryUnsafe(accountName);
                    _reconnectReservations[accountName] = DateTime.UtcNow.AddSeconds(Math.Max(1, Properties.LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS));
                }
                else if (client.Player != null)
                {
                    _reconnectReservations.Remove(accountName);
                }

                PromoteWaitingUnsafe();
            }

            PublishNotifications(BuildNotifications());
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
            if (_entries.Count == 0 && _queueResetNotifications.Count == 0)
            {
                return null;
            }

            List<QueueNotification> notifications = null;
            bool queueEnabled = IsQueueEnabled;
            int activeClients = GetEffectiveClientCount();
            int waitingCount = _waitOrder.Count;
            int activeLoginAdmissions = GetActiveLoginAdmissionsUnsafe();
            int loginAdmissionCapacity = GetLoginAdmissionCapacityUnsafe();
            int capacity = Properties.MAX_PLAYERS;
            if (_entries.Count > 0)
            {
                UpdateWaitingPositionsUnsafe();
            }

            foreach (QueueEntry entry in _entries.Values)
            {
                if (string.IsNullOrWhiteSpace(entry.Token))
                {
                    continue;
                }

                if (!BlackthornWebSocket.HasActiveLauncherConnection(entry.Token) ||
                    _queueNotificationsInFlight.Contains(entry.AccountName))
                {
                    continue;
                }

                bool inQueue = entry.State == QueueEntryState.Waiting;
                bool readyToEnter = entry.State == QueueEntryState.Ready;
                int position = inQueue ? entry.QueuePosition : 0;
                DateTime? grantExpiresAtUtc = entry.GrantExpiresAtUtc;

                if (SnapshotMatches(
                    entry.LastPublishedSnapshot,
                    queueEnabled,
                    inQueue,
                    readyToEnter,
                    position,
                    waitingCount,
                    activeLoginAdmissions,
                    loginAdmissionCapacity,
                    activeClients,
                    capacity,
                    grantExpiresAtUtc))
                {
                    continue;
                }

                QueueStateUpdateMessage snapshot = new()
                {
                    QueueEnabled = queueEnabled,
                    InQueue = inQueue,
                    ReadyToEnter = readyToEnter,
                    Position = position,
                    WaitingCount = waitingCount,
                    ActiveLoginAdmissions = activeLoginAdmissions,
                    LoginAdmissionCapacity = loginAdmissionCapacity,
                    ActiveClients = activeClients,
                    Capacity = capacity,
                    GrantExpiresAtUtc = grantExpiresAtUtc,
                    GrantRemainingMs = GetGrantRemainingMs(grantExpiresAtUtc)
                };

                notifications ??= new List<QueueNotification>();
                _queueNotificationsInFlight.Add(entry.AccountName);
                notifications.Add(new QueueNotification
                {
                    AccountName = entry.AccountName,
                    Token = entry.Token,
                    Message = snapshot
                });
            }

            foreach (QueueNotification notification in _queueResetNotifications.Values)
            {
                bool reachable = !string.IsNullOrWhiteSpace(notification.Token) &&
                    (BlackthornWebSocket.HasActiveLauncherConnection(notification.Token) ||
                     (notification.IsStaleRemoval && LauncherHubConnectionStore.HasConnectionsForAccount(notification.AccountName)));

                if (!reachable || _queueNotificationsInFlight.Contains(notification.AccountName))
                {
                    continue;
                }

                _queueNotificationsInFlight.Add(notification.AccountName);
                notifications ??= new List<QueueNotification>();
                notifications.Add(notification);
            }

            return notifications;
        }

        private void UpdateQueueResetNotificationsForEnabledStateUnsafe()
        {
            if (_queueResetNotifications.Count == 0)
            {
                return;
            }

            List<string> accounts = new(_queueResetNotifications.Count);
            foreach (string accountName in _queueResetNotifications.Keys)
            {
                accounts.Add(accountName);
            }

            foreach (string accountName in accounts)
            {
                if (!_queueResetNotifications.TryGetValue(accountName, out QueueNotification notification) ||
                    notification.IsStaleRemoval)
                {
                    continue;
                }

                _queueResetNotifications[accountName] = new QueueNotification
                {
                    AccountName = notification.AccountName,
                    Token = notification.Token,
                    Message = CreateFreeSnapshotUnsafe(notification.Token),
                    IsQueueReset = true
                };
            }
        }

        private QueueStateUpdateMessage CreateSnapshotUnsafe(QueueEntry entry, string token)
        {
            return CreateSnapshotUnsafe(entry, token, GetEffectiveClientCount());
        }

        private QueueStateUpdateMessage CreateSnapshotUnsafe(QueueEntry entry, string token, int activeClients)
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
                Position = entry.State == QueueEntryState.Waiting ? entry.QueuePosition : 0,
                WaitingCount = _waitOrder.Count,
                ActiveLoginAdmissions = GetActiveLoginAdmissionsUnsafe(),
                LoginAdmissionCapacity = GetLoginAdmissionCapacityUnsafe(),
                ActiveClients = activeClients,
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = entry.GrantExpiresAtUtc,
                GrantRemainingMs = GetGrantRemainingMs(entry.GrantExpiresAtUtc),
            };
        }

        private QueueStateUpdateMessage CreateFreeSnapshotUnsafe(string token)
        {
            bool queueEnabled = IsQueueEnabled;
            int activeClients = GetEffectiveClientCount();
            int reservedPlayerSlots = queueEnabled ? CountReservedPlayerSlotsUnsafe(DateTime.UtcNow) : 0;

            return new QueueStateUpdateMessage
            {
                QueueEnabled = IsQueueEnabled,
                InQueue = false,
                ReadyToEnter = HasImmediateCapacityUnsafe(activeClients, reservedPlayerSlots, queueEnabled),
                Position = 0,
                WaitingCount = _waitOrder.Count,
                ActiveLoginAdmissions = GetActiveLoginAdmissionsUnsafe(),
                LoginAdmissionCapacity = GetLoginAdmissionCapacityUnsafe(),
                ActiveClients = activeClients,
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = null,
            };
        }

        private QueueStateUpdateMessage CreateReconnectReservationSnapshotUnsafe(string token, DateTime grantExpiresAtUtc)
        {
            return new QueueStateUpdateMessage
            {
                QueueEnabled = true,
                InQueue = false,
                ReadyToEnter = true,
                Position = 0,
                WaitingCount = _waitOrder.Count,
                ActiveLoginAdmissions = GetActiveLoginAdmissionsUnsafe(),
                LoginAdmissionCapacity = GetLoginAdmissionCapacityUnsafe(),
                ActiveClients = GetEffectiveClientCount(),
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = grantExpiresAtUtc,
                GrantRemainingMs = GetGrantRemainingMs(grantExpiresAtUtc),
            };
        }

        private QueueStateUpdateMessage CreateNotAdmittedSnapshotUnsafe(string token)
        {
            return new QueueStateUpdateMessage
            {
                QueueEnabled = true,
                InQueue = false,
                ReadyToEnter = false,
                Position = 0,
                WaitingCount = _waitOrder.Count,
                ActiveLoginAdmissions = GetActiveLoginAdmissionsUnsafe(),
                LoginAdmissionCapacity = GetLoginAdmissionCapacityUnsafe(),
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
                BypassQueue = true,
                InQueue = false,
                ReadyToEnter = true,
                Position = 0,
                WaitingCount = _waitOrder.Count,
                ActiveLoginAdmissions = GetActiveLoginAdmissionsUnsafe(),
                LoginAdmissionCapacity = GetLoginAdmissionCapacityUnsafe(),
                ActiveClients = GetEffectiveClientCount(),
                Capacity = Properties.MAX_PLAYERS,
                GrantExpiresAtUtc = null,
            };
        }

        private QueueStateUpdateMessage CreateLeftSnapshotUnsafe()
        {
            return new QueueStateUpdateMessage
            {
                QueueEnabled = IsQueueEnabled,
                InQueue = false,
                ReadyToEnter = false,
                Position = 0,
                WaitingCount = _waitOrder.Count,
                ActiveLoginAdmissions = GetActiveLoginAdmissionsUnsafe(),
                LoginAdmissionCapacity = GetLoginAdmissionCapacityUnsafe(),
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

        private void UpdateWaitingPositionsUnsafe()
        {
            int position = 1;

            for (LinkedListNode<string> node = _waitOrder.First; node != null; node = node.Next)
            {
                if (_entries.TryGetValue(node.Value, out QueueEntry entry))
                {
                    entry.QueuePosition = position++;
                }
            }
        }

        private static void PublishNotifications(IEnumerable<QueueNotification> notifications)
        {
            if (notifications == null)
            {
                return;
            }

            foreach (QueueNotification notification in notifications)
            {
                _ = PublishNotificationAsync(notification);
            }
        }

        private static async Task PublishNotificationAsync(QueueNotification notification)
        {
            bool delivered = false;

            try
            {
                delivered = await LauncherSignalRNotifier.NotifyQueueStateUpdatedAsync(
                    notification.Token,
                    notification.AccountName,
                    notification.Message);
            }
            catch (Exception ex)
            {
                log.Warn($"Launcher queue notification failed for account '{notification.AccountName}'. It will be retried.", ex);
            }

            Instance.CompleteNotification(notification, delivered);
        }

        private void CompleteNotification(QueueNotification notification, bool delivered)
        {
            lock (_sync)
            {
                _queueNotificationsInFlight.Remove(notification.AccountName);

                if (notification.IsQueueReset)
                {
                    if (delivered &&
                        _queueResetNotifications.TryGetValue(notification.AccountName, out QueueNotification current) &&
                        ReferenceEquals(current, notification))
                    {
                        _queueResetNotifications.Remove(notification.AccountName);
                    }

                    return;
                }

                if (!delivered ||
                    !_entries.TryGetValue(notification.AccountName, out QueueEntry entry) ||
                    !string.Equals(entry.Token, notification.Token, StringComparison.Ordinal) ||
                    !EntryMatchesSnapshotUnsafe(entry, notification.Message))
                {
                    return;
                }

                entry.LastPublishedSnapshot = CloneSnapshot(notification.Message);
            }
        }

        private static bool EntryMatchesSnapshotUnsafe(QueueEntry entry, QueueStateUpdateMessage snapshot)
        {
            bool inQueue = entry.State == QueueEntryState.Waiting;
            bool readyToEnter = entry.State == QueueEntryState.Ready;
            int position = inQueue ? entry.QueuePosition : 0;

            return snapshot != null &&
                snapshot.QueueEnabled == IsQueueEnabled &&
                snapshot.InQueue == inQueue &&
                snapshot.ReadyToEnter == readyToEnter &&
                snapshot.Position == position &&
                snapshot.GrantExpiresAtUtc == entry.GrantExpiresAtUtc;
        }

        private static bool SnapshotMatches(
            QueueStateUpdateMessage snapshot,
            bool queueEnabled,
            bool inQueue,
            bool readyToEnter,
            int position,
            int waitingCount,
            int activeLoginAdmissions,
            int loginAdmissionCapacity,
            int activeClients,
            int capacity,
            DateTime? grantExpiresAtUtc)
        {
            return snapshot != null &&
                snapshot.QueueEnabled == queueEnabled &&
                snapshot.InQueue == inQueue &&
                snapshot.ReadyToEnter == readyToEnter &&
                snapshot.Position == position &&
                snapshot.WaitingCount == waitingCount &&
                snapshot.ActiveLoginAdmissions == activeLoginAdmissions &&
                snapshot.LoginAdmissionCapacity == loginAdmissionCapacity &&
                snapshot.ActiveClients == activeClients &&
                snapshot.Capacity == capacity &&
                snapshot.GrantExpiresAtUtc == grantExpiresAtUtc;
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
                BypassQueue = snapshot.BypassQueue,
                InQueue = snapshot.InQueue,
                ReadyToEnter = snapshot.ReadyToEnter,
                Position = snapshot.Position,
                WaitingCount = snapshot.WaitingCount,
                ActiveLoginAdmissions = snapshot.ActiveLoginAdmissions,
                LoginAdmissionCapacity = snapshot.LoginAdmissionCapacity,
                ActiveClients = snapshot.ActiveClients,
                Capacity = snapshot.Capacity,
                GrantExpiresAtUtc = snapshot.GrantExpiresAtUtc,
                GrantRemainingMs = snapshot.GrantRemainingMs
            };
        }

        private static long? GetGrantRemainingMs(DateTime? grantExpiresAtUtc)
        {
            if (grantExpiresAtUtc is not DateTime expiresAtUtc)
            {
                return null;
            }

            return Math.Max(0L, (long)(expiresAtUtc - DateTime.UtcNow).TotalMilliseconds);
        }

		private static bool IsQueueEnabled => Properties.ENABLE_LOGIN_QUEUE;

        private static bool LoginAdmissionsClosed =>
            IsQueueEnabled && Properties.LOGIN_QUEUE_CONCURRENT_LOGINS == 0;

        private int GetActiveLoginAdmissionsUnsafe()
        {
            return IsQueueEnabled ? _activeLoginAdmissions.Count : 0;
        }

        private int GetLoginAdmissionCapacityUnsafe()
        {
            return IsQueueEnabled ? Properties.LOGIN_QUEUE_CONCURRENT_LOGINS : 0;
        }

		private static bool CountsTowardsCapacity(GameClient client, object _)
		{
			return client?.Account != null &&
				client.Account.PrivLevel <= 1;
		}

		private static int GetEffectiveClientCount()
		{
			return ClientService.Instance.CountClients<object>(CountsTowardsCapacity, null);
		}
    }

    public sealed class QueueAdminStatus
    {
        public bool QueueEnabled { get; set; }
        public int MaxPlayers { get; set; }
        public int ActiveClients { get; set; }
        public int QueuedPlayers { get; set; }
        public int ReadyPlayers { get; set; }
        public int LoggingInPlayers { get; set; }
        public int ReservedPlayerSlots { get; set; }
        public int WaitListNodes { get; set; }
    }
}
