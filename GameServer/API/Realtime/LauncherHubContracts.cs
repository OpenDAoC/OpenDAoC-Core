using DOL.GS.API;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DOL.GS.API.Realtime
{
    public interface ILauncherHubClient
    {
        Task ClientStateUpdated(ClientStateUpdateMessage message);
        Task SpecSwapUpdated(SpecSwapUpdateMessage message);
        Task RefetchQuests();
        Task AccountHomeUpdated();
        Task InventoryUpdated();
        Task PartialInventoryUpdated(PartialInventoryUpdateMessage message);
        Task OpenWindowRequested(OpenWindowUpdateMessage message);
        Task CurrentCraftQueueUpdated(CurrentCraftQueueUpdateMessage message);
        Task QueueStateUpdated(QueueStateUpdateMessage message);
        Task QuestProgressUpdated(QuestProgressUpdateMessage message);
        Task ChatMessageReceived(LauncherChatMessage message);
        Task CommandCenterMessageReceived(CommandCenterMessage message);
        Task BTChatTabOverwritten(BTChatTabUpdateMessage message);
        Task ServerMessage(string messageJson);
    }

    public sealed class ClientStateUpdateMessage
    {
        public int State { get; set; }
    }

    public sealed class SpecSwapUpdateMessage
    {
        public string CharacterName { get; set; }
        public int PreviousSpecSwapId { get; set; }
        public int NewSpecSwapId { get; set; }
    }

    public sealed class QuestProgressStepUpdateMessage
    {
        public int StepId { get; set; }
        public int Current { get; set; }
        public int Max { get; set; }
        public bool IsActive { get; set; }
    }

    public sealed class QuestProgressUpdateMessage
    {
        public int QuestId { get; set; }
        public int CurrentStepId { get; set; }
        public List<int> ActiveStepIds { get; set; }
        public bool IsComplete { get; set; }
        public List<QuestProgressStepUpdateMessage> Steps { get; set; }
    }

    public sealed class PartialInventorySlotUpdateMessage
    {
        public int Slot { get; set; }
        public AppInventoryItem Item { get; set; }
    }

    public sealed class PartialInventoryUpdateMessage
    {
        public List<PartialInventorySlotUpdateMessage> Updates { get; set; }
    }

    public sealed class OpenWindowUpdateMessage
    {
        public string WindowName { get; set; }
        public int Scale { get; set; }
        public string ExtraDataJson { get; set; }
    }

    public sealed class CurrentCraftQueueUpdateMessage
    {
        public List<string> Idnbs { get; set; }
    }

    public sealed class QueueStateUpdateMessage
    {
        public bool QueueEnabled { get; set; }
        public bool InQueue { get; set; }
        public bool ReadyToEnter { get; set; }
        public int Position { get; set; }
        public int WaitingCount { get; set; }
        public int ActiveClients { get; set; }
        public int Capacity { get; set; }
        public System.DateTime? GrantExpiresAtUtc { get; set; }
    }

    public sealed class BTChatTabUpdateMessage
    {
        public string TabName { get; set; }
        public string Label { get; set; }
        public string JsxSource { get; set; }
    }

    public sealed class CommandCenterMessage
    {
        public string Message { get; set; }
        public string Raw { get; set; }
        public string ChatType { get; set; }
        public string ChatLocation { get; set; }
        public string Severity { get; set; }
        public System.DateTimeOffset Timestamp { get; set; }
    }
}
