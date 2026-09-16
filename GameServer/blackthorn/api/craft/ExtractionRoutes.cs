using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class ExtractionRequestDto
    {
        public string itemObjectId { get; set; }

        /// <summary>"glow" or "skin". Ignored by the priming route.</summary>
        public string kind { get; set; }
    }

    /// <summary>
    /// Shared shaping for the extraction tab, so the state route and the two action routes all
    /// answer with the same view of an item and never disagree about why something is blocked.
    /// </summary>
    internal static class ExtractionRouteHelper
    {
        internal static EExtractionKind ParseKind(string kind)
        {
            return kind?.ToLowerInvariant() switch
            {
                "glow" => EExtractionKind.Glow,
                "skin" => EExtractionKind.Skin,
                _ => EExtractionKind.None
            };
        }

        internal static List<DbInventoryItem> GetCandidateItems(GamePlayer player)
        {
            List<DbInventoryItem> items = new();

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.MinEquipable, eInventorySlot.MaxEquipable))
            {
                if (ItemExtractionService.IsExtractableItem(item))
                    items.Add(item);
            }

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (ItemExtractionService.IsExtractableItem(item))
                    items.Add(item);
            }

            return items;
        }

        internal static object DescribeItem(GamePlayer player, DbInventoryItem item)
        {
            return DescribeItem(player, item, ItemExtractionService.KeepState.Resolve(player));
        }

        internal static object DescribeItem(GamePlayer player, DbInventoryItem item, in ItemExtractionService.KeepState keepState)
        {
            bool canPrime = ItemExtractionService.CanPrime(player, item, keepState, out string primeFailureReason);
            bool canExtractGlow = ItemExtractionService.CanExtract(player, item, EExtractionKind.Glow, keepState, out string glowFailureReason);
            bool canExtractSkin = ItemExtractionService.CanExtract(player, item, EExtractionKind.Skin, keepState, out string skinFailureReason);

            return new
            {
                item = new AppInventoryItem(item) { slot = item.SlotPosition },
                primed = ItemExtractionService.IsPrimed(item),
                primedBy = item.ItemData?.PrimedBy,
                primingProgress = ItemExtractionService.GetPrimingProgress(item),
                primingPointsNeeded = ItemExtractionService.GetPrimingPointsNeeded(item),
                primingBasePoints = ItemExtractionService.GetPrimingBasePoints(item),
                primingComplete = ItemExtractionService.IsPrimingComplete(item),
                extractionCount = item.ItemData?.ExtractionCount ?? 0,
                capturedModel = ItemExtractionService.GetCapturedModel(item),
                capturedGlow = ItemExtractionService.GetCapturedGlow(item),
                canPrime,
                primeFailureReason,
                canExtractGlow,
                glowFailureReason,
                canExtractSkin,
                skinFailureReason,
            };
        }
    }

    [APIRoute(APIMethod.POST, "/extraction/state", "Items that can be primed or extracted from")]
    public class ExtractionStateRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, completion) = state;
                List<object> items = new();
                ItemExtractionService.KeepState keepState = ItemExtractionService.KeepState.Resolve(player);

                foreach (DbInventoryItem item in ExtractionRouteHelper.GetCandidateItems(player))
                    items.Add(ExtractionRouteHelper.DescribeItem(player, item, keepState));

                bool atKeep = keepState.AtKeep;
                string keepFailureReason = keepState.FailureReason;
                FrontierResourceCounts resources = KeepReforgeService.GetCarriedResourceCounts(player);

                completion.SetResult(new
                {
                    success = true,
                    hasSkinExtraction = ItemExtractionService.HasExtractionBonus(player, EExtractionKind.Skin),
                    hasGlowExtraction = ItemExtractionService.HasExtractionBonus(player, EExtractionKind.Glow),
                    atKeep,
                    keepFailureReason,
                    primingResourceCost = ItemExtractionService.PrimingResourceCost,
                    extractionResourceCost = ItemExtractionService.ExtractionResourceCost,
                    requiredCraftingSkill = ItemExtractionService.RequiredCraftingSkill,
                    frontierResourceCarryCap = KeepReforgeService.GetFrontierResourceCarryCap(player),
                    frontierResourceCarryCaps = KeepReforgeService.GetCarryCapsForApi(player),
                    resources = new
                    {
                        albion = resources.albion,
                        midgard = resources.midgard,
                        hibernia = resources.hibernia,
                        veilDust = resources.veilDust,
                    },
                    items,
                });
            }, (Player, responseCompletionSource));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/extraction/prime", "Prime an item for extraction")]
    public class ExtractionPrimeRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            ExtractionRequestDto dto = JsonConvert.DeserializeObject<ExtractionRequestDto>(body);

            if (string.IsNullOrWhiteSpace(dto?.itemObjectId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, completion, itemObjectId) = state;

                // Posted actions run in parallel, so two primings arriving in one tick would both
                // pass the checks and spend two sets of resources on the one item.
                lock (player.Inventory.Lock)
                {
                    DbInventoryItem item = FindCandidate(player, itemObjectId);

                    if (item == null)
                    {
                        completion.SetResult(new { success = false, error = "Item not found." });
                        return;
                    }

                    bool primed = ItemExtractionService.TryPrime(player, item, out string failureReason);
                    completion.SetResult(new
                    {
                        success = primed,
                        error = primed ? null : failureReason,
                        item = ExtractionRouteHelper.DescribeItem(player, item),
                    });
                }
            }, (Player, responseCompletionSource, dto.itemObjectId));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
        }

        internal static DbInventoryItem FindCandidate(GamePlayer player, string itemObjectId)
        {
            foreach (DbInventoryItem item in ExtractionRouteHelper.GetCandidateItems(player))
            {
                if (item.ObjectId == itemObjectId)
                    return item;
            }

            return null;
        }
    }

    [APIRoute(APIMethod.POST, "/extraction/extract", "Extract a glow or skin pattern from a primed item")]
    public class ExtractionExtractRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            ExtractionRequestDto dto = JsonConvert.DeserializeObject<ExtractionRequestDto>(body);
            EExtractionKind kind = ExtractionRouteHelper.ParseKind(dto?.kind);

            if (string.IsNullOrWhiteSpace(dto?.itemObjectId) || kind is EExtractionKind.None)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, completion, itemObjectId, kind2) = state;

                // Posted actions run in parallel, so two extractions arriving in one tick would
                // both pass CanExtract on the one priming and mint two tradeable patterns from it.
                lock (player.Inventory.Lock)
                {
                    DbInventoryItem item = ExtractionPrimeRoute.FindCandidate(player, itemObjectId);

                    if (item == null)
                    {
                        completion.SetResult(new { success = false, error = "Item not found." });
                        return;
                    }

                    bool extracted = ItemExtractionService.TryExtract(player, item, kind2, out DbInventoryItem pattern, out string failureReason);
                    completion.SetResult(new
                    {
                        success = extracted,
                        error = extracted ? null : failureReason,
                        pattern = pattern == null ? null : new AppInventoryItem(pattern) { slot = pattern.SlotPosition },
                        item = ExtractionRouteHelper.DescribeItem(player, item),
                    });
                }
            }, (Player, responseCompletionSource, dto.itemObjectId, kind));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
}
