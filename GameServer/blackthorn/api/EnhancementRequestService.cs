using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class EnhancementRequestService
    {
        public const int RequestTimeoutSeconds = 30;

        private static readonly object SyncRoot = new();
        private static readonly Dictionary<string, EnhancementRequest> Requests = new();

        public static EnhancementRequest CreateOrRefresh(
            BTPlayer enhancerPlayer,
            BTPlayer targetPlayer,
            DbInventoryItem item,
            eCraftingSkill craftSkill,
            bool useDarknessFallsSeals = true)
        {
            if (enhancerPlayer == null || targetPlayer == null || item == null)
                return null;

            if (EnhanceComplete.IsItemBeingEnhanced(item.ObjectId, out _))
                return null;

            lock (SyncRoot)
            {
                PruneExpiredLocked();

                EnhancementRequest existing = Requests.Values.FirstOrDefault(request =>
                    request.EnhancerPlayer == enhancerPlayer
                    && request.TargetPlayer == targetPlayer
                    && request.ItemId == item.ObjectId
                    && request.CraftSkill == craftSkill);

                if (existing != null)
                {
                    existing.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(RequestTimeoutSeconds);
                    existing.ItemName = item.Name;
                    existing.ItemSlot = item.SlotPosition;
                    existing.UseDarknessFallsSeals = useDarknessFallsSeals;
                    return existing;
                }

                EnhancementRequest request = new()
                {
                    Id = Guid.NewGuid().ToString("N"),
                    EnhancerPlayer = enhancerPlayer,
                    TargetPlayer = targetPlayer,
                    ItemId = item.ObjectId,
                    ItemName = item.Name,
                    ItemSlot = item.SlotPosition,
                    CraftSkill = craftSkill,
                    UseDarknessFallsSeals = useDarknessFallsSeals,
                    CreatedAtUtc = DateTime.UtcNow,
                    ExpiresAtUtc = DateTime.UtcNow.AddSeconds(RequestTimeoutSeconds),
                };

                Requests[request.Id] = request;
                return request;
            }
        }

        public static List<EnhancementRequest> GetPendingForTarget(BTPlayer targetPlayer)
        {
            if (targetPlayer == null)
                return new List<EnhancementRequest>();

            lock (SyncRoot)
            {
                PruneExpiredLocked();
                return Requests.Values
                    .Where(request => request.TargetPlayer == targetPlayer)
                    .OrderBy(request => request.ExpiresAtUtc)
                    .ToList();
            }
        }

        public static List<EnhancementRequest> GetPendingForEnhancer(BTPlayer enhancerPlayer)
        {
            if (enhancerPlayer == null)
                return new List<EnhancementRequest>();

            lock (SyncRoot)
            {
                PruneExpiredLocked();
                return Requests.Values
                    .Where(request => request.EnhancerPlayer == enhancerPlayer)
                    .OrderBy(request => request.ExpiresAtUtc)
                    .ToList();
            }
        }

        public static EnhancementRequest PeekForTarget(BTPlayer targetPlayer, string requestId)
        {
            if (targetPlayer == null || string.IsNullOrWhiteSpace(requestId))
                return null;

            lock (SyncRoot)
            {
                PruneExpiredLocked();
                if (!Requests.TryGetValue(requestId, out EnhancementRequest request))
                    return null;

                return request.TargetPlayer != targetPlayer ? null : request;
            }
        }

        public static EnhancementRequest TakeForTarget(BTPlayer targetPlayer, string requestId)
        {
            if (targetPlayer == null || string.IsNullOrWhiteSpace(requestId))
                return null;

            lock (SyncRoot)
            {
                PruneExpiredLocked();
                if (!Requests.TryGetValue(requestId, out EnhancementRequest request))
                    return null;

                if (request.TargetPlayer != targetPlayer)
                    return null;

                Requests.Remove(requestId);
                return request;
            }
        }

        public static bool DeclineForTarget(BTPlayer targetPlayer, string requestId, out EnhancementRequest declinedRequest)
        {
            declinedRequest = TakeForTarget(targetPlayer, requestId);
            return declinedRequest != null;
        }

        private static void PruneExpiredLocked()
        {
            DateTime now = DateTime.UtcNow;
            foreach (KeyValuePair<string, EnhancementRequest> pair in Requests.ToList())
            {
                EnhancementRequest request = pair.Value;
                bool enhancerOnline = IsOnline(request.EnhancerPlayer);

                if (request.ExpiresAtUtc <= now)
                {
                    if (enhancerOnline)
                        request.EnhancerPlayer.Out.SendMessage(
                            $"Your enhancement request for {request.TargetPlayer?.Name}'s {request.ItemName} expired.",
                            eChatType.CT_System,
                            eChatLoc.CL_SystemWindow);

                    Requests.Remove(pair.Key);
                    continue;
                }

                if (!enhancerOnline || !IsOnline(request.TargetPlayer))
                {
                    Requests.Remove(pair.Key);
                    continue;
                }

                if (request.TargetPlayer.Inventory?.AllItems.Any(item => item.ObjectId == request.ItemId) != true)
                {
                    request.EnhancerPlayer.Out.SendMessage(
                        $"Your enhancement request for {request.TargetPlayer.Name}'s {request.ItemName} is no longer valid.",
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                    Requests.Remove(pair.Key);
                }
            }
        }

        private static bool IsOnline(BTPlayer player)
        {
            return player != null
                && player.ObjectState == GameObject.eObjectState.Active
                && player.Client?.ClientState == GameClient.eClientState.Playing;
        }
    }

    public sealed class EnhancementRequest
    {
        public string Id { get; set; }
        public BTPlayer EnhancerPlayer { get; set; }
        public BTPlayer TargetPlayer { get; set; }
        public string ItemId { get; set; }
        public string ItemName { get; set; }
        public int ItemSlot { get; set; }
        public eCraftingSkill CraftSkill { get; set; }
        public bool UseDarknessFallsSeals { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }

        public int SecondsRemaining => Math.Max(0, (int)Math.Ceiling((ExpiresAtUtc - DateTime.UtcNow).TotalSeconds));
    }
}
