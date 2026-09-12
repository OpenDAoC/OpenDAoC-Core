using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/enhance/request/accept", "Accept an enhancement request")]
    public class EnhanceRequestAccept : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            EnhancementRequestDecisionDto dto = JsonConvert.DeserializeObject<EnhancementRequestDecisionDto>(body);
            BTPlayer targetPlayer = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (targetPlayer == null || dto == null || string.IsNullOrWhiteSpace(dto.requestId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid enhancement request" });
                return;
            }

            EnhancementRequest request = EnhancementRequestService.PeekForTarget(targetPlayer, dto.requestId);
            if (request == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Enhancement request not found or expired" });
                return;
            }

            BTPlayer enhancerPlayer = request.EnhancerPlayer;
            if (enhancerPlayer == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Enhancer is no longer available" });
                return;
            }

            if (!targetPlayer.GetPlayersInRadius(500).Contains(enhancerPlayer))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Enhancer is no longer nearby" });
                return;
            }

            if (!CharacterModeRules.CanInteract(enhancerPlayer, targetPlayer, true))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Race to 50 characters can only be enhanced by other Race to 50 characters" });
                return;
            }

            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(request.CraftSkill);
            DbInventoryItem dbItem = targetPlayer.Inventory.AllItems.FirstOrDefault(item => item.ObjectId == request.ItemId);
            if (craftSkill == null || dbItem == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Item or crafting skill is no longer available" });
                return;
            }

            if (EnhanceComplete.IsItemBeingEnhanced(request.ItemId, out string activeEnhancerName))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = string.IsNullOrEmpty(activeEnhancerName)
                        ? "That item is already being enhanced right now, try again in a moment."
                        : $"{activeEnhancerName} is already enhancing that item right now, try again in a moment."
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (request, enhancerPlayer, targetPlayer, dbItem, craftSkill, completionSource) = state;

                try
                {
                    GameInventoryItem item = new GameInventoryItem(dbItem);
                    bool useDarknessFallsSeals = request.UseDarknessFallsSeals;
                    EnhancementPreviewResponse preview = craftSkill.PreviewEnhancement(enhancerPlayer, item, false, true, targetPlayer, useDarknessFallsSeals);
                    if (!string.IsNullOrEmpty(preview?.Error))
                    {
                        completionSource.SetResult(new EnhancementResult { Success = false, Error = preview.Error });
                        return;
                    }

                    bool usesDarknessFallsSeals = useDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, item, craftSkill.eSkill);
                    if (!usesDarknessFallsSeals && EnhanceComplete.TryGetMaterialError(preview, out string materialError, enhancerPlayer.Name))
                    {
                        completionSource.SetResult(new EnhancementResult { Success = false, Error = materialError });
                        return;
                    }

                    if (EnhanceComplete.IsTimedActionInProgress(enhancerPlayer))
                    {
                        completionSource.SetResult(new EnhancementResult { Success = false, Error = "Enhancer is busy with another timed action" });
                        return;
                    }

                    if (EnhanceComplete.IsItemBeingEnhanced(request.ItemId, out _))
                    {
                        completionSource.SetResult(new EnhancementResult { Success = false, Error = "That item is already being enhanced right now, try again in a moment." });
                        return;
                    }

                    if (EnhancementRequestService.TakeForTarget(targetPlayer, request.Id) == null)
                    {
                        completionSource.SetResult(new EnhancementResult { Success = false, Error = "Enhancement request not found or expired" });
                        return;
                    }

                    enhancerPlayer.Out.SendMessage($"{targetPlayer.Name} accepted your enhancement request for {item.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    enhancerPlayer.Out.SendTimerWindow($"Enhancing {item.Name}", 3);
                    completionSource.SetResult(EnhanceComplete.ScheduleEnhancement(enhancerPlayer, targetPlayer, item, craftSkill, useDarknessFallsSeals));
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (request, enhancerPlayer, targetPlayer, dbItem, craftSkill, completionSource));

            object completion = await completionSource.Task;
            EnhancementResult result = completion is Task<EnhancementResult> enhancementTask
                ? await enhancementTask
                : (EnhancementResult) completion;
            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/enhance/request/decline", "Decline an enhancement request")]
    public class EnhanceRequestDecline : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            EnhancementRequestDecisionDto dto = JsonConvert.DeserializeObject<EnhancementRequestDecisionDto>(body);
            BTPlayer targetPlayer = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (targetPlayer == null || dto == null || string.IsNullOrWhiteSpace(dto.requestId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid enhancement request" });
                return;
            }

            if (!EnhancementRequestService.DeclineForTarget(targetPlayer, dto.requestId, out EnhancementRequest request))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Enhancement request not found or expired" });
                return;
            }

            request.EnhancerPlayer?.Out.SendMessage(
                $"{targetPlayer.Name} declined your enhancement request for {request.ItemName}.",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);

            await c.Response.WriteAsJsonAsync(new { success = true, message = "Enhancement request declined." });
        }
    }

    public class EnhancementRequestDecisionDto
    {
        public string requestId { get; set; }
    }
}
