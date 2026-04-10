
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using Google.Api;
using JWT;
using JWT.Algorithms;
using JWT.Exceptions;
using JWT.Serializers;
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
        private static List<BlackthornWebSocket> connectedClients = new List<BlackthornWebSocket>();
        private string connectionToken = null; // Track the token for this specific connection
        public static ConcurrentDictionary<string, string> AccountTokens = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static ConcurrentDictionary<string, string> TokenXAccount = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);


        public static ConcurrentDictionary<string, BTPlayer> TokenXPlayer = new ConcurrentDictionary<string, BTPlayer>()
        {
        };
        public static string GetAccountToken(string accountName)
        {
            AccountTokens.TryGetValue(accountName, out string token);
            return token;
        }
        public static bool GetAccountNameByToken(string token, out string accName)
        {
            if (TokenXAccount.TryGetValue(token, out string name))
            {
                accName = name;
                return true;
            }
            accName = "";
            return false;
        }
        public static string GetPlayerToken(GamePlayer player)
        {
            if (player?.Client?.Account == null) return "";
            return GetAccountToken(player.Client.Account.Name);
        }
        public static string GetClientToken(GameClient client)
        {
            if (client?.Account == null) return "";
            return GetAccountToken(client.Account.Name);
        }

        public static void PushAccountHomeUpdate(string accountName)
        {
            string token = GetAccountToken(accountName);
            if (string.IsNullOrEmpty(token)) return;
            string json = Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                Type = BTWebSocketMessageType.AccountHomeUpdate,
                Data = new { }
            });
            _ = BTWebSocketServer.SendTo(token, json);
        }
        public static BTPlayer GetPlayerFromToken(string token)
        {
            BTPlayer tokenPlayer;
            TokenXPlayer.TryGetValue(token, out tokenPlayer);
            if (tokenPlayer != null)
            {
                if (tokenPlayer.Client == null || tokenPlayer.Client.ClientState != GameClient.eClientState.Playing || tokenPlayer.Client.Player.ObjectId != tokenPlayer.ObjectId || tokenPlayer.ObjectState != GameObject.eObjectState.Active)
                {
                    TokenXPlayer.TryRemove(token, out tokenPlayer);
                } else
                {
                    return tokenPlayer;
                }
            }
            foreach (var player in ClientService.Instance.GetPlayers())
            {
                string playerToken = GetPlayerToken(player);
                if (playerToken != null && playerToken == token)
                {
                    TokenXPlayer.TryAdd(token, player as BTPlayer);
                    return player as BTPlayer;
                }
            }
            return null;
        }

        /// <summary>
        /// Clean up stale tokens from AccountTokens dictionary for tokens that are no longer in AllOpenSockets
        /// </summary>
        public static void CleanupStaleTokens()
        {
            var staleTokens = AccountTokens
                .Where(kvp => !BTWebSocketServer.AllOpenSockets.ContainsKey(kvp.Value))
                .Select(kvp => kvp.Key)
                .ToList();

            int cleaned = 0;
            foreach (var account in staleTokens)
            {
                if (AccountTokens.TryRemove(account, out string removedToken))
                {
                    // Clean ALL three dictionaries
                    TokenXAccount.TryRemove(removedToken, out _);
                    TokenXPlayer.TryRemove(removedToken, out _);
                    cleaned++;
                }
            }

            if (cleaned > 0)
            {
                log.Info($"Cleaned up {cleaned} stale tokens (Active: {AccountTokens.Count})");
            }

            // Also clean zombie sockets (sockets without valid game clients)
            CleanupZombieSockets();
        }

        /// <summary>
        /// Clean up zombie WebSocket connections that don't have valid game clients
        /// </summary>
        private static void CleanupZombieSockets()
        {
            var zombieSockets = new List<string>();

            foreach (var socketEntry in BTWebSocketServer.AllOpenSockets)
            {
                string token = socketEntry.Key;

                // Check if this token has a valid account
                if (!TokenXAccount.TryGetValue(token, out string accountName))
                {
                    zombieSockets.Add(token);
                    continue;
                }

                // Check if this is the current token for this account (defensive layer)
                // If a new token was created for this account, this old token should be cleaned up
                if (AccountTokens.TryGetValue(accountName, out string currentToken) && currentToken != token)
                {
                    log.Debug($"Found old token for {accountName} - current token differs, marking as zombie");
                    zombieSockets.Add(token);
                    continue;
                }

                // Check if there is a valid game client for this account
                if (ClientService.Instance.GetClientFromAccountName(accountName) == null)
                {
                    zombieSockets.Add(token);
                }
            }

            // Clean up zombie sockets
            if (zombieSockets.Count > 0)
            {
                foreach (var token in zombieSockets)
                {
                    if (BTWebSocketServer.AllOpenSockets.TryRemove(token, out var socket))
                    {
                        try
                        {
                            socket?.Dispose();
                        }
                        catch { }
                    }

                    // Clean up associated data
                    var accountsToRemove = AccountTokens
                        .Where(kvp => kvp.Value == token)
                        .Select(kvp => kvp.Key)
                        .ToList();

                    foreach (var account in accountsToRemove)
                    {
                        AccountTokens.TryRemove(account, out _);
                    }

                    TokenXAccount.TryRemove(token, out _);
                    TokenXPlayer.TryRemove(token, out _);
                }

                log.Info($"Cleaned up {zombieSockets.Count} zombie WebSocket connections");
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
                string accountName = client.Account.Name;
                if (AccountTokens.TryGetValue(accountName, out string token))
                {
                    // Only cleanup if WebSocket is also gone
                    if (!BTWebSocketServer.AllOpenSockets.ContainsKey(token))
                    {
                        AccountTokens.TryRemove(accountName, out _);
                        TokenXAccount.TryRemove(token, out _);
                        TokenXPlayer.TryRemove(token, out _);
                        log.Debug($"Cleaned up token on client disconnect for {accountName}");
                    }
                }
            }
        }

        protected override void OnOpen()
        {
            connectedClients.Add(this);
        }

        public void SetConnectionToken(string token)
        {
            connectionToken = token;
        }


        public static void SendInspect(GamePlayer target)
        {
            foreach (var socket in connectedClients)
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
                        DPS_AF  = a.DPS_AF
                    }).ToList()
                };

                dynamic msg = new
                {
                    Type = BTWebSocketMessageType.PlayerInspect,
                    Data = JsonConvert.SerializeObject(iii)
                };
                string str = JsonConvert.SerializeObject(msg);

                socket.Send(str);
            }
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
            log.Info($"WebSocket OnClose called");
            log.Info($"WebSocket OnClose called");
            connectedClients.Remove(this);
            
            // Clean up from AccountTokens dictionary if we have a token for this connection
            if (!string.IsNullOrEmpty(connectionToken))
            {
                var accountsToRemove = AccountTokens
                    .Where(kvp => kvp.Value == connectionToken)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var account in accountsToRemove)
                {
                    AccountTokens.TryRemove(account, out _);
                    log.Info($"Removed account token for {account} on WebSocket close");
                }
                
                // Also clean up from TokenXPlayer if this token exists there
                TokenXPlayer.TryRemove(connectionToken, out _);
            }
        }

        protected override void OnMessage(MessageEventArgs e)
        {
            var msg = e.Data == "BALUS"
                      ? "Are you kidding?"
                      : "I'm not available now.";


            Dictionary<BTWebSocketMessageType, WebSocketMessageHandler> handlers = new Dictionary<BTWebSocketMessageType, WebSocketMessageHandler>()
            {
                { BTWebSocketMessageType.Login, new WebSocketMessageHandler_Login() }, 
            };

            Console.WriteLine($"received message from id {this.ID}    {e.Data}");
            try
            {
              //  Context.Headers.Add("hi", "22");

                
                WebSocketBaseMessage baseMessage = JsonConvert.DeserializeObject<WebSocketBaseMessage>(e.Data);
                Console.WriteLine($"Message type {baseMessage.Type}");
                Console.WriteLine($"Message data {baseMessage.Data}");
          
                /*
                if (handlers.ContainsKey(baseMessage.Type))
                {
                    Console.WriteLine($"Have handler :)");
                    WebSocketMessageHandler handler = handlers[baseMessage.Type];
                    try
                    {
                        string toSend = handler.Handle(baseMessage.Data);
                        if (toSend != null)
                        {
                            Console.WriteLine($"Sending to user: {toSend}");
                            Send(toSend);
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"blew up {ex.Message}");

                    }

                }
                else
                {
                    Console.WriteLine($"No handler for {baseMessage.Type}");
                }
                */
                Send(msg);


            }
            catch (Exception ex)
            {
                Console.WriteLine($"blewwww up {ex.Message}");

            }


            //WebSocketMessage message = Newtonsoft.Json.JsonConvert.DeserializeAnonymousType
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
        AccountHomeUpdate = 18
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

            try
            {
                IJsonSerializer serializer = new JsonNetSerializer();
                IDateTimeProvider provider = new UtcDateTimeProvider();
                IJwtValidator validator = new JwtValidator(serializer, provider);
                IBase64UrlEncoder urlEncoder = new JwtBase64UrlEncoder();
                IJwtDecoder decoder = new JwtDecoder(serializer, validator, urlEncoder, ApiHost.algorithm);

                var json = decoder.Decode(type.jwt);
                dynamic obj = Newtonsoft.Json.JsonConvert.DeserializeObject<dynamic>(json);

                string account = obj.account;
                BlackthornWebSocket.AccountTokens.AddOrUpdate(account, type.jwt, (key, oldValue) => type.jwt);
                BlackthornWebSocket.TokenXAccount.AddOrUpdate(type.jwt, account, (key, oldValue) => account);
          

                BTWebSocketServer.AllOpenSockets.TryAdd(type.jwt, webSocket);
                return type.jwt;

            }
            catch (TokenNotYetValidException)
            {
                Console.WriteLine("Token is not valid yet");
            }
            catch (TokenExpiredException)
            {
                Console.WriteLine("Token has expired");
            }
            catch (SignatureVerificationException)
            {
                Console.WriteLine("Token has invalid signature");
            }
            /*
            var token = new JwtSecurityToken(type.jwt);
            foreach (var claim in token.Claims)
            {
                Console.WriteLine($"Claim {claim.Type} = {claim.Value}");
            }
            string account = token.Claims.Where(a => a.Type == "account").FirstOrDefault()?.Value;
            Console.WriteLine($"account {account}");
            BlackthornWebSocket.AccountTokens.AddOrUpdate(account, type.jwt, (key, oldValue) => type.jwt);
            Console.WriteLine("Done");*/
            return null;
        }

    }
    public class WebSocketMessageHandler_SearchMarket : WebSocketMessageHandler
    {
        public override string Handle(WebSocket webSocket, string data)
        {
            WebSocketMessageDto_SearchMarket type = Newtonsoft.Json.JsonConvert.DeserializeObject<WebSocketMessageDto_SearchMarket>(data);
            Console.WriteLine($"searching market {type.SearchTerm}  - {type.SearchType}");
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