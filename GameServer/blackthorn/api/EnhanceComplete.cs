using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/enhance/complete", "Complete item enhancement")]
    public class EnhanceComplete : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int EnhancementDurationSeconds = 3;
        private const string ScheduledEnhancementProperty = "blackthorn_scheduled_enhancement";
        internal const string EnhancementInterruptedError = "Enhancement was interrupted";
        private static readonly ConcurrentDictionary<string, BTPlayer> ItemsBeingEnhanced = new();

        private sealed class ScheduledEnhancement
        {
            private int _completionStarted;

            public BTPlayer EnhancerPlayer { get; set; }
            public BTPlayer TargetPlayer { get; set; }
            public GameInventoryItem Item { get; set; }
            public AbstractCraftingSkill CraftSkill { get; set; }
            public bool UseDarknessFallsSeals { get; set; } = true;
            public ECSGameTimer Timer { get; set; }
            public TaskCompletionSource<EnhancementResult> CompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public bool TryBeginCompletion()
            {
                return Interlocked.CompareExchange(ref _completionStarted, 1, 0) == 0;
            }
        }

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
            EnhanceCompleteDto dto = JsonConvert.DeserializeObject<EnhanceCompleteDto>(body);
            if (dto == null || string.IsNullOrWhiteSpace(dto.itemId) || string.IsNullOrWhiteSpace(dto.player))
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

            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(selectedSkill);
            if (craftSkill == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid crafting skill"
                });
                return;
            }
         

            DbInventoryItem dbItem = playerWithItemBeingEnhanced?.Inventory.AllItems.Where(A => A.ObjectId == dto.itemId).FirstOrDefault();
            if (dbItem == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Item or player not found"
                });
                return;
            }

            bool useDarknessFallsSeals = EnhanceGetPlayers.UsesDarknessFallsSeals(dbItem);

            if (!ReferenceEquals(playerWithItemBeingEnhanced, enhancerPlayer))
            {
                GameInventoryItem requestItem = new GameInventoryItem(dbItem);
                bool existingDfSealReward = DarknessFallsSealEnhancementService.CanApplySealRewards(requestItem)
                    && useDarknessFallsSeals
                    && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, requestItem, craftSkill.eSkill, out _);
                EnhancementPreviewResponse preview = existingDfSealReward
                    ? new EnhancementPreviewResponse()
                    : craftSkill.PreviewEnhancement(enhancerPlayer, requestItem, false, true, playerWithItemBeingEnhanced, useDarknessFallsSeals);
                if (!string.IsNullOrEmpty(preview?.Error))
                {
                    await c.Response.WriteAsJsonAsync(new EnhancementResult
                    {
                        Success = false,
                        Error = preview.Error
                    });
                    return;
                }

                bool usesDarknessFallsSeals = useDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, requestItem, craftSkill.eSkill);
                if (!usesDarknessFallsSeals && TryGetMaterialError(preview, out string materialError))
                {
                    await c.Response.WriteAsJsonAsync(new EnhancementResult
                    {
                        Success = false,
                        Error = materialError
                    });
                    return;
                }

                if (IsItemBeingEnhanced(dbItem.ObjectId, out _))
                {
                    enhancerPlayer.Out.SendMessage(
                        $"{playerWithItemBeingEnhanced.Name} is already enhancing that item right now, try again in a moment.",
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"{playerWithItemBeingEnhanced.Name} is already enhancing that item right now, try again in a moment."
                    });
                    return;
                }

                EnhancementRequest request = EnhancementRequestService.CreateOrRefresh(enhancerPlayer, playerWithItemBeingEnhanced, dbItem, selectedSkill, useDarknessFallsSeals);
                playerWithItemBeingEnhanced.Out.SendMessage(
                    $"{enhancerPlayer.Name} wants to enhance your {dbItem.Name}. Open /enhance within {EnhancementRequestService.RequestTimeoutSeconds} seconds to accept or decline.",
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
                    requestId = request?.Id,
                    message = $"{playerWithItemBeingEnhanced.Name} must approve this enhancement in /enhance."
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (dbItem, enhancerPlayer, playerWithItemBeingEnhanced, craftSkill, useDarknessFallsSeals, completionSource) = state;

                try
                {
                    GameInventoryItem item = new GameInventoryItem(dbItem);
                    bool existingDfSealReward = DarknessFallsSealEnhancementService.CanApplySealRewards(item)
                        && useDarknessFallsSeals
                        && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, item, craftSkill.eSkill, out _);
                    EnhancementPreviewResponse preview = existingDfSealReward
                        ? new EnhancementPreviewResponse()
                        : craftSkill.PreviewEnhancement(enhancerPlayer, item, false, true, playerWithItemBeingEnhanced, useDarknessFallsSeals);
                    if (!string.IsNullOrEmpty(preview?.Error))
                    {
                        completionSource.SetResult(new EnhancementResult
                        {
                            Success = false,
                            Error = preview.Error
                        });
                        return;
                    }

                    bool usesDarknessFallsSeals = useDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, item, craftSkill.eSkill);
                    if (!usesDarknessFallsSeals && TryGetMaterialError(preview, out string materialError))
                    {
                        completionSource.SetResult(new EnhancementResult
                        {
                            Success = false,
                            Error = materialError
                        });
                        return;
                    }

                    if (IsTimedActionInProgress(enhancerPlayer))
                    {
                        completionSource.SetResult(new EnhancementResult
                        {
                            Success = false,
                            Error = "You are already busy with another timed action"
                        });
                        return;
                    }

                    enhancerPlayer.Out.SendTimerWindow($"Enhancing {item.Name}", EnhancementDurationSeconds);
                    completionSource.SetResult(ScheduleEnhancement(enhancerPlayer, playerWithItemBeingEnhanced, item, craftSkill, useDarknessFallsSeals));
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (dbItem, enhancerPlayer, playerWithItemBeingEnhanced, craftSkill, useDarknessFallsSeals, completionSource));

            object completion = await completionSource.Task;
            EnhancementResult response = completion is Task<EnhancementResult> enhancementTask
                ? await enhancementTask
                : (EnhancementResult) completion;
            await c.Response.WriteAsJsonAsync(response);
            taskCompletionSource.SetResult();
        }

        internal static Task<EnhancementResult> ScheduleEnhancement(
            BTPlayer enhancerPlayer,
            BTPlayer targetPlayer,
            GameInventoryItem item,
            AbstractCraftingSkill craftSkill,
            bool useDarknessFallsSeals = true)
        {
            ScheduledEnhancement scheduledEnhancement = new()
            {
                EnhancerPlayer = enhancerPlayer,
                TargetPlayer = targetPlayer,
                Item = item,
                CraftSkill = craftSkill,
                UseDarknessFallsSeals = useDarknessFallsSeals,
            };

            enhancerPlayer.CraftTimer = new ECSGameTimer(enhancerPlayer)
            {
                Callback = new ECSGameTimer.ECSTimerCallback(FinishEnhancement)
            };
            scheduledEnhancement.Timer = enhancerPlayer.CraftTimer;
            if (!string.IsNullOrEmpty(item?.ObjectId))
                ItemsBeingEnhanced[item.ObjectId] = enhancerPlayer;
            enhancerPlayer.CraftTimer.Properties.SetProperty(ScheduledEnhancementProperty, scheduledEnhancement);
            enhancerPlayer.TempProperties.SetProperty(ScheduledEnhancementProperty, scheduledEnhancement);
            enhancerPlayer.CraftTimer.Start(EnhancementDurationSeconds * 1000);

            return scheduledEnhancement.CompletionSource.Task;
        }

        private static int FinishEnhancement(ECSGameTimer timer)
        {
            ScheduledEnhancement scheduledEnhancement = timer.Properties.GetProperty<ScheduledEnhancement>(ScheduledEnhancementProperty);
            if (scheduledEnhancement == null || !scheduledEnhancement.TryBeginCompletion())
                return 0;

            BTPlayer enhancerPlayer = scheduledEnhancement.EnhancerPlayer;
            BTPlayer targetPlayer = scheduledEnhancement.TargetPlayer;
            GameInventoryItem item = scheduledEnhancement.Item;
            AbstractCraftingSkill craftSkill = scheduledEnhancement.CraftSkill;
            bool useDarknessFallsSeals = scheduledEnhancement.UseDarknessFallsSeals;

            ClearScheduledEnhancement(enhancerPlayer, scheduledEnhancement);
            timer.Stop();
            if (enhancerPlayer != null)
            {
                if (ReferenceEquals(enhancerPlayer.CraftTimer, timer))
                    enhancerPlayer.CraftTimer = null;

                enhancerPlayer.Out.SendCloseTimerWindow();
            }

            if (enhancerPlayer == null || targetPlayer == null || item == null || craftSkill == null)
            {
                scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
                {
                    Success = false,
                    Error = "Enhancement could not be completed"
                });
                return 0;
            }

            DbInventoryItem liveDbItem = targetPlayer.Inventory.AllItems.FirstOrDefault(dbItem => dbItem.ObjectId == item.ObjectId);
            if (liveDbItem == null)
            {
                scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
                {
                    Success = false,
                    Error = "Item is no longer in the target player's inventory"
                });
                return 0;
            }

            item = new GameInventoryItem(liveDbItem);
            string dfError = null;
            if (useDarknessFallsSeals
                && DarknessFallsSealEnhancementService.CanApplySealRewards(item)
                && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, item, craftSkill.eSkill, out dfError))
            {
                if (!DarknessFallsSealEnhancementService.TryConsumeSeals(enhancerPlayer, item, out string sealError))
                {
                    scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
                    {
                        Success = false,
                        Error = sealError
                    });
                    return 0;
                }

                DarknessFallsSealEnhancementService.MarkForDoubleRewards(item);
                if (DarknessFallsSealEnhancementService.CanApplyToCompletedMasterpiece(item))
                    QualityAssessmentService.AwardDarknessFallsSealBonusRewards(targetPlayer, item, item.ItemData);
                scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
                {
                    Success = true
                });
                return 0;
            }
            else if (useDarknessFallsSeals
                && DarknessFallsSealEnhancementService.CanApplySealRewards(item)
                && enhancerPlayer.CurrentRegionID == DarknessFallsSealEnhancementService.DarknessFallsRegionId
                && !string.IsNullOrEmpty(dfError))
            {
                scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
                {
                    Success = false,
                    Error = dfError
                });
                return 0;
            }

            EnhancementPreviewResponse preview = craftSkill.PreviewEnhancement(enhancerPlayer, item, false, true, targetPlayer, useDarknessFallsSeals);
            if (!string.IsNullOrEmpty(preview?.Error))
            {
                scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
                {
                    Success = false,
                    Error = preview.Error
                });
                return 0;
            }

            bool usesDarknessFallsSeals = useDarknessFallsSeals && DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, item, craftSkill.eSkill);
            if (!usesDarknessFallsSeals && TryGetMaterialError(preview, out string materialError, ReferenceEquals(enhancerPlayer, targetPlayer) ? null : enhancerPlayer.Name))
            {
                scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
                {
                    Success = false,
                    Error = materialError
                });
                return 0;
            }

            EnhancementResult result = craftSkill.HandleEnhancement(
                enhancerPlayer,
                targetPlayer,
                item,
                EnhancementManager.GetSecondaries(craftSkill.eSkill),
                useDarknessFallsSeals);

            scheduledEnhancement.CompletionSource.TrySetResult(result ?? new EnhancementResult
            {
                Success = false,
                Error = "Enhancement failed"
            });
            return 0;
        }

        internal static bool TryCancelScheduledEnhancement(GamePlayer player, string error = EnhancementInterruptedError)
        {
            ScheduledEnhancement scheduledEnhancement = player?.TempProperties.GetProperty<ScheduledEnhancement>(ScheduledEnhancementProperty, null);
            if (scheduledEnhancement == null || !scheduledEnhancement.TryBeginCompletion())
                return false;

            ClearScheduledEnhancement(player, scheduledEnhancement);
            scheduledEnhancement.Timer?.Stop();
            if (player != null && ReferenceEquals(player.CraftTimer, scheduledEnhancement.Timer))
                player.CraftTimer = null;

            return scheduledEnhancement.CompletionSource.TrySetResult(new EnhancementResult
            {
                Success = false,
                Error = error
            });
        }

        internal static bool IsInterruptedResult(EnhancementResult result)
        {
            return string.Equals(result?.Error, EnhancementInterruptedError, StringComparison.Ordinal);
        }

        private static void ClearScheduledEnhancement(GamePlayer player, ScheduledEnhancement scheduledEnhancement)
        {
            if (player?.TempProperties.GetProperty<ScheduledEnhancement>(ScheduledEnhancementProperty, null) == scheduledEnhancement)
                player.TempProperties.RemoveProperty(ScheduledEnhancementProperty);

            string objectId = scheduledEnhancement?.Item?.ObjectId;
            if (!string.IsNullOrEmpty(objectId))
                ItemsBeingEnhanced.TryRemove(objectId, out _);
        }

        internal static bool IsItemBeingEnhanced(string objectId, out string enhancerName)
        {
            enhancerName = null;
            if (string.IsNullOrEmpty(objectId))
                return false;

            if (!ItemsBeingEnhanced.TryGetValue(objectId, out BTPlayer enhancerPlayer))
                return false;

            enhancerName = enhancerPlayer?.Name;
            return true;
        }

        internal static bool IsTimedActionInProgress(GamePlayer player)
        {
            return player?.CraftTimer?.IsAlive == true;
        }

        internal static bool TryGetMaterialError(EnhancementPreviewResponse preview, out string error, string payerName = null)
        {
            error = null;
            if (preview?.Preview == null)
                return false;

            if (preview.Preview.BarsCount >= preview.Preview.BarsNeeded)
                return false;

            error = string.IsNullOrWhiteSpace(payerName)
                ? $"You need {preview.Preview.BarsNeeded} {preview.Preview.Name} to enhance this item, but you only have {preview.Preview.BarsCount}!"
                : $"{payerName} needs {preview.Preview.BarsNeeded} {preview.Preview.Name} to enhance this item, but only has {preview.Preview.BarsCount}!";
            return true;
        }
    }
    public class EnhanceCompleteDto
    {
        public string player
        {
            get;
            set;
        }
        public string itemId
        {
            get;
            set;
        }
        public string barsId
        {
            get;
            set;
        }
        public eCraftingSkill craftSkillValue
        {
            get;
            set;
        }
    }



}
