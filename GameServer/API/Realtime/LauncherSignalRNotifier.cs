using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;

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

        public static async Task<bool> SendTokenMessageAsync(string token, string messageJson)
        {
            if (!TryGetConnectionsForToken(token, out IReadOnlyCollection<string> connectionIds))
            {
                log.Warn("SignalR ServerMessage skipped because no active launcher connections were found for the token");
                return false;
            }

            await Task.WhenAll(connectionIds.Select(connectionId => SendToConnection(
                connectionId,
                "ServerMessage",
                () => _hubContext.Clients.Client(connectionId).ServerMessage(messageJson))));
            return true;
        }

        public static Task<bool> NotifyClientStateAsync(string token, int state)
        {
            return SendToTokenConnections(token, "ClientStateUpdated", client => client.ClientStateUpdated(new ClientStateUpdateMessage
            {
                State = state,
            }));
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

        public static Task<bool> NotifyOpenWindowAsync(string token, string windowName, int scale = 100, string extraDataJson = null)
        {
            return SendToTokenConnections(token, "OpenWindowRequested", client => client.OpenWindowRequested(new OpenWindowUpdateMessage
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

        private static async Task<bool> SendToTokenConnections(string token, string methodName, Func<ILauncherHubClient, Task> sendAction)
        {
            if (!TryGetConnectionsForToken(token, out IReadOnlyCollection<string> connectionIds))
            {
                log.Warn($"SignalR {methodName} skipped because no active launcher connections were found for the token");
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

        private static bool TryGetConnectionsForToken(string token, out IReadOnlyCollection<string> connectionIds)
        {
            connectionIds = Array.Empty<string>();
            IHubContext<LauncherHub, ILauncherHubClient> hubContext = _hubContext;
            if (hubContext == null || string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            if (!BlackthornWebSocket.TryGetCurrentTokenClaims(token, out _))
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
    }
}