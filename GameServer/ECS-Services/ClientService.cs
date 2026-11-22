using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.Commands;
using DOL.GS.Bots;
using DOL.GS.Housing;
using DOL.GS.ServerProperties;
using DOL.Logging;
using DOL.Threading;
using ECS.Debug;

namespace DOL.GS
{
    public sealed class ClientService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const int HARD_TIMEOUT = 150000;
        private const int STATIC_OBJECT_UPDATE_MIN_DISTANCE = 4000;

        private ServiceObjectView<GameClient> _view;
        private SimpleDisposableLock _lock = new(LockRecursionPolicy.SupportsRecursion);
        private int _clientCount;
        private GameClient[] _clientsBySessionId = new GameClient[ushort.MaxValue];
        private Trie<GamePlayer> _playerNameTrie = new();

        // Remembered answers for the by-account and by-id lookups. They are only hints: every hit is checked
        // against the live client before it is returned, and a miss falls back to scanning the clients.
        private readonly ConcurrentDictionary<string, GameClient> _clientByAccountName = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, GamePlayer> _playerByInternalId = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, GamePlayer> _playerByDbId = new(StringComparer.Ordinal);

        public int ClientCount => _clientCount;
        public static ClientService Instance { get; }
        public List<GameClient> FakeClientsToAddToWorld = new(); // [BT]
        private const int FakeClientsAddedPerTick = 40;

        static ClientService()
        {
            Instance = new();
        }

        public override void BeginTick()
        {
            ProcessPostedActionsParallel();

            using (_lock)
            {
                _lock.EnterWriteLock();

                try
                {
                    _view = ServiceObjectStore.UpdateAndGetView<GameClient>(GameLoop.GameLoopTime);
                }
                catch (Exception e)
                {
                    if (log.IsErrorEnabled)
                        log.Error($"{nameof(ServiceObjectStore.UpdateAndGetView)} failed. Skipping this tick.", e);

                    return;
                }

                if (FakeClientsToAddToWorld.Count > 0)
                {
                    if (GameServer.Instance.ServerStatus != EGameServerStatus.GSS_Open)
                    {
                    }
                    else
                    {
                        // A few per tick: entering the world is costly, and hundreds of bots spawned or
                        // restored at once stalled the game loop for seconds in one tick.
                        foreach (GameClient client in FakeClientsToAddToWorld.Take(FakeClientsAddedPerTick).ToList())
                        {
                            if (client.Player == null)
                            {
                                log.Error($"FakeClient player is null, skipping");
                                FakeClientsToAddToWorld.Remove(client);
                                OnClientDisconnect(client);
                                client.SessionId?.Dispose();
                                continue;
                            }

                            bool added;
                            try
                            {
                                added = client.Player.AddToWorld();
                            }
                            catch (Exception e)
                            {
                                added = false;
                                log.Error($"Failed to add fake client {client.Player.Name} to the world", e);
                            }

                            if (log.IsDebugEnabled)
                                log.Debug($"Fake client added? {added}");

                            if (!added)
                            {
                                // BotService owns bot retry/failure handling. Mark the failed
                                // first attempt so it can retry once and then dispose the bot.
                                if (client.Player is BotPlayer bot)
                                    bot.PendingWorldAdd = true;
                                else
                                {
                                    GamePlayer player = client.Player;
                                    try
                                    {
                                        player.Delete();
                                    }
                                    catch (Exception e)
                                    {
                                        log.Error($"Failed to clean up fake client {player.Name}", e);
                                    }

                                    if (player is FakePlayer fakePlayer)
                                        FakePlayerService.Remove(fakePlayer);

                                    if (player is not TrainingDummyPlayer)
                                    {
                                        OnClientDisconnect(client);
                                        client.SessionId?.Dispose();
                                    }
                                }

                                FakeClientsToAddToWorld.Remove(client);
                                continue;
                            }

                           // client.Player.LastPositionUpdatePoint = new(client.Player.X, client.Player.Y, client.Player.Z);
                            client.Player.LastPositionUpdateZone = client.Player.CurrentZone;
                            client.Player.LastPositionUpdatePacketReceivedTime = GameLoop.GameLoopTime;
                            client.Player.Health = client.Player.MaxHealth;
                            client.Player.Mana = client.Player.MaxMana;
                            client.Player.Endurance = client.Player.MaxEndurance;
                            FakePlayerService.Add(client.Player as FakePlayer);
                            if (log.IsDebugEnabled)
                                log.Debug($"Spawned fake client");
                            FakeClientsToAddToWorld.Remove(client);
                        }
                    }
                }
            }

            GameLoop.ExecuteView(_view, BeginTickInternal);
        }

        public override void EndTick()
        {
            GameLoop.ExecuteView(_view, EndTickInternal);

            if (Diagnostics.CheckServiceObjectCount)
                Diagnostics.PrintServiceObjectCount(ServiceName, ref EntityCount, _view.TotalValidCount);
        }

        private static void BeginTickInternal(GameClient client)
        {
            try
            {
                switch (client.ClientState)
                {
                    case GameClient.eClientState.NotConnected:
                    case GameClient.eClientState.Connecting:
                    case GameClient.eClientState.CharScreen:
                    case GameClient.eClientState.WorldEnter:
                    {
                        Receive(client);
                        CheckPingTimeout(client);
                        break;
                    }
                    case GameClient.eClientState.Playing:
                    {
                        Receive(client);
                        CheckPingTimeout(client);

                        GamePlayer player = client.Player;

                        if (player == null)
                            break;

                        CheckInGameActivityTimeout(client);

                        // The rate at which clients send `UDPInitRequestHandler` may vary depending on their version (1.127 = 65 seconds).
                        if (GameServiceUtils.ShouldTick(client.UdpPingTime + 70000))
                            client.UdpConfirm = false;

                        break;
                    }
                    default:
                        return;
                }
            }
            catch (Exception e)
            {
                GameServiceUtils.HandleServiceException(e, Instance.ServiceName, client, client.Player);
            }
        }

        private static void EndTickInternal(GameClient client)
        {
            try
            {
                if (Diagnostics.CheckServiceObjectCount)
                    Interlocked.Increment(ref Instance.EntityCount);

                switch (client.ClientState)
                {
                    case GameClient.eClientState.Connecting:
                    case GameClient.eClientState.CharScreen:
                    case GameClient.eClientState.WorldEnter:
                    {
                        Send(client);
                        break;
                    }
                    case GameClient.eClientState.Playing:
                    {
                        GamePlayer player = client.Player;

                        // The client state changes to WorldEnter in `WorldInitRequestHandler`, and to Playing in `GameOpenRequestHandler`
                        // However, the change to `WorldInitRequestHandler` happens a little too late, and sending object updates during a loading screen can cause the client to crash.
                        // For this reason, we also check the player's object state.
                        if (player != null
                            && player is not BotPlayer
                            && client.Player.ObjectState is GameObject.eObjectState.Active
                            && GameServiceUtils.ShouldTick(player.NextWorldUpdate))
                        {
                            UpdateWorld(player);
                            player.NextWorldUpdate = GameLoop.GameLoopTime + Properties.WORLD_PLAYER_UPDATE_INTERVAL;
                        }

                        Send(client);
                        break;
                    }
                    default:
                        return;
                }
            }
            catch (Exception e)
            {
                GameServiceUtils.HandleServiceException(e, Instance.ServiceName, client, client.Player);
            }
        }

        private static void Receive(GameClient client)
        {
            TickMonitor monitor = new();
            client.Receive();

            if (monitor.IsLongTick(out long elapsedMs))
            {
                Diagnostics.RecordLongOperation("client.receive", client.GetType().Name, elapsedMs, $"{client.Account?.Name}({client.SessionID})");

                if (log.IsWarnEnabled)
                    log.Warn($"Long {Instance.ServiceName}.{nameof(Receive)} for {client.Account?.Name}({client.SessionID}) Time: {elapsedMs}ms");
            }
        }

        private static void Send(GameClient client)
        {
            // [BT] Bots don't have a packetprocessor.
            if (client.PacketProcessor == null)
                return;

            TickMonitor monitor = new();
            client.PacketProcessor.SendPendingPackets();

            if (monitor.IsLongTick(out long elapsedMs))
            {
                Diagnostics.RecordLongOperation("client.send", client.GetType().Name, elapsedMs, $"{client.Account.Name}({client.SessionID})");

                if (log.IsWarnEnabled)
                    log.Warn($"Long {Instance.ServiceName}.{nameof(Send)} for {client.Account.Name}({client.SessionID}) Time: {elapsedMs}ms");
            }
        }

        public void OnClientConnect(GameClient client)
        {
            // A fake client can be disposed before its posted connect callback runs.
            // Do not resurrect a deleted client in the service store in that case.
            if (client?.SessionId == null || client.SessionId.Value == 0 ||
                client.Player?.ObjectState == GameObject.eObjectState.Deleted)
                return;

            GameClient registeredClient = _clientsBySessionId[client.SessionId.Value];

            if (registeredClient != null && log.IsWarnEnabled)
            {
                log.Warn($"A client with the same session ID ({client.SessionId.Value}) was already registered." +
                    $"(Client: {client})" +
                    $"(Existing Client: {registeredClient})");
            }
            // Let's just overwrite the existing client. Most likely `OnClientDisconnect` was not called for some reason.
            _clientsBySessionId[client.SessionId.Value] = client;

            if (client.ServiceObjectId.Register())
                Interlocked.Increment(ref _clientCount);
            else if (log.IsWarnEnabled)
            {
                ServiceObjectId serviceObjectId = client.ServiceObjectId;
                log.Warn($"{nameof(OnClientConnect)} was called but the client couldn't be added to the entity manager." +
                    $"(Client: {client})" +
                    $"\n{Environment.StackTrace}");
            }
        }

        public void OnClientDisconnect(GameClient client)
        {
            if (client?.SessionId == null || client.SessionId.Value == 0)
                return;

            GameClient registeredClient = _clientsBySessionId[client.SessionId.Value];

            if (registeredClient == null && log.IsWarnEnabled)
                log.Warn($"A client with the session ID ({client.SessionId.Value}) was not registered. (Client: {client})");

            _clientsBySessionId[client.SessionId.Value] = null;
            ForgetClientHints(client);

            if (client.ServiceObjectId.Unregister())
                Interlocked.Decrement(ref _clientCount);
            else if (log.IsWarnEnabled)
            {
                ServiceObjectId serviceObjectId = client.ServiceObjectId;
                log.Warn($"{nameof(OnClientDisconnect)} was called but the client couldn't be removed from the entity manager." +
                         $"(Client: {client})" +
                         $"\n{Environment.StackTrace}");
            }
        }

        public void OnPlayerJoin(GamePlayer player)
        {
            _playerNameTrie.Insert(player.Name, player);

            if (player.InternalID != null)
                _playerByInternalId[player.InternalID] = player;

            if (player.DBCharacter?.ObjectId is string dbId)
                _playerByDbId[dbId] = player;

            if (player.Client?.Account?.Name is string accountName)
                _clientByAccountName[accountName] = player.Client;
        }

        private void ForgetClientHints(GameClient client)
        {
            if (client.Account?.Name is string accountName
                && _clientByAccountName.TryGetValue(accountName, out GameClient hinted)
                && ReferenceEquals(hinted, client))
            {
                _clientByAccountName.TryRemove(new KeyValuePair<string, GameClient>(accountName, client));
            }

            GamePlayer player = client.Player;

            if (player == null)
                return;

            ForgetHint(_playerByInternalId, player.InternalID, client);
            ForgetHint(_playerByDbId, player.DBCharacter?.ObjectId, client);
        }

        public void OnPlayerLeave(GamePlayer player)
        {
            _playerNameTrie.Remove(player.Name, player);

            // Only players in the world are remembered, so a character left at character select (or a removed bot)
            // is never kept alive by these hints. A lookup in between (zoning) falls back to the scan.
            ForgetPlayerHint(_playerByInternalId, player.InternalID, player);
            ForgetPlayerHint(_playerByDbId, player.DBCharacter?.ObjectId, player);

            // Save contender progression on logout and clean up session data
            ContenderReputation.SaveProgression(player);
            ContenderReputation.CleanupSessionData(player);
        }

        /// <summary>
        /// Whether the account has a player in the world, ignoring <paramref name="excludedPlayer"/>.
        /// </summary>
        public bool HasInGamePlayerForAccount(string accountName, GamePlayer excludedPlayer = null)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return false;

            if (_clientByAccountName.TryGetValue(accountName, out GameClient hinted)
                && IsRegisteredWithAccount(hinted, accountName)
                && hinted.Player != null
                && hinted.Player != excludedPlayer
                && hinted.Player.ObjectState is GameObject.eObjectState.Active)
            {
                return true;
            }

            foreach (GameClient client in _clientsBySessionId)
            {
                if (client?.Account == null ||
                    client.Player == null ||
                    client.Player == excludedPlayer ||
                    client.Player.ObjectState is not GameObject.eObjectState.Active ||
                    !string.Equals(client.Account.Name, accountName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        public GamePlayer GetPlayer<T>(CheckPlayerAction<T> action)
        {
            return GetPlayer(action, default);
        }

        public GamePlayer GetPlayer<T>(CheckPlayerAction<T> action, T actionArgument)
        {
            using (_lock)
            {
                _lock.EnterReadLock();

                for (int i = 0; i < _view.TotalValidCount; i++)
                {
                    GameClient client = _view.Items[i];

                    if (client == null || !client.IsPlaying)
                        continue;

                    GamePlayer player = client.Player;

                    if (player == null)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Client is playing but has no player. (Client: {client})");

                        continue;
                    }

                    if (action?.Invoke(player, actionArgument) != false)
                        return player;
                }
            }

            return null;
        }

        public List<GamePlayer> GetPlayers()
        {
            return GetPlayers<object>(null, null);
        }

        public List<GamePlayer> GetPlayers<T>(CheckPlayerAction<T> action)
        {
            return GetPlayers(action, default);
        }

        public List<GamePlayer> GetPlayers<T>(CheckPlayerAction<T> action, T actionArgument)
        {
            var players = GameLoop.GetListForTick<GamePlayer>();

            using (_lock)
            {
                _lock.EnterReadLock();

                for (int i = 0; i < _view.TotalValidCount; i++)
                {
                    GameClient client = _view.Items[i];

                    if (!client.IsPlaying)
                        continue;

                    GamePlayer player = client.Player;

                    if (player == null)
                    {
                        if (log.IsErrorEnabled)
                            log.Error($"Client is playing but has no player. (Client: {client})");

                        continue;
                    }

                    if (action?.Invoke(player, actionArgument) != false)
                        players.Add(player);
                }
            }

            return players;
        }

        public GameClient GetClient<T>(CheckClientAction<T> action)
        {
            return GetClient(action, default);
        }

        public GameClient GetClient<T>(CheckClientAction<T> action, T actionArgument)
        {
            using (_lock)
            {
                _lock.EnterReadLock();

                for (int i = 0; i < _view.TotalValidCount; i++)
                {
                    GameClient client = _view.Items[i];

                    // Most code assumes clients have an account for privilege checks.
                    if (client.Account == null)
                        continue;

                    if (action?.Invoke(client, actionArgument) != false)
                        return client;
                }
            }

            return null;
        }

        public List<GameClient> GetClients()
        {
            return GetClients<object>(null, null);
        }

        public List<GameClient> GetClients<T>(CheckClientAction<T> action)
        {
            return GetClients(action, default);
        }

        public List<GameClient> GetClients<T>(CheckClientAction<T> action, T actionArgument)
        {
            var clients = GameLoop.GetListForTick<GameClient>();

            using (_lock)
            {
                _lock.EnterReadLock();

                for (int i = 0; i < _view.TotalValidCount; i++)
                {
                    GameClient client = _view.Items[i];

                    // Most code assumes clients have an account for privilege checks.
                    if (client.Account == null)
                        continue;

                    if (action?.Invoke(client, actionArgument) != false)
                        clients.Add(client);
                }
            }

            return clients;
        }

        public int CountClients<T>(CheckClientAction<T> action, T actionArgument)
        {
            int count = 0;

            using (_lock)
            {
                _lock.EnterReadLock();

                for (int i = 0; i < _view.TotalValidCount; i++)
                {
                    GameClient client = _view.Items[i];

                    if (client.Account == null)
                        continue;

                    if (action?.Invoke(client, actionArgument) != false)
                        count++;
                }
            }

            return count;
        }

        public GamePlayer GetPlayerByExactName(string playerName)
        {
            GamePlayer player = _playerNameTrie.FindExact(playerName);
            if (player == null) return null;

            if (player == null)
                return null;

            if (player.ObjectState is GameObject.eObjectState.Deleted)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Player was found in the trie, but is not active. Removing from trie. (Player: {player})");

                _playerNameTrie.Remove(playerName, player);
                return null;
            }

            return player;
        }

        public GamePlayer GetPlayerByPartialName(string playerName, out PlayerGuessResult result)
        {
            List<GamePlayer> matches = _playerNameTrie.FindByPrefix(playerName);

            if (matches.Count == 0)
            {
                result = PlayerGuessResult.NOT_FOUND;
                return null;
            }

            GamePlayer candidate = matches[0];

            // If the player is found but inactive, remove them from the trie and try the search again.
            // This handles the case for both exact and partial matches in one place.
            if (!ValidateAndRemoveIfInactive(candidate))
                return GetPlayerByPartialName(playerName, out result);

            // Exact match: the found player's name is the same length as the search query.
            if (candidate.Name.Length == playerName.Length)
            {
                result = PlayerGuessResult.FOUND_EXACT;
                return candidate;
            }

            // A single, partial match was found.
            if (matches.Count == 1)
            {
                result = PlayerGuessResult.FOUND_PARTIAL;
                return candidate;
            }

            // Multiple partial matches were found.
            result = PlayerGuessResult.FOUND_MULTIPLE;
            return null;

            bool ValidateAndRemoveIfInactive(GamePlayer player)
            {
                if (player.ObjectState is not GameObject.eObjectState.Deleted)
                    return true;

                if (log.IsErrorEnabled)
                    log.Error($"Player was found in the trie, but is not active. Removing from trie. (Player: {player})");

                bool removed = _playerNameTrie.Remove(player.Name, player);

                if (!removed)
                {
                    if (log.IsErrorEnabled)
                        log.Error($"Failed to remove inactive player from trie: (Player: {player})");

                    // If removal failed, treat the player as valid to prevent infinite recursion.
                    return true;
                }

                return false;
            }
        }

        public GamePlayer GetPlayerByDBID(string id)
        {
            return GetPlayerByDBID<object>((id, default, default));
        }

        public GamePlayer GetPlayerByDBID<T>(string id, CheckPlayerAction<T> action)
        {
            return GetPlayerByDBID((id, action, default));
        }

        public GamePlayer GetPlayerByDBID<T>((string, CheckPlayerAction<T>, T) args)
        {
            (string id, CheckPlayerAction<T> action, T actionArgument) = args;

            if (id != null
                && _playerByDbId.TryGetValue(id, out GamePlayer hinted)
                && IsPlayingAs(hinted)
                && hinted.DBCharacter?.ObjectId == id
                && action?.Invoke(hinted, actionArgument) != false)
            {
                return hinted;
            }

            GamePlayer player = GetPlayer(Predicate, args);

            if (player != null && id != null && player.ObjectState is GameObject.eObjectState.Active)
                _playerByDbId[id] = player;

            return player;

            static bool Predicate(GamePlayer player, (string id, CheckPlayerAction<T> action, T actionArgument) args)
            {
                return player.DBCharacter.ObjectId == args.id && args.action?.Invoke(player, args.actionArgument) != false;
            }
        }
        public GamePlayer GetPlayerByID(string id)
        {
            return GetPlayerByID<object>((id, default, default));
        }

        public GamePlayer GetPlayerByID<T>(string id, CheckPlayerAction<T> action)
        {
            return GetPlayerByID((id, action, default));
        }

        public GamePlayer GetPlayerByID<T>((string, CheckPlayerAction<T>, T) args)
        {
            (string id, CheckPlayerAction<T> action, T actionArgument) = args;

            if (id != null
                && _playerByInternalId.TryGetValue(id, out GamePlayer hinted)
                && IsPlayingAs(hinted)
                && hinted.InternalID == id
                && action?.Invoke(hinted, actionArgument) != false)
            {
                return hinted;
            }

            GamePlayer player = GetPlayer(Predicate, args);

            if (player != null && id != null && player.ObjectState is GameObject.eObjectState.Active)
                _playerByInternalId[id] = player;

            return player;

            static bool Predicate(GamePlayer player, (string id, CheckPlayerAction<T> action, T actionArgument) args)
            {
                return player.InternalID == args.id && args.action?.Invoke(player, args.actionArgument) != false;
            }
        }
        public List<GamePlayer> GetNonGmPlayers()
        {
            return GetNonGmPlayers<object>(null, default);
        }

        public List<GamePlayer> GetNonGmPlayers<T>(CheckPlayerAction<T> action)
        {
            return GetNonGmPlayers(action, default);
        }

        public List<GamePlayer> GetNonGmPlayers<T>(CheckPlayerAction<T> action, T actionArgument)
        {
            return GetPlayers(Predicate, (action, actionArgument));

            static bool Predicate(GamePlayer player, (CheckPlayerAction<T> action, T actionArgument) args)
            {
                return (ePrivLevel) player.Client.Account.PrivLevel == ePrivLevel.Player && args.action?.Invoke(player, args.actionArgument) != false;
            }
        }

        public List<GamePlayer> GetGmPlayers()
        {
            return GetGmPlayers<object>(null, default);
        }

        public List<GamePlayer> GetGmPlayers<T>(CheckPlayerAction<T> action)
        {
            return GetGmPlayers(action, default);
        }

        public List<GamePlayer> GetGmPlayers<T>(CheckPlayerAction<T> action, T actionArgument)
        {
            return GetPlayers(Predicate, (action, actionArgument));

            static bool Predicate(GamePlayer player, (CheckPlayerAction<T> action, T actionArgument) args)
            {
                return (ePrivLevel) player.Client.Account.PrivLevel > ePrivLevel.Player && args.action?.Invoke(player, args.actionArgument) != false;
            }
        }
        public List<GamePlayer> GetPlayersInOldFrontiers(eRealm realm)
        {
            return GetPlayersInOldFrontiers<object>((realm, default, default));
        }

        public List<GamePlayer> GetPlayersInOldFrontiers<T>((eRealm, CheckPlayerAction<T>, T) args)
        {
            return GetPlayers(Predicate, args);

            static bool Predicate(GamePlayer player, (eRealm realm, CheckPlayerAction<T> action, T actionArgument) args)
            {
                return (player.Realm == args.realm || args.realm == eRealm.None) && player is BTPlayer b && b.InOldFrontiers && args.action?.Invoke(player, args.actionArgument) != false;
            }
        }

        public List<GamePlayer> GetPlayersOfRealm(eRealm realm)
        {
            return GetPlayersOfRealm<object>((realm, default, default));
        }

        public List<GamePlayer> GetPlayersOfRealm<T>(eRealm realm, CheckPlayerAction<T> action)
        {
            return GetPlayersOfRealm((realm, action, default));
        }

        public List<GamePlayer> GetPlayersOfRealm<T>((eRealm, CheckPlayerAction<T>, T) args)
        {
            return GetPlayers(Predicate, args);

            static bool Predicate(GamePlayer player, (eRealm realm, CheckPlayerAction<T> action, T actionArgument) args)
            {
                return player.Realm == args.realm && args.action?.Invoke(player, args.actionArgument) != false;
            }
        }

        public List<GamePlayer> GetPlayersOfRegion(Region region)
        {
            return GetPlayersOfRegion<object>((region, default, default));
        }

        public List<GamePlayer> GetPlayersOfRegion<T>(Region region, CheckPlayerAction<T> action)
        {
            return GetPlayersOfRegion((region, action, default));
        }

        public List<GamePlayer> GetPlayersOfRegion<T>((Region, CheckPlayerAction<T>, T) args)
        {
            return GetPlayers(Predicate, args);

            static bool Predicate(GamePlayer player, (Region region, CheckPlayerAction<T> action, T actionArgument) args)
            {
                return player.CurrentRegion == args.region && args.action?.Invoke(player, args.actionArgument) != false;
            }
        }

        public List<GamePlayer> GetPlayersOfRegionAndRealm(Region region, eRealm realm)
        {
            return GetPlayersOfRegion((region, Predicate, realm));

            static bool Predicate(GamePlayer player, eRealm realm)
            {
                return player.Realm == realm;
            }
        }

        public List<GamePlayer> GetPlayersOfZone(Zone zone)
        {
            return GetPlayers(Predicate, zone);

            static bool Predicate(GamePlayer player, Zone zone)
            {
                return player.CurrentZone == zone;
            }
        }

        // Advice, Broadcast, LFG, Trade.
        public List<GamePlayer> GetPlayersForRealmWideChatMessage(GamePlayer sender)
        {
            return GetPlayers(Predicate, sender);

            static bool Predicate(GamePlayer player, GamePlayer sender)
            {
                return GameServer.ServerRules.IsAllowedToUnderstand(sender, player) && !player.IsIgnoring(sender);
            }
        }

        public GameClient GetClientBySessionId(int id)
        {
            return id < 1 || id >= _clientsBySessionId.Length ? null : _clientsBySessionId[id];
        }

        public GameClient GetClientFromAccount(DbAccount account)
        {
            return GetClient(Predicate, account);

            static bool Predicate(GameClient client, DbAccount account)
            {
                return client.Account == account;
            }
        }

        public GameClient GetClientFromAccountName(string accountName)
        {
            if (accountName == null)
                return null;

            // Every launcher and bot API request looks its account up here (often twice), so check the remembered
            // client before scanning every connected client.
            if (_clientByAccountName.TryGetValue(accountName, out GameClient hinted) && IsRegisteredWithAccount(hinted, accountName))
                return hinted;

            GameClient client = GetClient(Predicate, accountName);

            if (client != null)
                _clientByAccountName[accountName] = client;
            else if (hinted != null)
                _clientByAccountName.TryRemove(new KeyValuePair<string, GameClient>(accountName, hinted));

            return client;

            static bool Predicate(GameClient client, string accountName)
            {
                return client.Account.Name.Equals(accountName, StringComparison.OrdinalIgnoreCase);
            }
        }

        private bool IsRegistered(GameClient client)
        {
            var sessionId = client?.SessionId;

            if (sessionId == null)
                return false;

            int id = sessionId.Value;
            return id > 0 && id < _clientsBySessionId.Length && ReferenceEquals(_clientsBySessionId[id], client);
        }

        private bool IsRegisteredWithAccount(GameClient client, string accountName)
        {
            return IsRegistered(client) && client.Account?.Name != null && client.Account.Name.Equals(accountName, StringComparison.OrdinalIgnoreCase);
        }

        // A remembered player is still the answer while its client is registered and playing as that same player.
        private bool IsPlayingAs(GamePlayer player)
        {
            GameClient client = player?.Client;
            return client != null && client.IsPlaying && ReferenceEquals(client.Player, player) && IsRegistered(client);
        }

        private static void ForgetPlayerHint(ConcurrentDictionary<string, GamePlayer> hints, string key, GamePlayer player)
        {
            if (key != null)
                hints.TryRemove(new KeyValuePair<string, GamePlayer>(key, player));
        }

        private static void ForgetHint<TKey>(ConcurrentDictionary<TKey, GamePlayer> hints, TKey key, GameClient client)
        {
            if (key != null && hints.TryGetValue(key, out GamePlayer player) && ReferenceEquals(player?.Client, client))
                hints.TryRemove(new KeyValuePair<TKey, GamePlayer>(key, player));
        }

        public GameClient GetClientWithSameIp(GameClient otherClient)
        {
            return GetClient(Predicate, otherClient);

            static bool Predicate(GameClient client, GameClient otherClient)
            {
                return (ePrivLevel) client.Account.PrivLevel <= ePrivLevel.Player && client.TcpEndpointAddress.Equals(otherClient.TcpEndpointAddress) && client != otherClient;
            }
        }

        public int SavePlayers()
        {
            // [BT] Temporary logging to track down save issues.
            if (log.IsDebugEnabled)
                log.Debug("Saving all players to database.");

            Dictionary<string, GamePlayer> uniquePlayers = new();
            List<GamePlayer> players = GetPlayers();
            int savedPlayers = 0;

            foreach (GamePlayer player in players)
            {
                // Autonomous bots have their character saves spread by AutoBotManager. Saving them
                // again in the global world-save loop creates a large synchronized DB/allocation
                // burst for a 10k roster and defeats the bot writer's coalescing.
                if (player is BotPlayer { IsAutonomous: true })
                    continue;

                if (uniquePlayers.TryGetValue(player.ObjectId, out GamePlayer existingPlayer))
                {
                    bool isSameInstance = ReferenceEquals(player, existingPlayer);

                    if (log.IsErrorEnabled)
                        log.Error($"Player found multiple times during save operation. (Player: {player}) (Level: {player.Level}) (SameInstance: {isSameInstance}) (Dirty: {player.DBCharacter?.Dirty})");
                }
                else
                    uniquePlayers[player.ObjectId] = player;

                player.SaveIntoDatabase();

                // Save contender progression during periodic save
                ContenderReputation.SaveProgression(player);
                savedPlayers++;
            }

            return savedPlayers;
        }

        private static void AddNpcToPlayerCache(GamePlayer player, GameNPC npc)
        {
            lock (player.PlayerObjectCache.NpcUpdateCacheLock)
            {
                if (player.PlayerObjectCache.NpcUpdateCache.TryGetValue(npc, out CachedNpcValues cachedNpcValues))
                {
                    cachedNpcValues.LastUpdateTime = GameLoop.GameLoopTime;
                    cachedNpcValues.HealthPercent =  npc.HealthPercent;
                }
                else
                    player.PlayerObjectCache.NpcUpdateCache[npc] = new(GameLoop.GameLoopTime, npc.HealthPercent);
            }
        }

        private static void AddItemToPlayerCache(GamePlayer player, GameStaticItem item)
        {
            lock (player.PlayerObjectCache.ItemUpdateCacheLock)
            {
                if (player.PlayerObjectCache.ItemUpdateCache.TryGetValue(item, out CachedItemValues cachedItemValues))
                    cachedItemValues.LastUpdateTime = GameLoop.GameLoopTime;
                else
                    player.PlayerObjectCache.ItemUpdateCache[item] = new(GameLoop.GameLoopTime, false);
            }
        }

        private static void AddDoorToPlayerCache(GamePlayer player, GameDoorBase door)
        {
            lock (player.PlayerObjectCache.DoorUpdateCacheLock)
            {
                player.PlayerObjectCache.DoorUpdateCache[door] = GameLoop.GameLoopTime;
            }
        }

        private static void AddHouseToPlayerCache(GamePlayer player, House house)
        {
            lock (player.PlayerObjectCache.HouseUpdateCacheLock)
            {
                player.PlayerObjectCache.HouseUpdateCache[house] = GameLoop.GameLoopTime;
            }
        }

        private static void AddObjectToPlayerCache(GamePlayer player, GameObject gameObject)
        {
            // Bots use direct world queries and have no rendered client. Keeping the normal
            // visibility cache for them retains every NPC/item/door/house they pass while
            // providing no gameplay value.
            if (player is BotPlayer)
                return;

            // Doesn't handle houses. They aren't 'GameObject'.
            switch (gameObject.GameObjectType)
            {
                case eGameObjectType.ITEM:
                {
                    AddItemToPlayerCache(player, gameObject as GameStaticItem);
                    break;
                }
                case eGameObjectType.NPC:
                {
                    AddNpcToPlayerCache(player, gameObject as GameNPC);
                    break;
                }
                case eGameObjectType.DOOR:
                {
                    AddDoorToPlayerCache(player, gameObject as GameDoorBase);
                    break;
                }
            }
        }

        private static void OnObjectCreateOrUpdateForPlayer(GamePlayer player, GameObject gameObject)
        {
            gameObject.OnUpdateOrCreateForPlayer();
            AddObjectToPlayerCache(player, gameObject);
        }

        private static void UpdateObjectForPlayerInternal(GamePlayer player, GameObject gameObject, bool udp = true)
        {
            // [BT] Never for a monster's body (see UpdateNpcs).
            if (gameObject is MonsterCorpse)
                return;

            player.Out.SendObjectUpdate(gameObject, udp);
            OnObjectCreateOrUpdateForPlayer(player, gameObject);
        }

        public static void UpdateObjectForPlayer(GamePlayer player, GameObject gameObject)
        {
            if (player.Client.ClientState is not GameClient.eClientState.Playing)
                return;

            UpdateObjectForPlayerInternal(player, gameObject);
        }

        public static void UpdateObjectForPlayers(GameObject gameObject)
        {
            foreach (GamePlayer player in gameObject.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                UpdateObjectForPlayer(player, gameObject);
        }

        public static void UpdateNpcForPlayer(GamePlayer player, GameNPC npc)
        {
            if (player.Client.ClientState is not GameClient.eClientState.Playing || !player.CanDetect(npc))
                return;

            UpdateObjectForPlayerInternal(player, npc);
        }

        public static void UpdateNpcForPlayers(GameNPC npc)
        {
            foreach (GamePlayer player in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                UpdateNpcForPlayer(player, npc);
        }

        private static void CreateNpcForPlayerInternal(GamePlayer player, GameNPC npc)
        {
            if (npc is GameSiegeBuildSite)
                player.Out.SendObjectCreate(npc);
            else
                player.Out.SendNPCCreate(npc);

            if (npc.Inventory != null)
                player.Out.SendLivingEquipmentUpdate(npc);

            // [BT] A monster's body: removed as dead right away, which lays it down
            // (btmod monster corpses keep it, with its id, for the seconds it has left).
            if (npc is MonsterCorpse)
                player.Out.SendObjectRemove(npc);

            // Dirty fix preventing the client from losing its target when its a NPC.
            if (player.TargetObject == npc)
                player.Out.SendChangeTarget(npc);

            OnObjectCreateOrUpdateForPlayer(player, npc);
        }

        private static void CreateObjectForPlayerInternal(GamePlayer player, GameObject gameObject)
        {
            player.Out.SendObjectCreate(gameObject);
            AddObjectToPlayerCache(player, gameObject);
        }

        public static void CreateObjectForPlayer(GamePlayer player, GameObject gameObject)
        {
            if (player.Client.ClientState is not GameClient.eClientState.Playing)
                return;

            if (gameObject.GameObjectType is eGameObjectType.NPC)
            {
                if (!player.CanDetect(gameObject))
                    return;

                CreateNpcForPlayerInternal(player, gameObject as GameNPC);
            }
            else
                CreateObjectForPlayerInternal(player, gameObject);
        }

        public static void CreateObjectForPlayers(GameObject gameObject)
        {
            foreach (GamePlayer player in gameObject.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                CreateObjectForPlayer(player, gameObject);
        }

        private static void CheckPingTimeout(GameClient client)
        {
            if (GameServiceUtils.ShouldTick(client.PingTime + HARD_TIMEOUT))
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Hard timeout on client. Disconnecting. ({client})");

                client.Disconnect();
            }
        }

        private static void CheckInGameActivityTimeout(GameClient client)
        {
            if (Properties.KICK_IDLE_PLAYER_STATUS &&
                GameServiceUtils.ShouldTick(client.Player.LastPlayerActivityTime + Properties.KICK_IDLE_PLAYER_TIME * 60000) &&
                client.Account.PrivLevel == 1)
            {
                if (log.IsInfoEnabled)
                    log.Info($"Kicking inactive client to char screen. ({client})");

                GameServiceUtils.KickPlayerToCharScreen(client.Player);
            }
        }

        private static void UpdateWorld(GamePlayer player)
        {
            // Players aren't updated here on purpose.
            TickMonitor monitor = new();

            lock (player.PlayerObjectCache.NpcUpdateCacheLock)
            {
                UpdateNpcs(player);
            }

            lock (player.PlayerObjectCache.ItemUpdateCacheLock)
            {
                UpdateItems(player);
            }

            lock (player.PlayerObjectCache.DoorUpdateCacheLock)
            {
                UpdateDoors(player);
            }

            lock (player.PlayerObjectCache.HouseUpdateCacheLock)
            {
                UpdateHouses(player);
            }

            if (monitor.IsLongTick(out long elapsedMs))
            {
                Diagnostics.RecordLongOperation("client.updateWorld", player.GetType().Name, elapsedMs, $"{player.Name}({player.ObjectID})");

                if (log.IsWarnEnabled)
                    log.Warn($"Long {Instance.ServiceName}.{nameof(UpdateWorld)} for {player.Name}({player.ObjectID}) Time: {elapsedMs}ms");
            }
        }

        private static void UpdateNpcs(GamePlayer player)
        {
            HashSet<GameNPC> inRangeSet = player.PlayerObjectCache.NpcInRangeCache;
            Dictionary<GameNPC, CachedNpcValues> npcUpdateCache = player.PlayerObjectCache.NpcUpdateCache;

            foreach (GameNPC npc in player.GetObjectsInRadius<GameNPC>(eGameObjectType.NPC, WorldMgr.VISIBILITY_DISTANCE))
            {
                if (npc.ObjectState is GameObject.eObjectState.Active && npc.IsVisibleTo(player) && player.CanDetect(npc))
                    inRangeSet.Add(npc);
            }

            List<GameNPC> removedNpcs = null;
            foreach (GameNPC cachedNpc in npcUpdateCache.Keys)
            {
                if (!inRangeSet.Contains(cachedNpc))
                    (removedNpcs ??= GameLoop.GetListForTick<GameNPC>()).Add(cachedNpc);
            }

            if (removedNpcs != null)
                foreach (GameNPC cachedNpc in removedNpcs)
                    npcUpdateCache.Remove(cachedNpc);

            GameObject targetObject = player.TargetObject;
            GameNPC pet = player.ControlledBrain?.Body; 

            foreach (GameNPC npcInRange in inRangeSet)
            {
                if (!npcUpdateCache.TryGetValue(npcInRange, out CachedNpcValues cachedNpcValues))
                    CreateNpcForPlayerInternal(player, npcInRange);
                // [BT] A body lying on the ground is a client-side corpse: position updates would
                // miss it (the client's id lookup skips corpses) and make it ask for the NPC again.
                else if (npcInRange is MonsterCorpse)
                    continue;
                else if (GameServiceUtils.ShouldTick(cachedNpcValues.LastUpdateTime + Properties.WORLD_NPC_UPDATE_INTERVAL))
                {
                    if (npcInRange is GameSiegeBuildSite)
                    {
                        player.Out.SendObjectCreate(npcInRange);
                        OnObjectCreateOrUpdateForPlayer(player, npcInRange);
                    }
                    else
                        UpdateObjectForPlayerInternal(player, npcInRange, false);
                }
                else if (npcInRange == targetObject || npcInRange == pet)
                {
                    if (GameServiceUtils.ShouldTick(cachedNpcValues.LastUpdateTime + 250) && npcInRange.HealthPercent != cachedNpcValues.HealthPercent)
                        UpdateObjectForPlayerInternal(player, npcInRange);
                }
            }

            inRangeSet.Clear();
        }

        private static void UpdateItems(GamePlayer player)
        {
            // The client is pretty stupid. It never forgets about static objects unless it moves too far away, but the distance seems to be anything between ~4500 and ~7500.
            // Not only that, but it forgets about objects even though it allows them to reappear after receiving a new packet while being at the same distance.
            // This means there's no way for us to know when the client actually needs a new packet.

            HashSet<GameStaticItem> inRangeSet = player.PlayerObjectCache.ItemInRangeCache;
            Dictionary<GameStaticItem, CachedItemValues> itemUpdateCache = player.PlayerObjectCache.ItemUpdateCache;

            foreach (GameStaticItem item in player.GetObjectsInRadius<GameStaticItem>(eGameObjectType.ITEM, WorldMgr.VISIBILITY_DISTANCE))
            {
                if (item.ObjectState is GameObject.eObjectState.Active && item.IsVisibleTo(player))
                    inRangeSet.Add(item);
            }

            List<GameStaticItem> removedItems = null;
            foreach (GameStaticItem cachedItem in itemUpdateCache.Keys)
            {
                if (!inRangeSet.Contains(cachedItem))
                    (removedItems ??= GameLoop.GetListForTick<GameStaticItem>()).Add(cachedItem);
            }

            if (removedItems != null)
                foreach (GameStaticItem cachedItem in removedItems)
                    itemUpdateCache.Remove(cachedItem);

            foreach (GameStaticItem itemInRange in inRangeSet)
            {
                if (!itemUpdateCache.TryGetValue(itemInRange, out CachedItemValues cachedItemValues) ||
                    GameServiceUtils.ShouldTick(cachedItemValues.LastUpdateTime + Properties.WORLD_OBJECT_UPDATE_INTERVAL))
                {
                    // There'is no update packet for items.
                    CreateObjectForPlayerInternal(player, itemInRange);
                }
            }

            inRangeSet.Clear();
        }

        private static void UpdateDoors(GamePlayer player)
        {
            HashSet<GameDoorBase> inRangeSet = player.PlayerObjectCache.DoorInRangeCache;
            Dictionary<GameDoorBase, long> doorUpdateCache = player.PlayerObjectCache.DoorUpdateCache;

            foreach (GameDoorBase door in player.GetObjectsInRadius<GameDoorBase>(eGameObjectType.DOOR, WorldMgr.VISIBILITY_DISTANCE))
            {
                if (door.ObjectState is GameObject.eObjectState.Active && door.IsVisibleTo(player))
                    inRangeSet.Add(door);
            }

            List<GameDoorBase> removedDoors = null;
            foreach (GameDoorBase doorInCache in doorUpdateCache.Keys)
            {
                if (!inRangeSet.Contains(doorInCache))
                    (removedDoors ??= GameLoop.GetListForTick<GameDoorBase>()).Add(doorInCache);
            }

            if (removedDoors != null)
                foreach (GameDoorBase doorInCache in removedDoors)
                    doorUpdateCache.Remove(doorInCache);

            foreach (GameDoorBase doorInRange in inRangeSet)
            {
                if (!doorUpdateCache.TryGetValue(doorInRange, out long lastUpdate))
                {
                    CreateObjectForPlayerInternal(player, doorInRange);
                    player.Out.SendDoorState(doorInRange.CurrentRegion, doorInRange); // Not handled by `CreateObjectForPlayer`.
                }
                else if (GameServiceUtils.ShouldTick(lastUpdate + Properties.WORLD_OBJECT_UPDATE_INTERVAL))
                    UpdateObjectForPlayerInternal(player, doorInRange, false);
            }

            inRangeSet.Clear();
        }

        private static void UpdateHouses(GamePlayer player)
        {
            if (!player.CurrentRegion.HousingEnabled)
                return;

            HashSet<House> inRangeSet = player.PlayerObjectCache.HouseInRangeCache;
            Dictionary<House, long> houseUpdateCache = player.PlayerObjectCache.HouseUpdateCache;

            HouseMgr.AddHousesInViewRange(player, inRangeSet);

            List<House> removedHouses = null;
            foreach (House houseInCache in houseUpdateCache.Keys)
            {
                if (!inRangeSet.Contains(houseInCache))
                    (removedHouses ??= GameLoop.GetListForTick<House>()).Add(houseInCache);
            }

            if (removedHouses != null)
                foreach (House houseInCache in removedHouses)
                    houseUpdateCache.Remove(houseInCache);

            foreach (House house in inRangeSet)
            {
                if (!player.PlayerObjectCache.HouseUpdateCache.TryGetValue(house, out long lastUpdate))
                {
                    player.Client.Out.SendHouse(house);
                    player.Client.Out.SendGarden(house);
                    player.Client.Out.SendHouseOccupied(house, house.IsOccupied);
                }
                else if (GameServiceUtils.ShouldTick(lastUpdate + Properties.WORLD_OBJECT_UPDATE_INTERVAL))
                    player.Client.Out.SendHouseOccupied(house, house.IsOccupied);

                AddHouseToPlayerCache(player, house);
            }

            inRangeSet.Clear();
        }

        public delegate bool CheckPlayerAction<T>(GamePlayer player, T argument);
        public delegate bool CheckClientAction<T>(GameClient client, T argument);

        public enum PlayerGuessResult
        {
            NOT_FOUND,
            FOUND_EXACT,
            FOUND_PARTIAL,
            FOUND_MULTIPLE
        }

        public class CachedNpcValues
        {
            public long LastUpdateTime { get; set; }
            public byte HealthPercent { get; set; }

            public CachedNpcValues(long time, byte healthPercent)
            {
                LastUpdateTime = time;
                HealthPercent = healthPercent;
            }
        }

        public class CachedItemValues
        {
            public long LastUpdateTime { get; set; }

            public CachedItemValues(long lastUpdate, bool allowFurtherUpdate)
            {
                LastUpdateTime = lastUpdate;
            }
        }
    }
}
