using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS.API.Realtime
{
    public static class LauncherSignalRNotifier
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static IHubContext<LauncherHub, ILauncherHubClient> _hubContext;

        public static void Configure(IHubContext<LauncherHub, ILauncherHubClient> hubContext)
        {
            _hubContext = hubContext;
        }

        public static bool HasConnectionsForToken(string token)
        {
            return TryGetConnectionForToken(token, out _);
        }

        public static bool HasOpenWindowForToken(string token, string windowName)
        {
            if (_hubContext == null || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(windowName))
            {
                return false;
            }

            if (!BlackthornWebSocket.TryGetCurrentTokenClaims(token, out _))
            {
                return false;
            }

            return LauncherHubConnectionStore.HasOpenWindowForToken(token, windowName);
        }

        public static async Task<bool> SendTokenMessageAsync(string token, string messageJson, int maxConnections = 0 /* 0 means no limit on connections */)
        {
            if (!TryGetConnectionForToken(token, out string connectionId))
            {
                if (Properties.LAUNCHER_DEBUG_LOGGING)
                {
                    log.Warn($"SignalR ServerMessage skipped because no active launcher connections were found for the token: recipient={DescribeTokenRecipient(token)}, message={DescribeServerMessage(messageJson)}");
                }

                return false;
            }

            if (maxConnections < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxConnections));
            }

            ILauncherHubClient client = _hubContext.Clients.Client(connectionId);
            var state = (client, messageJson);
            await SendToConnection(
                connectionId,
                "ServerMessage",
                state,
                static value => value.client.ServerMessage(value.messageJson));

            return true;
        }

        public static Task<bool> NotifyClientStateAsync(string token, int state)
        {
            return SendToTokenConnections(
                token,
                "ClientStateUpdated",
                new ClientStateUpdateMessage { State = state },
                static (client, message) => client.ClientStateUpdated(message));
        }

        public static Task<bool> NotifyActiveWeaponSlotAsync(string token, int slot)
        {
            return SendToTokenConnections(
                token,
                "ActiveWeaponSlotUpdated",
                new ActiveWeaponSlotUpdateMessage { Slot = slot },
                static (client, message) => client.ActiveWeaponSlotUpdated(message));
        }

        public static Task<bool> NotifyStatusEffectsAsync(string token, StatusEffectsUpdateMessage message)
        {
            if (message == null)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnections(token, "StatusEffectsUpdated", message,
                static (client, value) => client.StatusEffectsUpdated(value));
        }

        public static Task<bool> NotifyStatusEffectsChangedAsync(string token, StatusEffectsChangeMessage message)
        {
            if (message == null)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnections(token, "StatusEffectsChanged", message,
                static (client, value) => client.StatusEffectsChanged(value));
        }

        public static Task<bool> NotifyFloatingUiEventAsync(string token, FloatingUiEventMessage message)
        {
            if (message == null)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnections(token, "FloatingUiEventReceived", message,
                static (client, value) => client.FloatingUiEventReceived(value));
        }

        public static Task<bool> NotifySpecSwapAsync(string token, string characterName, int previousSpecSwapId, int newSpecSwapId)
        {
            return SendToTokenConnections(
                token,
                "SpecSwapUpdated",
                new SpecSwapUpdateMessage
                {
                    CharacterName = characterName,
                    PreviousSpecSwapId = previousSpecSwapId,
                    NewSpecSwapId = newSpecSwapId,
                },
                static (client, message) => client.SpecSwapUpdated(message));
        }

        public static Task<bool> NotifyRefetchQuestsAsync(string token)
        {
            return SendToTokenConnections(token, "RefetchQuests", 0,
                static (client, _) => client.RefetchQuests());
        }

        public static Task<bool> NotifyRefetchExplorationPolygonsAsync(string token, int zoneId)
        {
            return SendToTokenConnections(
                token,
                "RefetchExplorationPolygons",
                new RefetchExplorationPolygonsMessage { ZoneId = zoneId },
                static (client, message) => client.RefetchExplorationPolygons(message));
        }

        public static Task<bool> NotifyAccountHomeUpdatedAsync(string token)
        {
            return SendToTokenConnections(token, "AccountHomeUpdated", 0,
                static (client, _) => client.AccountHomeUpdated());
        }

        public static Task<bool> NotifyFriendPresenceUpdatedAsync(
            string accountName,
            FriendPresenceUpdateMessage message)
        {
            if (message == null)
            {
                return Task.FromResult(false);
            }

            return SendToAccountConnections(
                accountName,
                "FriendPresenceUpdated",
                message,
                static (client, value) => client.FriendPresenceUpdated(value));
        }

        public static Task<bool> NotifyFriendGraphUpdatedAsync(
            string accountName,
            FriendGraphUpdateMessage message)
        {
            if (message == null)
            {
                return Task.FromResult(false);
            }

            return SendToAccountConnections(
                accountName,
                "FriendGraphUpdated",
                message,
                static (client, value) => client.FriendGraphUpdated(value));
        }

        public static Task<bool> NotifyInventoryUpdatedAsync(string token)
        {
            return SendToTokenConnections(token, "InventoryUpdated", 0,
                static (client, _) => client.InventoryUpdated());
        }

        public static Task<bool> NotifyPartialInventoryUpdatedAsync(string token, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(
                token,
                "PartialInventoryUpdated",
                new PartialInventoryUpdateMessage { Updates = updates },
                static (client, message) => client.PartialInventoryUpdated(message));
        }

        public static Task<bool> NotifyAccountVaultUpdatedAsync(string token, string vaultType, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(
                token,
                "AccountVaultUpdated",
                new AccountVaultUpdateMessage
                {
                    VaultType = vaultType,
                    Updates = updates,
                },
                static (client, message) => client.AccountVaultUpdated(message));
        }

        public static Task<bool> NotifyHouseVaultUpdatedAsync(string token, int houseNumber, int vaultIndex, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(
                token,
                "HouseVaultUpdated",
                new HouseVaultUpdateMessage
                {
                    HouseNumber = houseNumber,
                    VaultIndex = vaultIndex,
                    Updates = updates,
                },
                static (client, message) => client.HouseVaultUpdated(message));
        }

        public static Task<bool> NotifyHouseVaultSelectedAsync(string token, int houseNumber, int vaultIndex)
        {
            return SendToTokenConnections(
                token,
                "HouseVaultSelected",
                new HouseVaultSelectedMessage
                {
                    HouseNumber = houseNumber,
                    VaultIndex = vaultIndex,
                },
                static (client, message) => client.HouseVaultSelected(message));
        }

        public static Task<bool> NotifyConsignmentMerchantUpdatedAsync(string token, int houseNumber, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(
                token,
                "ConsignmentMerchantUpdated",
                new ConsignmentMerchantUpdateMessage
                {
                    HouseNumber = houseNumber,
                    Updates = updates,
                },
                static (client, message) => client.ConsignmentMerchantUpdated(message));
        }

        public static Task<bool> NotifyConsignmentMerchantSelectedAsync(string token, int houseNumber)
        {
            return SendToTokenConnections(
                token,
                "ConsignmentMerchantSelected",
                new ConsignmentMerchantSelectedMessage { HouseNumber = houseNumber },
                static (client, message) => client.ConsignmentMerchantSelected(message));
        }

        public static async Task<bool> NotifyMapObjectsAsync(string token, BTWebSocketMessageType messageType, List<BTUIMapMarker> mapMarkers)
        {
            Lazy<MapObjectsUpdateMessage> message = new Lazy<MapObjectsUpdateMessage>(() => MapObjectsUpdateMessage.From(mapMarkers));
            bool legacySent = false;

            if (messageType == BTWebSocketMessageType.UpdateMapObjects)
            {
                // Released launchers still consume live player-marker updates through the legacy ServerMessage envelope.
                legacySent = await SendLegacyMapObjectsAsync(token, messageType, mapMarkers);
            }

            switch (messageType)
            {
                case BTWebSocketMessageType.AllMapObjects:
                    return await SendToTokenConnections(token, "AllMapObjectsUpdated", message,
                        static (client, value) => client.AllMapObjectsUpdated(value.Value));
                case BTWebSocketMessageType.UpdateMapObjects:
                    bool typedSent = await SendToTokenConnections(token, "MapObjectsUpdated", message,
                        static (client, value) => client.MapObjectsUpdated(value.Value));
                    return legacySent || typedSent;
                default:
                    throw new ArgumentOutOfRangeException(nameof(messageType), messageType, "Unsupported map object message type.");
            }
        }

        private static Task<bool> SendLegacyMapObjectsAsync(string token, BTWebSocketMessageType messageType, List<BTUIMapMarker> mapMarkers)
        {
            var legacyMessage = new
            {
                Type = messageType,
                Data = mapMarkers ?? new List<BTUIMapMarker>()
            };

            return SendTokenMessageAsync(token, JsonConvert.SerializeObject(legacyMessage));
        }

        public static Task<bool> NotifyOpenWindowAsync(string token, string windowName, int scale = 100, string extraDataJson = null)
        {
            if (Properties.LAUNCHER_DEBUG_LOGGING)
            {
                log.Info($"SignalR OpenWindow requested: recipient={DescribeTokenRecipient(token)}, window='{windowName}', scale={scale}, extraDataLength={extraDataJson?.Length ?? 0}, connections={DescribeConnectionLookup(token)}");
            }

            return SendToTokenOrAccountConnections(token, "OpenWindowRequested", client => client.OpenWindowRequested(new OpenWindowUpdateMessage
            {
                WindowName = windowName,
                Scale = scale,
                ExtraDataJson = extraDataJson,
            }));
        }

        public static Task<bool> NotifyCurrentCraftQueueAsync(string token, List<string> idnbs)
        {
            return SendToTokenConnections(
                token,
                "CurrentCraftQueueUpdated",
                new CurrentCraftQueueUpdateMessage { Idnbs = idnbs },
                static (client, message) => client.CurrentCraftQueueUpdated(message));
        }

        public static Task<bool> NotifyQueueStateUpdatedAsync(string token, QueueStateUpdateMessage message)
        {
            return SendToTokenOrAccountConnections(token, "QueueStateUpdated", client => client.QueueStateUpdated(message));
        }

        public static Task<bool> NotifyQueueStateUpdatedAsync(string token, string accountName, QueueStateUpdateMessage message)
        {
            return SendQueueStateToKnownConnections(token, accountName, message);
        }

        public static Task<bool> NotifyQuestProgressUpdatedAsync(
            string token,
            int questId,
            int currentStepId,
            List<int> activeStepIds,
            bool isComplete,
            List<QuestProgressStepUpdateMessage> steps,
            List<MapObjectMessageMarker> markers)
        {
            return SendToTokenConnections(
                token,
                "QuestProgressUpdated",
                new QuestProgressUpdateMessage
                {
                    QuestId = questId,
                    CurrentStepId = currentStepId,
                    ActiveStepIds = activeStepIds,
                    IsComplete = isComplete,
                    Steps = steps,
                    Markers = markers,
                },
                static (client, message) => client.QuestProgressUpdated(message));
        }

        public static Task<bool> NotifyChatMessageAsync(string token, LauncherChatMessage message)
        {
            if (!Properties.ENABLE_BTCHAT)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnectionsWithOpenWindow(
                token,
                "Chat",
                "ChatMessageReceived",
                message,
                static (client, value) => client.ChatMessageReceived(value));
        }

        public static Task<bool> NotifyCommandCenterMessageAsync(string token, CommandCenterMessage message)
        {
            return SendToTokenConnections(token, "CommandCenterMessageReceived", message,
                static (client, value) => client.CommandCenterMessageReceived(value));
        }

        public static Task<bool> NotifyBTChatTabOverwrittenAsync(string token, string tabName, string jsxSource, string label = null)
        {
            if (!Properties.ENABLE_BTCHAT)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnections(
                token,
                "BTChatTabOverwritten",
                new BTChatTabUpdateMessage
                {
                    TabName = tabName,
                    Label = label ?? tabName,
                    JsxSource = jsxSource,
                },
                static (client, message) => client.BTChatTabOverwritten(message));
        }

        private static async Task<bool> SendToTokenConnections<TState>(
            string token,
            string methodName,
            TState state,
            Func<ILauncherHubClient, TState, Task> sendAction)
        {
            if (!TryGetConnectionForToken(token, out string connectionId))
            {
                if (Properties.LAUNCHER_DEBUG_LOGGING)
                {
                    log.Warn($"SignalR {methodName} skipped because no active launcher connections were found for the token");
                }

                return false;
            }

            if (Properties.LAUNCHER_DEBUG_LOGGING)
            {
                log.Info($"SignalR {methodName} sending to 1 connection");
            }

            ILauncherHubClient client = _hubContext.Clients.Client(connectionId);
            var innerState = (client, state, sendAction);
            await SendToConnection(
                connectionId,
                methodName,
                innerState,
                static s => s.sendAction(s.client, s.state));
            return true;
        }

        private static async Task<bool> SendToAccountConnections<TState>(
            string accountName,
            string methodName,
            TState state,
            Func<ILauncherHubClient, TState, Task> sendAction)
        {
            if (_hubContext == null || string.IsNullOrWhiteSpace(accountName))
            {
                return false;
            }

            IReadOnlyCollection<string> connectionIds = LauncherHubConnectionStore.GetConnections(accountName);
            if (connectionIds.Count == 0)
            {
                return false;
            }

            if (Properties.LAUNCHER_DEBUG_LOGGING)
            {
                log.Info($"SignalR {methodName} sending to {connectionIds.Count} account connection(s): account='{accountName}'");
            }

            await Task.WhenAll(connectionIds.Select(connectionId => SendToConnection(
                connectionId,
                methodName,
                (client: _hubContext.Clients.Client(connectionId), state, sendAction),
                static value => value.sendAction(value.client, value.state))));

            return true;
        }

        private static async Task<bool> SendQueueStateToKnownConnections(
            string token,
            string accountName,
            QueueStateUpdateMessage message)
        {
            if (_hubContext == null || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            if (LauncherHubConnectionStore.TryGetConnectionForToken(token, out string tokenConnectionId))
            {
                ILauncherHubClient client = _hubContext.Clients.Client(tokenConnectionId);
                await SendToConnection(
                    tokenConnectionId,
                    "QueueStateUpdated",
                    () => client.QueueStateUpdated(message));
                return true;
            }

            if (string.IsNullOrWhiteSpace(accountName))
            {
                return false;
            }

            IReadOnlyCollection<string> connectionIds = LauncherHubConnectionStore.GetConnections(accountName);
            if (connectionIds.Count == 0)
            {
                return false;
            }

            foreach (string connectionId in connectionIds)
            {
                ILauncherHubClient client = _hubContext.Clients.Client(connectionId);
                await SendToConnection(
                    connectionId,
                    "QueueStateUpdated",
                    () => client.QueueStateUpdated(message));
            }

            return true;
        }

        private static async Task<bool> SendToTokenOrAccountConnections(string token, string methodName, Func<ILauncherHubClient, Task> sendAction)
        {
            if (!TryGetConnectionsForTokenOrAccount(token, out IReadOnlyCollection<string> connectionIds))
            {
                if (Properties.LAUNCHER_DEBUG_LOGGING)
                {
                    log.Warn($"SignalR {methodName} skipped because no active launcher connections were found for the token or account: recipient={DescribeTokenRecipient(token)}, connections={DescribeConnectionLookup(token)}");
                }

                return false;
            }

            if (Properties.LAUNCHER_DEBUG_LOGGING)
            {
                log.Info($"SignalR {methodName} sending to {connectionIds.Count} token/account connection(s): recipient={DescribeTokenRecipient(token)}, connectionIds=[{string.Join(",", connectionIds)}]");
            }

            await Task.WhenAll(connectionIds.Select(connectionId => SendToConnection(
                connectionId,
                methodName,
                () => sendAction(_hubContext.Clients.Client(connectionId)))));
            return true;
        }

        private static async Task<bool> SendToTokenConnectionsWithOpenWindow<TState>(
            string token,
            string windowName,
            string methodName,
            TState state,
            Func<ILauncherHubClient, TState, Task> sendAction)
        {
            if (!TryGetConnectionForTokenWithOpenWindow(token, windowName, out string connectionId))
            {
                return false;
            }

            ILauncherHubClient client = _hubContext.Clients.Client(connectionId);
            var innerState = (client, state, sendAction);
            await SendToConnection(
                connectionId,
                methodName,
                innerState,
                static s => s.sendAction(s.client, s.state));
            return true;
        }

        private static async Task SendToConnection(string connectionId, string methodName, Func<Task> sendAction)
        {
            try
            {
                await sendAction();
            }
            catch (Exception ex)
            {
                log.Error($"SignalR send failed for method '{methodName}' on connection '{connectionId}'", ex);
                throw;
            }
        }

        private static async Task SendToConnection<TState>(
            string connectionId,
            string methodName,
            TState state,
            Func<TState, Task> sendAction)
        {
            try
            {
                await sendAction(state);
            }
            catch (Exception ex)
            {
                log.Error($"SignalR send failed for method '{methodName}' on connection '{connectionId}'", ex);
                throw;
            }
        }

        private static string DescribeTokenRecipient(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return "token=empty";
            }

            if (!BlackthornJwtHelper.TryDecode(token, out BlackthornJwtClaims claims, out string error))
            {
                return $"token=unreadable ({error})";
            }

            string playerName = "none";
            if (BlackthornWebSocket.TokenXPlayer.TryGetValue(token, out DOL.GS.BTPlayer player) &&
                player != null &&
                !string.IsNullOrWhiteSpace(player.Name))
            {
                playerName = player.Name;
            }

            return $"account='{claims.AccountName}', player='{playerName}'";
        }

        private static string DescribeServerMessage(string messageJson)
        {
            if (string.IsNullOrWhiteSpace(messageJson))
            {
                return "empty";
            }

            try
            {
                JObject message = JObject.Parse(messageJson);
                string messageType = DescribeMessageType(message["Type"]);
                string data = DescribeMessageData(message["Data"]);

                return $"type='{messageType}', data={data}, jsonLength={messageJson.Length}";
            }
            catch (Exception ex)
            {
                return $"unparseable json ({ex.GetType().Name}: {ex.Message}), jsonLength={messageJson.Length}";
            }
        }

        private static string DescribeConnectionLookup(string token)
        {
            if (_hubContext == null)
            {
                return "hubContext=missing";
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                return "token=empty";
            }

            int tokenConnectionCount = LauncherHubConnectionStore.TryGetConnectionForToken(token, out _) ? 1 : 0;
            string accountName = null;
            int accountConnectionCount = 0;

            if (BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims) &&
                !string.IsNullOrWhiteSpace(claims.AccountName))
            {
                accountName = claims.AccountName;
                accountConnectionCount = LauncherHubConnectionStore.GetConnections(claims.AccountName).Count;
            }

            return $"tokenConnections={tokenConnectionCount}, account='{accountName ?? "unresolved"}', accountConnections={accountConnectionCount}, totalConnections={LauncherHubConnectionStore.CountConnections()}";
        }

        private static string DescribeMessageType(JToken typeToken)
        {
            if (typeToken == null || typeToken.Type == JTokenType.Null)
            {
                return "missing";
            }

            if (typeToken.Type == JTokenType.Integer &&
                Enum.IsDefined(typeof(BTWebSocketMessageType), typeToken.Value<int>()))
            {
                return $"{(BTWebSocketMessageType)typeToken.Value<int>()} ({typeToken.Value<int>()})";
            }

            return typeToken.ToString();
        }

        private static string DescribeMessageData(JToken dataToken)
        {
            if (dataToken == null || dataToken.Type == JTokenType.Null)
            {
                return "null";
            }

            switch (dataToken.Type)
            {
                case JTokenType.Object:
                    return $"object keys=[{string.Join(",", ((JObject)dataToken).Properties().Select(property => property.Name).Take(8))}]";
                case JTokenType.Array:
                    return $"array count={dataToken.Count()}";
                case JTokenType.String:
                    string data = dataToken.Value<string>() ?? string.Empty;
                    return $"string length={data.Length}, preview='{Truncate(data, 120)}'";
                default:
                    return $"{dataToken.Type} value='{Truncate(dataToken.ToString(), 120)}'";
            }
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            {
                return value ?? string.Empty;
            }

            return value.Substring(0, maxLength) + "...";
        }

        private static bool TryGetConnectionForToken(string token, out string connectionId)
        {
            connectionId = string.Empty;
            IHubContext<LauncherHub, ILauncherHubClient> hubContext = _hubContext;
            if (hubContext == null || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            return LauncherHubConnectionStore.TryGetConnectionForToken(token, out connectionId);
        }

        private static bool TryGetConnectionsForTokenOrAccount(string token, out IReadOnlyCollection<string> connectionIds)
        {
            connectionIds = Array.Empty<string>();
            IHubContext<LauncherHub, ILauncherHubClient> hubContext = _hubContext;
            if (hubContext == null || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            HashSet<string> connections = new HashSet<string>(StringComparer.Ordinal);
            if (LauncherHubConnectionStore.TryGetConnectionForToken(token, out string tokenConnectionId))
            {
                connections.Add(tokenConnectionId);
            }

            if (BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims) &&
                !string.IsNullOrWhiteSpace(claims.AccountName))
            {
                connections.UnionWith(LauncherHubConnectionStore.GetConnections(claims.AccountName));
            }

            connectionIds = connections.ToArray();
            return connectionIds.Count > 0;
        }

        private static bool TryGetConnectionForTokenWithOpenWindow(string token, string windowName, out string connectionId)
        {
            connectionId = string.Empty;
            if (_hubContext == null || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(windowName))
            {
                return false;
            }

            return LauncherHubConnectionStore.TryGetConnectionForTokenWithOpenWindow(token, windowName, out connectionId);
        }
    }
}
