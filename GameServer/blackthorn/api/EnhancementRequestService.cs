using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using BlackthornLauncher;
using Newtonsoft.Json;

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
            bool useDarknessFallsSeals = true,
            string resultText = null)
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
                    existing.ResultText = resultText ?? existing.ResultText;
                    NotifyChanged(enhancerPlayer, targetPlayer);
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
                    ResultText = resultText ?? string.Empty,
                };

                Requests[request.Id] = request;
                NotifyChanged(enhancerPlayer, targetPlayer);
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
                NotifyChanged(request.EnhancerPlayer, targetPlayer);
                return request;
            }
        }

        public static bool DeclineForTarget(BTPlayer targetPlayer, string requestId, out EnhancementRequest declinedRequest)
        {
            declinedRequest = TakeForTarget(targetPlayer, requestId);
            return declinedRequest != null;
        }

        /// <summary>
        /// Removes requests owned by a player immediately instead of waiting for another request
        /// operation to run the expiry sweep. This is especially important for autonomous bots:
        /// the static request table otherwise keeps both player object graphs alive after despawn.
        /// </summary>
        public static void CancelForPlayer(BTPlayer player)
        {
            if (player == null)
                return;

            List<BTPlayer> affected = new();
            lock (SyncRoot)
            {
                foreach (KeyValuePair<string, EnhancementRequest> pair in Requests.ToList())
                {
                    EnhancementRequest request = pair.Value;
                    if (request.EnhancerPlayer != player && request.TargetPlayer != player)
                        continue;

                    if (request.EnhancerPlayer != player)
                        affected.Add(request.EnhancerPlayer);
                    if (request.TargetPlayer != player)
                        affected.Add(request.TargetPlayer);
                    Requests.Remove(pair.Key);
                }
            }

            if (affected.Count > 0)
                NotifyChanged(affected.ToArray());
        }

        private static void PruneExpiredLocked()
        {
            DateTime now = DateTime.UtcNow;
            List<BTPlayer> affected = new();
            foreach (KeyValuePair<string, EnhancementRequest> pair in Requests.ToList())
            {
                EnhancementRequest request = pair.Value;
                affected.Add(request.EnhancerPlayer);
                affected.Add(request.TargetPlayer);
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
                    continue;
                }

                // Still valid: nobody needs telling about this one.
                affected.RemoveRange(affected.Count - 2, 2);
            }

            // Launchers showing a dropped request would otherwise keep offering Accept for it.
            if (affected.Count > 0)
                NotifyChanged(affected.ToArray());
        }

        /// <summary>
        /// Tells each player's launcher that their enhancement requests changed, so an open Enhance window
        /// can show (or drop) the Accept/Decline prompt without polling.
        /// </summary>
        private static void NotifyChanged(params BTPlayer[] players)
        {
            foreach (BTPlayer player in players.Where(player => player != null).Distinct())
            {
                string token = BlackthornWebSocket.GetPlayerToken(player);
                if (string.IsNullOrWhiteSpace(token))
                    continue;

                string payload = JsonConvert.SerializeObject(new
                {
                    Type = BTWebSocketMessageType.EnhanceRequestUpdate,
                    Data = new
                    {
                        pendingRequests = EnhancementRequestDto.ForTarget(player),
                        outgoingRequests = EnhancementRequestDto.ForEnhancer(player)
                    }
                });
                _ = BlackthornWebSocket.SendToLauncherAsync(token, payload);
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
        /// <summary>What the enhancement will grant, shown to the owner before they accept.</summary>
        public string ResultText { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }

        public int SecondsRemaining => Math.Max(0, (int)Math.Ceiling((ExpiresAtUtc - DateTime.UtcNow).TotalSeconds));
    }
}
