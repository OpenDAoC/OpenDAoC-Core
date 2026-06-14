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

            EnhancementRequest request = EnhancementRequestService.TakeForTarget(targetPlayer, dto.requestId);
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

            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(request.CraftSkill);
            DbInventoryItem dbItem = targetPlayer.Inventory.AllItems.FirstOrDefault(item => item.ObjectId == request.ItemId);
            if (craftSkill == null || dbItem == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Item or crafting skill is no longer available" });
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, completionSource, request, enhancerPlayer, targetPlayer, dbItem, craftSkill) = state;
                GameInventoryItem item = new GameInventoryItem(dbItem);
                bool useDarknessFallsSeals = request.UseDarknessFallsSeals;
                EnhancementPreviewResponse preview = craftSkill.PreviewEnhancement(enhancerPlayer, item, false, true, targetPlayer, useDarknessFallsSeals);
                if (!string.IsNullOrEmpty(preview?.Error))
                {
                    await context.Response.WriteAsJsonAsync(new EnhancementResult { Success = false, Error = preview.Error });
                    completionSource.SetResult();
                    return;
                }

                bool usesDarknessFallsSeals = useDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, item, craftSkill.eSkill);
                if (!usesDarknessFallsSeals && EnhanceComplete.TryGetMaterialError(preview, out string materialError, enhancerPlayer.Name))
                {
                    await context.Response.WriteAsJsonAsync(new EnhancementResult { Success = false, Error = materialError });
                    completionSource.SetResult();
                    return;
                }

                if (EnhanceComplete.IsTimedActionInProgress(enhancerPlayer))
                {
                    await context.Response.WriteAsJsonAsync(new EnhancementResult { Success = false, Error = "Enhancer is busy with another timed action" });
                    completionSource.SetResult();
                    return;
                }

                enhancerPlayer.Out.SendMessage($"{targetPlayer.Name} accepted your enhancement request for {item.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                enhancerPlayer.Out.SendTimerWindow($"Enhancing {item.Name}", 3);
                EnhancementResult result = await EnhanceComplete.ScheduleEnhancement(enhancerPlayer, targetPlayer, item, craftSkill, useDarknessFallsSeals);
                await context.Response.WriteAsJsonAsync(result);
                completionSource.SetResult();
            }, (c, taskCompletionSource, request, enhancerPlayer, targetPlayer, dbItem, craftSkill));

            await taskCompletionSource.Task;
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
