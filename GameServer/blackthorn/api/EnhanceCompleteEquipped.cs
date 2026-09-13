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

            if (!CharacterModeRules.CanInteract(enhancerPlayer, playerWithItemBeingEnhanced, true))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Race to 50 characters can only be enhanced by other Race to 50 characters"
                });
                return;
            }

            eCraftingSkill selectedSkill = dto.craftSkillValue != 0 ? dto.craftSkillValue : enhancerPlayer.CraftingPrimarySkill;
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
                .Where(AbstractCraftingSkill.IsEnhanceableItemType)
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
                int inFlightCount = 0;
                foreach (string itemId in equippedItemIds)
                {
                    DbInventoryItem dbItem = playerWithItemBeingEnhanced.Inventory.AllItems.FirstOrDefault(item => item.ObjectId == itemId);
                    if (dbItem == null)
                        continue;

                    if (EnhanceComplete.IsItemBeingEnhanced(dbItem.ObjectId, out _))
                    {
                        inFlightCount++;
                        continue;
                    }

                    bool itemUsesDarknessFallsSeals = EnhanceGetPlayers.UsesDarknessFallsSeals(dbItem);

                    EnhancementChoice choice = ResolvePreferredEnhancement(enhancerPlayer, playerWithItemBeingEnhanced, dbItem, selectedCraftSkill, itemUsesDarknessFallsSeals);
                    bool usesDarknessFallsSeals = itemUsesDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, dbItem, selectedSkill);
                    if (choice == null || !string.IsNullOrEmpty(choice.Preview?.Error) || (!usesDarknessFallsSeals && EnhanceComplete.TryGetMaterialError(choice.Preview, out _)))
                        continue;

                    requestedItems.Add(dbItem.Name);
                    EnhancementRequestService.CreateOrRefresh(enhancerPlayer, playerWithItemBeingEnhanced, dbItem, selectedSkill, itemUsesDarknessFallsSeals);
                }

                if (inFlightCount > 0)
                    enhancerPlayer.Out.SendMessage(
                        $"{playerWithItemBeingEnhanced.Name} is already enhancing {inFlightCount} of those item{(inFlightCount == 1 ? string.Empty : "s")} right now, try again in a moment.",
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);

                if (requestedItems.Count == 0)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = inFlightCount > 0
                            ? $"{playerWithItemBeingEnhanced.Name} is already enhancing those items right now, try again in a moment."
                            : "Target has no items currently eligible for enhancement"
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

            TaskCompletionSource<BulkEnhancePreparationResult> preparationCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (enhancerPlayer, targetPlayer, equippedItemIds, selectedCraftSkill, preparationCompletion) = state;

                try
                {
                    if (EnhanceComplete.IsTimedActionInProgress(enhancerPlayer))
                    {
                        preparationCompletion.SetResult(new BulkEnhancePreparationResult
                        {
                            ImmediateResponse = new
                            {
                                success = false,
                                error = "You are already busy with another timed action"
                            }
                        });
                        return;
                    }

                    List<BulkEnhanceItemResult> results = new();
                    List<QueuedBulkEnhancement> queuedEnhancements = new();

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

                        bool itemUsesDarknessFallsSeals = EnhanceGetPlayers.UsesDarknessFallsSeals(dbItem);

                        EnhancementChoice choice = ResolvePreferredEnhancement(enhancerPlayer, targetPlayer, dbItem, selectedCraftSkill, itemUsesDarknessFallsSeals);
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

                        bool usesDarknessFallsSeals = itemUsesDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, dbItem, choice.CraftSkill.eSkill);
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

                        queuedEnhancements.Add(new QueuedBulkEnhancement(targetPlayer, new GameInventoryItem(dbItem), choice.CraftSkill, itemUsesDarknessFallsSeals));
                    }

                    preparationCompletion.SetResult(new BulkEnhancePreparationResult
                    {
                        Results = results,
                        QueuedEnhancements = queuedEnhancements
                    });
                }
                catch (Exception e)
                {
                    preparationCompletion.SetException(e);
                }
            }, (enhancerPlayer, playerWithItemBeingEnhanced, equippedItemIds, selectedCraftSkill, preparationCompletion));

            BulkEnhancePreparationResult preparation = await preparationCompletion.Task;
            if (preparation.ImmediateResponse != null)
            {
                await c.Response.WriteAsJsonAsync(preparation.ImmediateResponse);
                taskCompletionSource.SetResult();
                return;
            }

            List<BulkEnhanceItemResult> results = preparation.Results;
            int successCount = 0;
            bool interrupted = false;

            foreach (QueuedBulkEnhancement queuedEnhancement in preparation.QueuedEnhancements)
            {
                EnhancementResult result = await StartQueuedEnhancement(enhancerPlayer, queuedEnhancement);

                if (result?.Success == true)
                    successCount++;

                results.Add(new BulkEnhanceItemResult
                {
                    itemId = queuedEnhancement.Item.ObjectId,
                    itemName = queuedEnhancement.Item.Name,
                    slot = queuedEnhancement.Item.SlotPosition,
                    skill = queuedEnhancement.CraftSkill.eSkill,
                    success = result?.Success == true,
                    error = result?.Error
                });

                if (EnhanceComplete.IsInterruptedResult(result))
                {
                    interrupted = true;
                    break;
                }
            }

            int queuedCount = preparation.QueuedEnhancements.Count;
            int failureCount = results.Count(result => !result.success);
            string message = interrupted
                ? EnhanceComplete.EnhancementInterruptedError
                : successCount > 0
                ? $"Enhanced {successCount} item{(successCount == 1 ? string.Empty : "s")} for {playerWithItemBeingEnhanced.Name}."
                : $"No items were enhanced for {playerWithItemBeingEnhanced.Name}.";

            await c.Response.WriteAsJsonAsync(new
            {
                success = successCount > 0,
                successCount,
                failureCount,
                totalCount = queuedCount,
                message,
                results
            });

            taskCompletionSource.SetResult();
        }

        private static async Task<EnhancementResult> StartQueuedEnhancement(BTPlayer enhancerPlayer, QueuedBulkEnhancement queuedEnhancement)
        {
            TaskCompletionSource<Task<EnhancementResult>> startCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (enhancerPlayer, queuedEnhancement, startCompletion) = state;

                try
                {
                    enhancerPlayer.Out.SendTimerWindow($"Enhancing {queuedEnhancement.Item.Name}", EnhancementDurationSeconds);
                    startCompletion.SetResult(EnhanceComplete.ScheduleEnhancement(
                        enhancerPlayer,
                        queuedEnhancement.TargetPlayer,
                        queuedEnhancement.Item,
                        queuedEnhancement.CraftSkill,
                        queuedEnhancement.UseDarknessFallsSeals));
                }
                catch (Exception e)
                {
                    startCompletion.SetException(e);
                }
            }, (enhancerPlayer, queuedEnhancement, startCompletion));

            return await await startCompletion.Task;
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

        private sealed class QueuedBulkEnhancement
        {
            public QueuedBulkEnhancement(BTPlayer targetPlayer, GameInventoryItem item, AbstractCraftingSkill craftSkill, bool useDarknessFallsSeals)
            {
                TargetPlayer = targetPlayer;
                Item = item;
                CraftSkill = craftSkill;
                UseDarknessFallsSeals = useDarknessFallsSeals;
            }

            public BTPlayer TargetPlayer { get; }
            public GameInventoryItem Item { get; }
            public AbstractCraftingSkill CraftSkill { get; }
            public bool UseDarknessFallsSeals { get; }
        }

        private sealed class BulkEnhancePreparationResult
        {
            public object ImmediateResponse { get; set; }
            public List<BulkEnhanceItemResult> Results { get; set; } = new();
            public List<QueuedBulkEnhancement> QueuedEnhancements { get; set; } = new();
        }
    }

    public class EnhanceCompleteEquippedDto
    {
        public string player { get; set; }
        public eCraftingSkill craftSkillValue { get; set; }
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
