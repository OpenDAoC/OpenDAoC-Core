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
            if (!TryGetConnectionsForToken(token, out IReadOnlyCollection<string> connectionIds))
            {
                return false;
            }

            return connectionIds.Count > 0;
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
            if (!TryGetConnectionsForToken(token, out IReadOnlyCollection<string> connectionIds))
            {
                if (Properties.LAUNCHER_DEBUG_LOGGING)
                {
                    log.Warn($"SignalR ServerMessage skipped because no active launcher connections were found for the token: recipient={DescribeTokenRecipient(token)}, message={DescribeServerMessage(messageJson)}");
                }

                return false;
            }

            var tasks = new List<Task>(maxConnections == 0
                ? connectionIds.Count
                : Math.Min(connectionIds.Count, maxConnections));

            int count = 0;
            foreach (var connectionId in connectionIds)
            {
                if (maxConnections != 0 && count++ >= maxConnections)
                    break;

                tasks.Add(SendToConnection(
                    connectionId,
                    "ServerMessage",
                    () => _hubContext.Clients.Client(connectionId).ServerMessage(messageJson)));
            }

            await Task.WhenAll(tasks);

            return true;
        }

        public static Task<bool> NotifyClientStateAsync(string token, int state)
        {
            return SendToTokenConnections(token, "ClientStateUpdated", client => client.ClientStateUpdated(new ClientStateUpdateMessage
            {
                State = state,
            }));
        }

        public static Task<bool> NotifyFloatingUiEventAsync(string token, FloatingUiEventMessage message)
        {
            if (message == null)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnections(token, "FloatingUiEventReceived", client => client.FloatingUiEventReceived(message));
        }

        public static Task<bool> NotifySpecSwapAsync(string token, string characterName, int previousSpecSwapId, int newSpecSwapId)
        {
            return SendToTokenConnections(token, "SpecSwapUpdated", client => client.SpecSwapUpdated(new SpecSwapUpdateMessage
            {
                CharacterName = characterName,
                PreviousSpecSwapId = previousSpecSwapId,
                NewSpecSwapId = newSpecSwapId,
            }));
        }

        public static Task<bool> NotifyRefetchQuestsAsync(string token)
        {
            return SendToTokenConnections(token, "RefetchQuests", client => client.RefetchQuests());
        }

        public static Task<bool> NotifyRefetchExplorationPolygonsAsync(string token, int zoneId)
        {
            return SendToTokenConnections(token, "RefetchExplorationPolygons",
                client => client.RefetchExplorationPolygons(new RefetchExplorationPolygonsMessage { ZoneId = zoneId }));
        }

        public static Task<bool> NotifyAccountHomeUpdatedAsync(string token)
        {
            return SendToTokenConnections(token, "AccountHomeUpdated", client => client.AccountHomeUpdated());
        }

        public static Task<bool> NotifyInventoryUpdatedAsync(string token)
        {
            return SendToTokenConnections(token, "InventoryUpdated", client => client.InventoryUpdated());
        }

        public static Task<bool> NotifyPartialInventoryUpdatedAsync(string token, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(token, "PartialInventoryUpdated", client => client.PartialInventoryUpdated(new PartialInventoryUpdateMessage
            {
                Updates = updates,
            }));
        }

        public static Task<bool> NotifyAccountVaultUpdatedAsync(string token, string vaultType, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(token, "AccountVaultUpdated", client => client.AccountVaultUpdated(new AccountVaultUpdateMessage
            {
                VaultType = vaultType,
                Updates = updates,
            }));
        }

        public static Task<bool> NotifyHouseVaultUpdatedAsync(string token, int houseNumber, int vaultIndex, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(token, "HouseVaultUpdated", client => client.HouseVaultUpdated(new HouseVaultUpdateMessage
            {
                HouseNumber = houseNumber,
                VaultIndex = vaultIndex,
                Updates = updates,
            }));
        }

        public static Task<bool> NotifyHouseVaultSelectedAsync(string token, int houseNumber, int vaultIndex)
        {
            return SendToTokenConnections(token, "HouseVaultSelected", client => client.HouseVaultSelected(new HouseVaultSelectedMessage
            {
                HouseNumber = houseNumber,
                VaultIndex = vaultIndex,
            }));
        }

        public static Task<bool> NotifyConsignmentMerchantUpdatedAsync(string token, int houseNumber, List<PartialInventorySlotUpdateMessage> updates)
        {
            return SendToTokenConnections(token, "ConsignmentMerchantUpdated", client => client.ConsignmentMerchantUpdated(new ConsignmentMerchantUpdateMessage
            {
                HouseNumber = houseNumber,
                Updates = updates,
            }));
        }

        public static Task<bool> NotifyConsignmentMerchantSelectedAsync(string token, int houseNumber)
        {
            return SendToTokenConnections(token, "ConsignmentMerchantSelected", client => client.ConsignmentMerchantSelected(new ConsignmentMerchantSelectedMessage
            {
                HouseNumber = houseNumber,
            }));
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
                    return await SendToTokenConnections(token, "AllMapObjectsUpdated", client => client.AllMapObjectsUpdated(message.Value));
                case BTWebSocketMessageType.UpdateMapObjects:
                    bool typedSent = await SendToTokenConnections(token, "MapObjectsUpdated", client => client.MapObjectsUpdated(message.Value));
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
            return SendToTokenConnections(token, "CurrentCraftQueueUpdated", client => client.CurrentCraftQueueUpdated(new CurrentCraftQueueUpdateMessage
            {
                Idnbs = idnbs,
            }));
        }

        public static Task<bool> NotifyQueueStateUpdatedAsync(string token, QueueStateUpdateMessage message)
        {
            return SendToTokenOrAccountConnections(token, "QueueStateUpdated", client => client.QueueStateUpdated(message));
        }

        public static Task<bool> NotifyQuestProgressUpdatedAsync(
            string token,
            int questId,
            int currentStepId,
            List<int> activeStepIds,
            bool isComplete,
            List<QuestProgressStepUpdateMessage> steps)
        {
            return SendToTokenConnections(token, "QuestProgressUpdated", client => client.QuestProgressUpdated(new QuestProgressUpdateMessage
            {
                QuestId = questId,
                CurrentStepId = currentStepId,
                ActiveStepIds = activeStepIds,
                IsComplete = isComplete,
                Steps = steps,
            }));
        }

        public static Task<bool> NotifyChatMessageAsync(string token, LauncherChatMessage message)
        {
            if (!Properties.ENABLE_BTCHAT)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnectionsWithOpenWindow(token, "Chat", "ChatMessageReceived", client => client.ChatMessageReceived(message));
        }

        public static Task<bool> NotifyCommandCenterMessageAsync(string token, CommandCenterMessage message)
        {
            return SendToTokenConnections(token, "CommandCenterMessageReceived", client => client.CommandCenterMessageReceived(message));
        }

        public static Task<bool> NotifyBTChatTabOverwrittenAsync(string token, string tabName, string jsxSource, string label = null)
        {
            if (!Properties.ENABLE_BTCHAT)
            {
                return Task.FromResult(false);
            }

            return SendToTokenConnections(token, "BTChatTabOverwritten", client => client.BTChatTabOverwritten(new BTChatTabUpdateMessage
            {
                TabName = tabName,
                Label = label ?? tabName,
                JsxSource = jsxSource,
            }));
        }

        private static async Task<bool> SendToTokenConnections(string token, string methodName, Func<ILauncherHubClient, Task> sendAction)
        {
            if (!TryGetConnectionsForToken(token, out IReadOnlyCollection<string> connectionIds))
            {
                if (Properties.LAUNCHER_DEBUG_LOGGING)
                {
                    log.Warn($"SignalR {methodName} skipped because no active launcher connections were found for the token");
                }

                return false;
            }

            if (Properties.LAUNCHER_DEBUG_LOGGING)
            {
                log.Info($"SignalR {methodName} sending to {connectionIds.Count} connection(s)");
            }

            await Task.WhenAll(connectionIds.Select(connectionId => SendToConnection(
                connectionId,
                methodName,
                () => sendAction(_hubContext.Clients.Client(connectionId)))));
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

        private static async Task<bool> SendToTokenConnectionsWithOpenWindow(string token, string windowName, string methodName, Func<ILauncherHubClient, Task> sendAction)
        {
            if (!TryGetConnectionsForTokenWithOpenWindow(token, windowName, out IReadOnlyCollection<string> connectionIds))
            {
                return false;
            }

            await Task.WhenAll(connectionIds.Select(connectionId => SendToConnection(
                connectionId,
                methodName,
                () => sendAction(_hubContext.Clients.Client(connectionId)))));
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

            int tokenConnectionCount = LauncherHubConnectionStore.GetConnectionsForToken(token).Count;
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

        private static bool TryGetConnectionsForToken(string token, out IReadOnlyCollection<string> connectionIds)
        {
            connectionIds = Array.Empty<string>();
            IHubContext<LauncherHub, ILauncherHubClient> hubContext = _hubContext;
            if (hubContext == null || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            connectionIds = LauncherHubConnectionStore.GetConnectionsForToken(token);
            if (connectionIds.Count == 0)
            {
                return false;
            }

            return true;
        }

        private static bool TryGetConnectionsForTokenOrAccount(string token, out IReadOnlyCollection<string> connectionIds)
        {
            connectionIds = Array.Empty<string>();
            IHubContext<LauncherHub, ILauncherHubClient> hubContext = _hubContext;
            if (hubContext == null || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            HashSet<string> connections = new HashSet<string>(LauncherHubConnectionStore.GetConnectionsForToken(token), StringComparer.Ordinal);

            if (BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims) &&
                !string.IsNullOrWhiteSpace(claims.AccountName))
            {
                connections.UnionWith(LauncherHubConnectionStore.GetConnections(claims.AccountName));
            }

            connectionIds = connections.ToArray();
            return connectionIds.Count > 0;
        }

        private static bool TryGetConnectionsForTokenWithOpenWindow(string token, string windowName, out IReadOnlyCollection<string> connectionIds)
        {
            connectionIds = Array.Empty<string>();
            if (_hubContext == null || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(windowName))
            {
                return false;
            }

            connectionIds = LauncherHubConnectionStore.GetConnectionsForTokenWithOpenWindow(token, windowName);
            return connectionIds.Count > 0;
        }
    }
}
