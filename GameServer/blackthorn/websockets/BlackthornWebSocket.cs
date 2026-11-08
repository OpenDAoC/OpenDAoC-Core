
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.API.Realtime;
using DOL.GS.Bots;
using Google.Api;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net.Sockets;
using System.Net.WebSockets;
using WebSocketSharp;
using WebSocketSharp.Server;
using WebSocket = System.Net.WebSockets.WebSocket;

namespace BlackthornLauncher
{
    public class BlackthornWebSocket : WebSocketBehavior
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static System.Timers.Timer _cleanupTimer;
        private static bool _initialized = false;
        private static readonly ConcurrentDictionary<BlackthornWebSocket, byte> connectedClients = new();
        private string connectionToken = null; // Track the token for this specific connection


        public static ConcurrentDictionary<string, BTPlayer> TokenXPlayer = new ConcurrentDictionary<string, BTPlayer>()
        {
        };

        internal static void RegisterBotToken(string token, BotPlayer bot)
        {
            if (string.IsNullOrWhiteSpace(token) || bot == null)
                return;

            if (TokenXPlayer.TryGetValue(token, out BTPlayer current) && ReferenceEquals(current, bot))
                return;

            TokenXPlayer[token] = bot;
        }

        internal static void UnregisterBotToken(string token)
        {
            if (!string.IsNullOrWhiteSpace(token))
                TokenXPlayer.TryRemove(token, out _);
        }

        private static bool IsLiveBotMapping(KeyValuePair<string, BTPlayer> mapping)
        {
            return mapping.Value is BotPlayer bot
                && bot.ObjectState != GameObject.eObjectState.Deleted
                && bot.QuestClient.Enabled
                && bot.Client?.Account != null
                && string.Equals(bot.Client.Account.AccessToken, mapping.Key, StringComparison.Ordinal);
        }

        internal static bool IsLiveBotToken(string token)
        {
            return !string.IsNullOrEmpty(token)
                && TokenXPlayer.TryGetValue(token, out BTPlayer player)
                && IsLiveBotMapping(new KeyValuePair<string, BTPlayer>(token, player));
        }

        public static IBlackthornTokenResolver TokenResolverOverride { get; set; }

        private static readonly ConcurrentDictionary<string, CachedAccessToken> AccountTokenCache =
            new ConcurrentDictionary<string, CachedAccessToken>(StringComparer.OrdinalIgnoreCase);

        private const int AccountTokenCacheSeconds = 300;

        // An account without a token is remembered only briefly. Every path that issues a token (LoginRouteHandler)
        // caches it straight away, which replaces this entry, so the short window only saves repeated database reads.
        private const int MissingAccountTokenCacheSeconds = 10;

        public static string GetAccountToken(string accountName)
        {
            if (TokenResolverOverride != null)
                return TokenResolverOverride.GetAccountToken(accountName);

            if (string.IsNullOrWhiteSpace(accountName))
            {
                return string.Empty;
            }

            accountName = accountName.Trim();
            GameClient connectedClient = ClientService.Instance.GetClientFromAccountName(accountName);
            if (!string.IsNullOrWhiteSpace(connectedClient?.Account?.AccessToken))
            {
                CacheAccountToken(accountName, connectedClient.Account.AccessToken);
                return connectedClient.Account.AccessToken;
            }

            return GetStoredAccountToken(accountName);
        }

        // The cached or database token, for an account whose connected client (if any) has none. Expects a trimmed name.
        private static string GetStoredAccountToken(string accountName)
        {
            if (AccountTokenCache.TryGetValue(accountName, out CachedAccessToken cachedToken)
                && cachedToken.ExpiresAtUtc > DateTime.UtcNow)
            {
                return cachedToken.Token;
            }

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(accountName, false);
            string token = account?.AccessToken ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(token))
            {
                CacheAccountToken(accountName, token);
            }
            else
            {
                AccountTokenCache[accountName] = new CachedAccessToken(string.Empty, DateTime.UtcNow.AddSeconds(MissingAccountTokenCacheSeconds));
            }

            return token;
        }

        public static void CacheAccountToken(string accountName, string token)
        {
            if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            accountName = accountName.Trim();
            DateTime now = DateTime.UtcNow;

            // Pushes call this for every event, so leave an entry that already holds this token and still has most
            // of its lifetime left instead of replacing it each time.
            if (AccountTokenCache.TryGetValue(accountName, out CachedAccessToken cachedToken)
                && string.Equals(cachedToken.Token, token, StringComparison.Ordinal)
                && cachedToken.ExpiresAtUtc > now.AddSeconds(AccountTokenCacheSeconds / 2))
            {
                return;
            }

            AccountTokenCache[accountName] = new CachedAccessToken(token, now.AddSeconds(AccountTokenCacheSeconds));
        }

        public static bool GetAccountNameByToken(string token, out string accName)
        {
            if (TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims))
            {
                accName = claims.AccountName;
                return true;
            }
            accName = "";
            return false;
        }
        public static string GetPlayerToken(GamePlayer player)
        {
            return GetClientToken(player?.Client);
        }
        public static string GetClientToken(GameClient client)
        {
            DbAccount account = client?.Account;
            if (account == null) return "";

            // This client is the connected one GetAccountToken would find by scanning every client, and
            // LoginRouteHandler keeps its AccessToken in step with the database, so read it directly.
            string token = account.AccessToken;
            if (TokenResolverOverride == null && !string.IsNullOrWhiteSpace(token))
            {
                CacheAccountToken(account.Name, token);
                return token;
            }

            if (TokenResolverOverride != null || string.IsNullOrWhiteSpace(account.Name))
                return GetAccountToken(account.Name);

            // Scanning the client list would only find this same client and its empty token.
            return GetStoredAccountToken(account.Name.Trim());
        }

        public static void PushAccountHomeUpdate(string accountName)
        {
            string token = GetAccountToken(accountName);
            if (string.IsNullOrEmpty(token)) return;
            _ = LauncherSignalRNotifier.NotifyAccountHomeUpdatedAsync(token);
        }

        public static void PushFriendPresenceUpdate(
            string accountName,
            FriendPresenceUpdateMessage message)
        {
            if (string.IsNullOrWhiteSpace(accountName) || message == null)
            {
                return;
            }

            _ = LauncherSignalRNotifier.NotifyFriendPresenceUpdatedAsync(accountName, message);
        }

        public static void PushFriendGraphUpdate(
            string accountName,
            FriendGraphUpdateMessage message)
        {
            if (string.IsNullOrWhiteSpace(accountName) || message == null)
            {
                return;
            }

            _ = LauncherSignalRNotifier.NotifyFriendGraphUpdatedAsync(accountName, message);
        }

        public static void PushOpenWindow(string token, WebSocketMessageDto_OpenWindow dto, object extraData = null)
        {
            if (string.IsNullOrEmpty(token) || dto == null)
            {
                return;
            }

            string extraDataJson = extraData == null ? null : JsonConvert.SerializeObject(extraData);
            _ = LauncherSignalRNotifier.NotifyOpenWindowAsync(token, dto.WindowName, dto.Scale, extraDataJson);
        }

        public static void PushOpenLink(string token, string link)
        {
            if (string.IsNullOrEmpty(token) || string.IsNullOrWhiteSpace(link))
            {
                return;
            }

            string messageJson = JsonConvert.SerializeObject(new
            {
                Type = BTWebSocketMessageType.OpenLink,
                Data = new
                {
                    Link = "discordinvite",
                    Param = link
                }
            });

            _ = SendToLauncherAsync(token, messageJson);
        }

        public static void PushCloseWindow(string token, string windowName)
        {
            if (string.IsNullOrEmpty(token) || string.IsNullOrWhiteSpace(windowName))
            {
                return;
            }

            _ = LauncherSignalRNotifier.NotifyCloseWindowAsync(token, windowName);
        }

        public static void PushCurrentCraftQueue(string token, List<string> idnbs)
        {
            if (string.IsNullOrEmpty(token))
            {
                return;
            }

            _ = LauncherSignalRNotifier.NotifyCurrentCraftQueueAsync(token, idnbs ?? new List<string>());
        }

        public static bool HasActiveLauncherConnection(string token)
        {
            return LauncherSignalRNotifier.HasConnectionsForToken(token);
        }

        public static System.Threading.Tasks.Task<bool> SendToLauncherAsync(string token, string messageJson, int maxConnections = 0 /* 0 means no limit on connections */)
        {
            return LauncherSignalRNotifier.SendTokenMessageAsync(token, messageJson, maxConnections);
        }

        public static IReadOnlyCollection<string> GetConnectedLauncherTokens()
        {
            return LauncherHubConnectionStore.GetConnectedTokens();
        }

        public static int GetActiveLauncherConnectionCount()
        {
            return LauncherHubConnectionStore.CountConnections();
        }

        public static BTPlayer GetPlayerFromToken(string token)
        {
            if (TokenResolverOverride != null)
                return TokenResolverOverride.GetPlayerFromToken(token);

            if (!TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims))
            {
                return null;
            }

            BTPlayer tokenPlayer;
            TokenXPlayer.TryGetValue(token, out tokenPlayer);
            if (tokenPlayer != null)
            {
                // A bot can be temporarily inactive while changing regions or waiting for its
                // fake client to enter the world. Keep its owned token through that gap; the
                // quest client unregisters it when the bot is actually disposed.
                if (tokenPlayer is BotPlayer bot
                    && bot.QuestClient.Enabled
                    && bot.ObjectState != GameObject.eObjectState.Deleted
                    && bot.Client?.Account != null
                    && string.Equals(bot.Client.Account.Name, claims.AccountName, StringComparison.OrdinalIgnoreCase)
                    && ReferenceEquals(bot.Client.Player, bot))
                {
                    return bot.Client.ClientState == GameClient.eClientState.Playing
                        && bot.ObjectState == GameObject.eObjectState.Active
                        ? bot
                        : null;
                }

                if (tokenPlayer.Client == null || tokenPlayer.Client.Account == null || !string.Equals(tokenPlayer.Client.Account.Name, claims.AccountName, StringComparison.OrdinalIgnoreCase) || tokenPlayer.Client.ClientState != GameClient.eClientState.Playing || tokenPlayer.Client.Player.ObjectId != tokenPlayer.ObjectId || tokenPlayer.ObjectState != GameObject.eObjectState.Active)
                {
                    TokenXPlayer.TryRemove(token, out tokenPlayer);
                } else
                {
                    return tokenPlayer;
                }
            }

            GameClient client = ClientService.Instance.GetClientFromAccountName(claims.AccountName);
            BTPlayer playerFromClient = client?.Player as BTPlayer;
            if (playerFromClient != null && playerFromClient.Client.ClientState == GameClient.eClientState.Playing && playerFromClient.ObjectState == GameObject.eObjectState.Active)
            {
                TokenXPlayer[token] = playerFromClient;
                return playerFromClient;
            }

            return null;
        }

        /// <summary>
        /// Clean up cached player references for tokens that no longer have active launcher connections
        /// </summary>
        public static void CleanupStaleTokens()
        {
            List<string> staleTokens = new();
            foreach (KeyValuePair<string, BTPlayer> mapping in TokenXPlayer)
            {
                // Autonomous bots use the HTTP API directly and intentionally do not have a
                // launcher SignalR connection. Their mapping is live until BotQuestClient.Dispose.
                if (IsLiveBotMapping(mapping) || HasActiveLauncherConnection(mapping.Key))
                    continue;

                staleTokens.Add(mapping.Key);
            }

            int cleaned = 0;
            foreach (var token in staleTokens)
            {
                if (TokenXPlayer.TryRemove(token, out _))
                {
                    cleaned++;
                }
            }

            if (cleaned > 0)
            {
                log.Info($"Cleaned up {cleaned} stale player token references");
            }

            // Also clean zombie launcher mappings (tokens without valid clients or current access tokens)
            CleanupZombieSockets();

            CleanupExpiredAccountTokens(DateTime.UtcNow);
        }

        private static void CleanupExpiredAccountTokens(DateTime now)
        {
            foreach (KeyValuePair<string, CachedAccessToken> pair in AccountTokenCache)
            {
                if (pair.Value.ExpiresAtUtc <= now
                    && AccountTokenCache.TryGetValue(pair.Key, out CachedAccessToken current)
                    && ReferenceEquals(current, pair.Value))
                {
                    AccountTokenCache.TryRemove(pair.Key, out _);
                }
            }
        }

        /// <summary>
        /// Clean up cached token mappings that don't have valid game clients or current access tokens
        /// </summary>
        private static void CleanupZombieSockets()
        {
            var zombieTokens = new List<string>();

            foreach (KeyValuePair<string, BTPlayer> mapping in TokenXPlayer)
            {
                if (IsLiveBotMapping(mapping))
                    continue;

                string token = mapping.Key;
                if (!BlackthornJwtHelper.TryDecode(token, out BlackthornJwtClaims claims, out _))
                {
                    zombieTokens.Add(token);
                    continue;
                }

                string accountName = claims.AccountName;

                if (!string.Equals(GetAccountToken(accountName), token, StringComparison.Ordinal))
                {
                    log.Debug($"Found old token for {accountName} - current token differs, removing cached launcher mapping");
                    zombieTokens.Add(token);
                    continue;
                }

                if (!HasActiveLauncherConnection(token) || ClientService.Instance.GetClientFromAccountName(accountName) == null)
                {
                    zombieTokens.Add(token);
                }
            }

            if (zombieTokens.Count > 0)
            {
                foreach (var token in zombieTokens)
                {
                    TokenXPlayer.TryRemove(token, out _);
                }

                log.Info($"Cleaned up {zombieTokens.Count} zombie launcher token mappings");
            }
        }

        /// <summary>
        /// Initialize token cleanup timer and event hooks
        /// </summary>
        public static void InitializeCleanup()
        {
            if (_initialized) return;
            _initialized = true;

            // Start cleanup timer (5 minutes)
            _cleanupTimer = new System.Timers.Timer(1000 * 60 * 5);
            _cleanupTimer.Elapsed += (sender, e) => CleanupStaleTokens();
            _cleanupTimer.AutoReset = true;
            _cleanupTimer.Start();

            // Hook game client disconnect
            GameEventMgr.AddHandler(GameClientEvent.Disconnected, OnClientDisconnected);

            log.Info("Token cleanup timer started (5 minute interval)");
        }

        private static void OnClientDisconnected(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GameClient client && client.Account != null)
            {
                string token = client.Account.AccessToken;
                if (!string.IsNullOrEmpty(token) && !IsLiveBotToken(token) && !HasActiveLauncherConnection(token))
                {
                    TokenXPlayer.TryRemove(token, out _);
                    log.Debug($"Cleaned up token on client disconnect for {client.Account.Name}");
                }
            }

            CleanupExpiredAccountTokens(DateTime.UtcNow);
        }

        protected override void OnOpen()
        {
            connectedClients.TryAdd(this, 0);
        }

        public void SetConnectionToken(string token)
        {
            connectionToken = token;
        }


        public static void SendInspect(GamePlayer target)
        {
            WebSocketMessageDto_PlayerInspect iii = new WebSocketMessageDto_PlayerInspect()
            {
                PlayerName = target.Name,
                Items = target.Inventory.VisibleItems.Select(a => new InspectItem()
                {
                    Slot = (eInventorySlot)a.SlotPosition,
                    Model = a.Model,
                    Name = a.Name,
                    Bonuses = new List<int>(),
                    SPD_ABS = a.SPD_ABS,
                    DPS_AF = a.DPS_AF
                }).ToList()
            };

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.PlayerInspect,
                Data = JsonConvert.SerializeObject(iii)
            };
            string str = JsonConvert.SerializeObject(msg);

            foreach (KeyValuePair<BlackthornWebSocket, byte> entry in connectedClients)
                entry.Key.Send(str);
        }
        public static void SendMarketResults(IList<DbInventoryItem> items)
        {/*
            foreach (var socket in connectedClients)
            {
                
            }*/
        }


        protected override void OnClose(CloseEventArgs e)
        {
            log.Info($"WebSocket OnClose called");
            connectedClients.TryRemove(this, out _);

            if (!string.IsNullOrEmpty(connectionToken))
            {
                TokenXPlayer.TryRemove(connectionToken, out _);
            }
        }

        protected override void OnError(ErrorEventArgs e)
        {
            // An errored connection may not reach the normal close callback.
            // Remove it here so the static registry cannot retain the socket.
            connectedClients.TryRemove(this, out _);
            if (!string.IsNullOrEmpty(connectionToken))
                TokenXPlayer.TryRemove(connectionToken, out _);
        }

        protected override void OnMessage(MessageEventArgs e)
        {
            var msg = e.Data == "BALUS"
                      ? "Are you kidding?"
                      : "I'm not available now.";


            try
            {
              //  Context.Headers.Add("hi", "22");

                
                WebSocketBaseMessage baseMessage = JsonConvert.DeserializeObject<WebSocketBaseMessage>(e.Data);
          
                /*
                if (handlers.ContainsKey(baseMessage.Type))
                {
                    WebSocketMessageHandler handler = handlers[baseMessage.Type];
                    try
                    {
                        string toSend = handler.Handle(baseMessage.Data);
                        if (toSend != null)
                        {
                            Send(toSend);
                        }
                    }
                    catch (Exception)
                    {

                    }

                }
                else
                {
                }
                */
                Send(msg);


            }
            catch (Exception)
            {

            }


            //WebSocketMessage message = Newtonsoft.Json.JsonConvert.DeserializeAnonymousType
        }

        public static bool TryGetCurrentTokenClaims(string token, out BlackthornJwtClaims claims)
        {
            if (TokenResolverOverride != null)
                return TokenResolverOverride.TryGetCurrentTokenClaims(token, out claims);

            claims = null;
            return BlackthornJwtHelper.TryDecode(token, out claims, out _)
                && string.Equals(GetAccountToken(claims.AccountName), token, StringComparison.Ordinal);
        }

        private sealed class CachedAccessToken
        {
            public CachedAccessToken(string token, DateTime expiresAtUtc)
            {
                Token = token;
                ExpiresAtUtc = expiresAtUtc;
            }

            public string Token { get; }
            public DateTime ExpiresAtUtc { get; }
        }
    }

    public enum BTWebSocketMessageType : int
    {
        Login = 1,
        PlayerInspect = 2,
        MarketResults = 3,
        OpenWindow = 4,
        UpdateInventory = 5,
        ClientState = 6,
        UpdateQuestProgress = 7,
        RefetchQuests = 8,
        OpenLink = 9,
        PartialInventoryUpdate = 10,
        AllMapObjects = 11,
        UpdateMapObjects = 12,
        PlayerInfo = 13,
        Dialog = 14,
        ItemDelve = 15,
        CurrentCraftQueue = 16,
        SpecSwap = 17,
        AccountHomeUpdate = 18,
        NameplateDistancePatch = 22,
        LootRollUpdate = 23,
        PlayerMoneyWeight = 25,
        ScoutReportUpdate = 26,
        CharacterSheet = 27,
        // 1-999 belongs to this enum. The launcher allocates its own client-side synthetic types
        // (built from named SignalR channels, wrapped in this envelope so one switch dispatches
        // everything) at 1001 and up, so nothing below 1000 can collide with them. Avoid 99: it is
        // still the legacy outbound heartbeat.
        GroupJoinRequest = 50,
        EnhanceRequestUpdate = 51
    }
    public class WebSocketBaseMessage
    {
        public BTWebSocketMessageType Type { get; set; }
        public string Data { get; set; }
    }
    public class WebSocketMessage<T>
    {
        public WebSocketMessageType Type { get; set; }
        public T Data { get; set; }
    }

    public class WebSocketMessageHandler
    {
        public virtual string Handle(WebSocket webSocket, string data)
        {

            return null;
        }
    }
    public class WebSocketMessageHandler_Login : WebSocketMessageHandler
    {
        public override string Handle(WebSocket webSocket, string data)
        {
            WebSocketMessageDto_Login type = Newtonsoft.Json.JsonConvert.DeserializeObject<WebSocketMessageDto_Login>(data);

            if (BlackthornJwtHelper.TryDecode(type.jwt, out BlackthornJwtClaims claims, out string error))
            {
                if (string.Equals(BlackthornWebSocket.GetAccountToken(claims.AccountName), type.jwt, StringComparison.Ordinal))
                {
                    return type.jwt;
                }


            }
            return null;
        }

    }
    public class WebSocketMessageHandler_SearchMarket : WebSocketMessageHandler
    {
        public override string Handle(WebSocket webSocket, string data)
        {
            WebSocketMessageDto_SearchMarket type = Newtonsoft.Json.JsonConvert.DeserializeObject<WebSocketMessageDto_SearchMarket>(data);
            eMarketSearchType searchType = (eMarketSearchType)Enum.Parse(typeof(eMarketSearchType), type.SearchType, true);

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.MarketResults,
                Data = JsonConvert.SerializeObject(new {})
            };
            return JsonConvert.SerializeObject(msg);

        }

    }
    public class WebSocketMessageDto
    {
    }
    public class WebSocketMessageDto_Login : WebSocketMessageDto
    {
        public string jwt
        {
            get;
            set;
        }
    }
    public class WebSocketMessageDto_SearchMarket : WebSocketMessageDto
    {
        public string SearchTerm
        {
            get;
            set;
        }
        public string SearchType
        {
            get;
            set;
        }
    }
    public class WebSocketMessageDto_PlayerInspect : WebSocketMessageDto
    {
        public string PlayerName
        {
            get;
            set;
        }
        public List<InspectItem> Items
        {
            get;
            set;
        }
    }
    public class InspectItem
    {
        public eInventorySlot Slot
        {
            get;
            set;
        }
        public string Name
        {
            get;
            set;
        }
        public int Model
        {
            get;
            set;
        }
        public List<int> Bonuses
        {
            get;
            set;
        }
        public double DPS_AF
        {
            get;
            set;
        }
        public double SPD_ABS
        {
            get;
            set;
        }
    }

    public class WebSocketMessageDto_MarketResults : WebSocketMessageDto
    {
        public List<DbInventoryItem> Items
        {
            get;
            set;
        }
    }
    public class WebSocketMessageDto_OpenWindow : WebSocketMessageDto
    {
        public string WindowName
        {
            get;
            set;
        }
        public int Scale
        {
            get;
            set;
        } = 100; // default to 100% scale
    }
    
    public class WebSocketMessageDto_OpenTip : WebSocketMessageDto_OpenWindow
    {
        public int TipID
        {
            get;
            set;
        }
    }

    public class WebSocketMessageDto_OpenPatchNotes : WebSocketMessageDto_OpenWindow
    {
        public List<string> PatchNotes
        {
            get;
            set;
        }
    }

    public class WebSocketMessageDto_OpenWebsite: WebSocketMessageDto
    {
        public string Link
        {
            get;
            set;
        }

        public string Param
        {
            get;
            set;
        }
    }
}
