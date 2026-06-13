using System;
using System.Collections.Generic;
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
    [APIRoute(APIMethod.POST, "/enhance/complete-equipped", "Complete enhancement for all visible enhanceable items")]
    public class EnhanceCompleteEquipped : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int EnhancementDurationSeconds = 3;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            EnhanceCompleteEquippedDto dto = JsonConvert.DeserializeObject<EnhanceCompleteEquippedDto>(body);
            if (dto == null || string.IsNullOrWhiteSpace(dto.player))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid enhancement request"
                });
                return;
            }

            BTPlayer enhancerPlayer = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (enhancerPlayer == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no enhancerPlayer found"
                });
                return;
            }

            BTPlayer playerWithItemBeingEnhanced = string.Equals(dto.player, enhancerPlayer.Name, StringComparison.Ordinal)
                ? enhancerPlayer
                : enhancerPlayer.GetPlayersInRadius(500).OfType<BTPlayer>().FirstOrDefault(a => dto.player == a.Name);

            if (playerWithItemBeingEnhanced == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Player not found"
                });
                return;
            }

            eCraftingSkill selectedSkill = dto.craftSkillValue != 0 ? dto.craftSkillValue : enhancerPlayer.CraftingPrimarySkill;
            bool useDarknessFallsSeals = EnhanceGetPlayers.ShouldUseDarknessFallsSeals(dto.enhancementMode);
            if (!AbstractCraftingSkill.IsEnhancementSkill(selectedSkill))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "The selected craft skill cannot be used for enhancement"
                });
                return;
            }

            if (!AbstractCraftingSkill.AllowsBlanketEnhancement(enhancerPlayer, playerWithItemBeingEnhanced, selectedSkill))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Blanket enhancement is only available when enhancing other players or when using your primary craft on your own items"
                });
                return;
            }

            AbstractCraftingSkill selectedCraftSkill = CraftingMgr.getSkillbyEnum(selectedSkill);
            if (selectedCraftSkill == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid crafting skill"
                });
                return;
            }

            List<string> equippedItemIds = playerWithItemBeingEnhanced.Inventory.EquippedItems
                .Concat(playerWithItemBeingEnhanced.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                .Where(item => item != null &&
                    (GlobalConstants.IsArmor(item.Object_Type)
                    || GlobalConstants.IsWeapon(item.Object_Type)
                    || GlobalConstants.IsInstrument(item.Object_Type)))
                .GroupBy(item => item.ObjectId)
                .Select(group => group.First())
                .OrderBy(item => item.SlotPosition)
                .Select(item => item.ObjectId)
                .ToList();

            if (equippedItemIds.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Target has no enhanceable equipped or backpack items"
                });
                return;
            }

            if (!ReferenceEquals(playerWithItemBeingEnhanced, enhancerPlayer))
            {
                List<string> requestedItems = new();
                foreach (string itemId in equippedItemIds)
                {
                    DbInventoryItem dbItem = playerWithItemBeingEnhanced.Inventory.AllItems.FirstOrDefault(item => item.ObjectId == itemId);
                    if (dbItem == null)
                        continue;

                    EnhancementChoice choice = ResolvePreferredEnhancement(enhancerPlayer, playerWithItemBeingEnhanced, dbItem, selectedCraftSkill, useDarknessFallsSeals);
                    bool usesDarknessFallsSeals = useDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, dbItem, selectedSkill);
                    if (choice == null || !string.IsNullOrEmpty(choice.Preview?.Error) || (!usesDarknessFallsSeals && EnhanceComplete.TryGetMaterialError(choice.Preview, out _)))
                        continue;

                    requestedItems.Add(dbItem.Name);
                    EnhancementRequestService.CreateOrRefresh(enhancerPlayer, playerWithItemBeingEnhanced, dbItem, selectedSkill, useDarknessFallsSeals);
                }

                if (requestedItems.Count == 0)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Target has no items currently eligible for enhancement"
                    });
                    return;
                }

                playerWithItemBeingEnhanced.Out.SendMessage(
                    $"{enhancerPlayer.Name} wants to enhance {requestedItems.Count} of your items. Open /enhance within {EnhancementRequestService.RequestTimeoutSeconds} seconds to accept or decline.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                enhancerPlayer.Out.SendMessage(
                    $"Enhancement request sent to {playerWithItemBeingEnhanced.Name}.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    pendingApproval = true,
                    requestCount = requestedItems.Count,
                    message = $"{playerWithItemBeingEnhanced.Name} must approve these enhancements in /enhance."
                });
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, completionSource, enhancerPlayer, targetPlayer, equippedItemIds, selectedCraftSkill, useDarknessFallsSeals) = state;

                if (EnhanceComplete.IsTimedActionInProgress(enhancerPlayer))
                {
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "You are already busy with another timed action"
                    });
                    completionSource.SetResult();
                    return;
                }

                List<BulkEnhanceItemResult> results = new();
                int successCount = 0;
                int queuedCount = 0;
                bool interrupted = false;
                List<(BTPlayer targetPlayer, GameInventoryItem item, AbstractCraftingSkill craftSkill)> queuedEnhancements = new();

                foreach (string itemId in equippedItemIds)
                {
                    DbInventoryItem dbItem = targetPlayer.Inventory.AllItems.FirstOrDefault(item => item.ObjectId == itemId);
                    if (dbItem == null)
                    {
                        results.Add(new BulkEnhanceItemResult
                        {
                            itemId = itemId,
                            success = false,
                            error = "Item no longer found"
                        });
                        continue;
                    }

                    EnhancementChoice choice = ResolvePreferredEnhancement(enhancerPlayer, targetPlayer, dbItem, selectedCraftSkill, useDarknessFallsSeals);
                    if (choice == null)
                    {
                        results.Add(new BulkEnhanceItemResult
                        {
                            itemId = dbItem.ObjectId,
                            itemName = dbItem.Name,
                            slot = dbItem.SlotPosition,
                            success = false,
                            error = "No eligible enhancement available"
                        });
                        continue;
                    }

                    if (!string.IsNullOrEmpty(choice.Preview?.Error))
                    {
                        results.Add(new BulkEnhanceItemResult
                        {
                            itemId = dbItem.ObjectId,
                            itemName = dbItem.Name,
                            slot = dbItem.SlotPosition,
                            skill = choice.CraftSkill.eSkill,
                            success = false,
                            error = choice.Preview.Error
                        });
                        continue;
                    }

                    bool usesDarknessFallsSeals = useDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, dbItem, choice.CraftSkill.eSkill);
                    if (!usesDarknessFallsSeals && EnhanceComplete.TryGetMaterialError(choice.Preview, out string materialError))
                    {
                        results.Add(new BulkEnhanceItemResult
                        {
                            itemId = dbItem.ObjectId,
                            itemName = dbItem.Name,
                            slot = dbItem.SlotPosition,
                            skill = choice.CraftSkill.eSkill,
                            success = false,
                            error = materialError
                        });
                        continue;
                    }

                    queuedEnhancements.Add((targetPlayer, new GameInventoryItem(dbItem), choice.CraftSkill));
                    queuedCount++;
                }

                foreach (var queuedEnhancement in queuedEnhancements)
                {
                    enhancerPlayer.Out.SendTimerWindow($"Enhancing {queuedEnhancement.item.Name}", EnhancementDurationSeconds);
                    EnhancementResult result = await EnhanceComplete.ScheduleEnhancement(
                        enhancerPlayer,
                        queuedEnhancement.targetPlayer,
                        queuedEnhancement.item,
                        queuedEnhancement.craftSkill,
                        useDarknessFallsSeals);

                    if (result?.Success == true)
                        successCount++;

                    results.Add(new BulkEnhanceItemResult
                    {
                        itemId = queuedEnhancement.item.ObjectId,
                        itemName = queuedEnhancement.item.Name,
                        slot = queuedEnhancement.item.SlotPosition,
                        skill = queuedEnhancement.craftSkill.eSkill,
                        success = result?.Success == true,
                        error = result?.Error
                    });

                    if (EnhanceComplete.IsInterruptedResult(result))
                    {
                        interrupted = true;
                        break;
                    }
                }

                int failureCount = results.Count(result => !result.success);
                string message = interrupted
                    ? EnhanceComplete.EnhancementInterruptedError
                    : successCount > 0
                    ? $"Enhanced {successCount} item{(successCount == 1 ? string.Empty : "s")} for {targetPlayer.Name}."
                    : $"No items were enhanced for {targetPlayer.Name}.";

                await context.Response.WriteAsJsonAsync(new
                {
                    success = successCount > 0,
                    successCount,
                    failureCount,
                    totalCount = queuedCount,
                    message,
                    results
                });

                completionSource.SetResult();
            }, (c, taskCompletionSource, enhancerPlayer, playerWithItemBeingEnhanced, equippedItemIds, selectedCraftSkill, useDarknessFallsSeals));

            await taskCompletionSource.Task;
        }

        private static EnhancementChoice ResolvePreferredEnhancement(BTPlayer enhancerPlayer, BTPlayer targetPlayer, DbInventoryItem item, AbstractCraftingSkill selectedCraftSkill, bool useDarknessFallsSeals)
        {
            if (item == null)
                return null;

            GameInventoryItem previewItem = new GameInventoryItem(item);
            if (useDarknessFallsSeals
                && DarknessFallsSealEnhancementService.CanApplySealRewards(previewItem)
                && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, previewItem, selectedCraftSkill.eSkill))
            {
                return new EnhancementChoice(selectedCraftSkill, new EnhancementPreviewResponse
                {
                    Skill = selectedCraftSkill.eSkill,
                    CrafterName = EnhancementManager.GetCrafterName(selectedCraftSkill.eSkill),
                    Preview = new EnhancementPreview()
                });
            }

            EnhancementPreviewResponse preview = selectedCraftSkill.PreviewEnhancement(enhancerPlayer, previewItem, false, true, targetPlayer, useDarknessFallsSeals);
            if (preview != null)
                return new EnhancementChoice(selectedCraftSkill, preview);

            return null;
        }

        private sealed class EnhancementChoice
        {
            public EnhancementChoice(AbstractCraftingSkill craftSkill, EnhancementPreviewResponse preview)
            {
                CraftSkill = craftSkill;
                Preview = preview;
            }

            public AbstractCraftingSkill CraftSkill { get; }
            public EnhancementPreviewResponse Preview { get; }
        }
    }

    public class EnhanceCompleteEquippedDto
    {
        public string player { get; set; }
        public eCraftingSkill craftSkillValue { get; set; }
        public string enhancementMode { get; set; }
    }

    public class BulkEnhanceItemResult
    {
        public string itemId { get; set; }
        public string itemName { get; set; }
        public int slot { get; set; }
        public eCraftingSkill skill { get; set; }
        public bool success { get; set; }
        public string error { get; set; }
    }
}
