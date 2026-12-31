using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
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
        private readonly SimpleDisposableLock _viewLock = new(LockRecursionPolicy.SupportsRecursion);

        private readonly GameClient[] _clientsBySessionId = new GameClient[ushort.MaxValue];

        private readonly Dictionary<string, HashSet<GameClient>> _clientsByIp = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _clientsByIpLock = new();

        private readonly Trie<GamePlayer> _playerNameTrie = new();
        private int _clientCount;

        public int ClientCount => _clientCount;
        public static ClientService Instance { get; }

        static ClientService()
        {
            Instance = new();
        }

        public override void BeginTick()
        {
            ProcessPostedActionsParallel();

            using (_viewLock)
            {
                _viewLock.EnterWriteLock();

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
                GameServiceUtils.HandleServiceException(e, Instance.ServiceName, client);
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
                        if (player != null && client.Player.ObjectState is GameObject.eObjectState.Active && GameServiceUtils.ShouldTick(player.NextWorldUpdate))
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
                GameServiceUtils.HandleServiceException(e, Instance.ServiceName, client);
            }
        }

        private static void Receive(GameClient client)
        {
            TickMonitor monitor = new();
            client.Receive();

            if (monitor.IsLongTick(out long elapsedMs) && log.IsWarnEnabled)
                log.Warn($"Long {Instance.ServiceName}.{nameof(Receive)} for {client.Account?.Name}({client.SessionID}) Time: {elapsedMs}ms");
        }

        private static void Send(GameClient client)
        {
            TickMonitor monitor = new();
            client.PacketProcessor.SendPendingPackets();

            if (monitor.IsLongTick(out long elapsedMs) && log.IsWarnEnabled)
                log.Warn($"Long {Instance.ServiceName}.{nameof(Send)} for {client.Account.Name}({client.SessionID}) Time: {elapsedMs}ms");
        }

        public void OnClientConnect(GameClient client)
        {
            GameClient registeredClient = _clientsBySessionId[client.SessionId.Value];

            if (registeredClient != null && log.IsWarnEnabled)
            {
                log.Warn($"A client with the same session ID ({client.SessionId.Value}) was already registered." +
                    $"(Client: {client})" +
                    $"(Existing Client: {registeredClient})");
            }

            // Let's just overwrite the existing client. Most likely `OnClientDisconnect` was not called for some reason.
            if (registeredClient != null && registeredClient != client)
                RemoveClientFromIpIndex(registeredClient);

            _clientsBySessionId[client.SessionId.Value] = client;
            AddClientToIpIndex(client);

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
            GameClient registeredClient = _clientsBySessionId[client.SessionId.Value];

            if (registeredClient == null && log.IsWarnEnabled)
                log.Warn($"A client with the session ID ({client.SessionId.Value}) was not registered. (Client: {client})");

            _clientsBySessionId[client.SessionId.Value] = null;
            RemoveClientFromIpIndex(client);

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
        }

        public void OnPlayerLeave(GamePlayer player)
        {
            _playerNameTrie.Remove(player.Name, player);
        }

        public GamePlayer GetPlayer<T>(CheckPlayerAction<T> action)
        {
            return GetPlayer(action, default);
        }

        public GamePlayer GetPlayer<T>(CheckPlayerAction<T> action, T actionArgument)
        {
            using (_viewLock)
            {
                _viewLock.EnterReadLock();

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

            using (_viewLock)
            {
                _viewLock.EnterReadLock();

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
            using (_viewLock)
            {
                _viewLock.EnterReadLock();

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

            using (_viewLock)
            {
                _viewLock.EnterReadLock();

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

        public GamePlayer GetPlayerByExactName(string playerName)
        {
            GamePlayer player = _playerNameTrie.FindExact(playerName);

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
            return GetClient(Predicate, accountName);

            static bool Predicate(GameClient client, string accountName)
            {
                return client.Account.Name.Equals(accountName, StringComparison.OrdinalIgnoreCase);
            }
        }

        public GameClient GetClientWithSameIp(GameClient otherClient)
        {
            if (otherClient == null)
                return null;

            string ipAddress = otherClient.IpAddress;

            if (string.IsNullOrEmpty(ipAddress))
                return null;

            lock (_clientsByIpLock)
            {
                if (!_clientsByIp.TryGetValue(ipAddress, out HashSet<GameClient> clients))
                    return null;

                foreach (GameClient client in clients)
                {
                    if (client == otherClient || client.Account == null)
                        continue;

                    if ((ePrivLevel) client.Account.PrivLevel <= ePrivLevel.Player)
                        return client;
                }
            }

            return null;
        }

        public List<GameClient> GetClientsByIpAddress(string ipAddress)
        {
            List<GameClient> result = GameLoop.GetListForTick<GameClient>();

            if (string.IsNullOrEmpty(ipAddress))
                return result;

            lock (_clientsByIpLock)
            {
                if (!_clientsByIp.TryGetValue(ipAddress, out HashSet<GameClient> clients))
                    return result;

                foreach (GameClient client in clients)
                    result.Add(client);
            }

            result.Sort(CompareClientsByAccountAndName);
            return result;
        }

        public List<List<GameClient>> GetSameIpClientGroups()
        {
            List<List<GameClient>> groups = [];

            lock (_clientsByIpLock)
            {
                foreach ((string ipAddress, HashSet<GameClient> clients) in _clientsByIp)
                {
                    if (string.IsNullOrEmpty(ipAddress) || clients.Count < 2)
                        continue;

                    List<GameClient> group = null;

                    foreach (GameClient client in clients)
                    {
                        if (client?.Account == null)
                            continue;

                        group ??= GameLoop.GetListForTick<GameClient>();
                        group.Add(client);
                    }

                    if (group is { Count: > 1 })
                    {
                        group.Sort(CompareClientsByAccountAndName);
                        groups.Add(group);
                    }
                }
            }

            groups.Sort(static (a, b) => string.Compare(a[0].IpAddress, b[0].IpAddress, StringComparison.OrdinalIgnoreCase));
            return groups;
        }

        private void AddClientToIpIndex(GameClient client)
        {
            string ipAddress = client?.IpAddress;

            if (string.IsNullOrEmpty(ipAddress))
                return;

            lock (_clientsByIpLock)
            {
                if (!_clientsByIp.TryGetValue(ipAddress, out HashSet<GameClient> clients))
                {
                    clients = [];
                    _clientsByIp.Add(ipAddress, clients);
                }

                clients.Add(client);
            }
        }

        private void RemoveClientFromIpIndex(GameClient client)
        {
            string ipAddress = client?.IpAddress;

            if (string.IsNullOrEmpty(ipAddress))
                return;

            lock (_clientsByIpLock)
            {
                if (!_clientsByIp.TryGetValue(ipAddress, out HashSet<GameClient> clients))
                    return;

                clients.Remove(client);

                if (clients.Count == 0)
                    _clientsByIp.Remove(ipAddress);
            }
        }

        private static int CompareClientsByAccountAndName(GameClient a, GameClient b)
        {
            int result = string.Compare(a.Account?.Name, b.Account?.Name, StringComparison.OrdinalIgnoreCase);
            return result != 0 ? result : string.Compare(a.Player?.Name, b.Player?.Name, StringComparison.OrdinalIgnoreCase);
        }

        public int SavePlayers()
        {
            List<GamePlayer> players = GetPlayers();

            foreach (GamePlayer player in players)
                player.SaveIntoDatabase();

            return players.Count;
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
            player.Out.SendNPCCreate(npc);

            if (npc.Inventory != null)
                player.Out.SendLivingEquipmentUpdate(npc);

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

        public static VisibilitySyncResult SyncPlayerVisibility(GamePlayer player, GamePlayer other, bool forceRecreate = false)
        {
            if (!IsValidPlayerPair(player, other))
                return VisibilitySyncResult.Invalid;

            // Ultimately, this is exclusively relying on server-side logic, and false positives can happen.
            // Worst case scenario, we're not sending a create packet, and the client will reply to updates with a creation request.
            // This typically happens if the other player isn't moving but we're leaving and reentering visible range rapidly.
            bool isKnown = player.PlayerObjectCache.IsPlayerKnown(other);

            if (!CanCreatePlayerForPlayer(player, other))
            {
                if (isKnown)
                {
                    RemovePlayerForPlayerInternal(player, other);
                    return VisibilitySyncResult.Removed;
                }

                return VisibilitySyncResult.NotVisible;
            }

            if (isKnown && !forceRecreate)
            {
                // Still refresh the sequence.
                player.PlayerObjectCache.SetPlayerKnown(other);
                return VisibilitySyncResult.AlreadyVisible;
            }

            CreatePlayerForPlayerInternal(player, other);
            return VisibilitySyncResult.Created;
        }

        public static void RemovePlayerForPlayer(GamePlayer player, GamePlayer playerToDelete)
        {
            if (!IsValidPlayerPair(player, playerToDelete))
                return;

            RemovePlayerForPlayerInternal(player, playerToDelete);
        }

        private static void CreatePlayerForPlayerInternal(GamePlayer player, GamePlayer playerToCreate)
        {
            player.Out.SendPlayerCreate(playerToCreate);
            player.Out.SendLivingEquipmentUpdate(playerToCreate);
            player.PlayerObjectCache.SetPlayerKnown(playerToCreate);
        }

        private static void RemovePlayerForPlayerInternal(GamePlayer player, GamePlayer playerToDelete)
        {
            player.Out.SendObjectRemove(playerToDelete);
            player.PlayerObjectCache.SetPlayerUnknown(playerToDelete);
        }

        private static bool IsValidPlayerPair(GamePlayer player, GamePlayer other)
        {
            return player != null && other != null && player != other;
        }

        private static bool CanCreatePlayerForPlayer(GamePlayer player, GamePlayer playerToCreate)
        {
            // Client state check ensures we don't send packets during log in before the cache is cleared by GameOpenRequestHandler.
            // Distance check is assumed to have been performed already.
            return player.Client.ClientState is GameClient.eClientState.Playing &&
                player.CanDetect(playerToCreate) &&
                playerToCreate.IsVisibleTo(player);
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

            if (monitor.IsLongTick(out long elapsedMs) && log.IsWarnEnabled)
                log.Warn($"Long {Instance.ServiceName}.{nameof(UpdateWorld)} for {player.Name}({player.ObjectID}) Time: {elapsedMs}ms");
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

            foreach (var pair in npcUpdateCache)
            {
                GameNPC cachedNpc = pair.Key;

                if (!inRangeSet.Contains(cachedNpc))
                    npcUpdateCache.Remove(cachedNpc);
            }

            GameObject targetObject = player.TargetObject;
            GameNPC pet = player.ControlledBrain?.Body;

            foreach (GameNPC npcInRange in inRangeSet)
            {
                if (!npcUpdateCache.TryGetValue(npcInRange, out CachedNpcValues cachedNpcValues))
                    CreateNpcForPlayerInternal(player, npcInRange);
                else if (GameServiceUtils.ShouldTick(cachedNpcValues.LastUpdateTime + Properties.WORLD_NPC_UPDATE_INTERVAL))
                    UpdateObjectForPlayerInternal(player, npcInRange, false);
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

            foreach (var item in itemUpdateCache)
            {
                GameStaticItem cachedItem = item.Key;

                if (!inRangeSet.Contains(cachedItem))
                    itemUpdateCache.Remove(cachedItem);
            }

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

            foreach (var door in doorUpdateCache)
            {
                GameDoorBase doorInCache = door.Key;

                if (!inRangeSet.Contains(doorInCache))
                    doorUpdateCache.Remove(doorInCache);
            }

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

            foreach (var house in houseUpdateCache)
            {
                House houseInCache = house.Key;

                if (!inRangeSet.Contains(houseInCache))
                    houseUpdateCache.Remove(houseInCache);
            }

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

        public enum VisibilitySyncResult
        {
            Invalid,        // Invalid arguments.
            NotVisible,     // Cannot see and wasn't known.
            AlreadyVisible, // Can see and already known.
            Created,        // Can see and wasn't known.
            Removed,        // Cannot see and was known.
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
