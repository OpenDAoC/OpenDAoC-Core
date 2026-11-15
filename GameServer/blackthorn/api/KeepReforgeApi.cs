using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Keeps;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    public sealed class KeepReforgeRequestDto
    {
        public string itemId { get; set; }
        public string orderId { get; set; }
        public FrontierResourceCounts resources { get; set; }
        public string timerVersion { get; set; }
        public int? requiredCraftSkill { get; set; }
        public List<KeepReforgeStatLine> stats { get; set; } = new();
        public bool wantsSkin { get; set; }
        public bool wantsGlow { get; set; }
        public string applierName { get; set; }
        public int depositId { get; set; }
        public int effectId { get; set; }
    }

    public sealed class KeepReforgeOrderDto
    {
        public string timerVersion { get; set; }
        public string orderId { get; set; }
        public int keepId { get; set; }
        public string keepName { get; set; }
        public string ownerName { get; set; }
        public string itemName { get; set; }
        public int itemLevel { get; set; }
        public int itemModel { get; set; }
        public double originalUtility { get; set; }
        public double finalUtility { get; set; }
        public int requiredCraftSkill { get; set; }
        public string requiredCraftSkillName { get; set; }
        public string requiredMaterialId { get; set; }
        public string requiredMaterialName { get; set; }
        public int materialsRequired { get; set; }
        public int materialsDeposited { get; set; }
        public int albionResourcesRequired { get; set; }
        public int midgardResourcesRequired { get; set; }
        public int hiberniaResourcesRequired { get; set; }
        public int albionResourcesStored { get; set; }
        public int midgardResourcesStored { get; set; }
        public int hiberniaResourcesStored { get; set; }
        public int veilDustResourcesRequired { get; set; }
        public int veilDustResourcesStored { get; set; }
        public int feedBlocksRequired { get; set; }
        public int feedBlocksCompleted { get; set; }
        public int feedBlockSeconds { get; set; }
        public int nextFeedSeconds { get; set; }
        public int status { get; set; }
        public string statusName { get; set; }
        public string crafterName { get; set; }
        public string crafterSignature { get; set; }
        public int secondsRemaining { get; set; }
        public bool isMine { get; set; }
        public bool canDeposit { get; set; }
        public bool canStart { get; set; }
        public bool canClaim { get; set; }
        public bool canCancel { get; set; }
        public bool canEditStats { get; set; }
        public List<KeepReforgeStatLine> stats { get; set; } = new();
        public List<KeepReforgeStatLine> originalStats { get; set; } = new();
        public bool wantsSkin { get; set; }
        public bool wantsGlow { get; set; }
        public string appearanceApplierName { get; set; }
        public int appliedSkinModel { get; set; }
        public string appliedSkinName { get; set; }
        public string appliedSkinBy { get; set; }
        public int appliedGlowEffect { get; set; }
        public string appliedGlowName { get; set; }
        public string appliedGlowBy { get; set; }
        public bool canEditAppearanceRequest { get; set; }
        public bool mayApplySkin { get; set; }
        public bool mayApplyGlow { get; set; }

        public KeepReforgeOrderDto(DbKeepReforgeOrder order, BTPlayer player, AbstractGameKeep currentKeep, DbInventoryItem originalItem = null)
        {
            orderId = order.OrderId;
            timerVersion = order.CompletesAt.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            keepId = order.KeepId;
            keepName = order.KeepName;
            ownerName = order.OwnerName;
            itemName = order.ItemName;
            itemLevel = order.ItemLevel;
            itemModel = order.ItemModel;
            originalUtility = order.OriginalUtility;
            finalUtility = order.FinalUtility;
            requiredCraftSkill = order.RequiredCraftSkill;
            requiredCraftSkillName = CraftingMgr.GetSkillFriendlyName((eCraftingSkill)order.RequiredCraftSkill);
            requiredMaterialId = string.Empty;
            requiredMaterialName = string.Empty;
            materialsRequired = KeepReforgeService.CrafterMaterialCost;
            materialsDeposited = KeepReforgeService.CrafterMaterialCost;
            albionResourcesRequired = order.AlbionResourcesRequired;
            midgardResourcesRequired = order.MidgardResourcesRequired;
            hiberniaResourcesRequired = order.HiberniaResourcesRequired;
            albionResourcesStored = order.AlbionResourcesStored;
            midgardResourcesStored = order.MidgardResourcesStored;
            hiberniaResourcesStored = order.HiberniaResourcesStored;
            veilDustResourcesRequired = order.VeilDustResourcesRequired;
            veilDustResourcesStored = order.VeilDustResourcesStored;
            feedBlocksRequired = order.FeedBlocksRequired;
            feedBlocksCompleted = order.FeedBlocksCompleted;
            feedBlockSeconds = order.FeedBlockSeconds;
            nextFeedSeconds = 0;
            status = order.Status;
            statusName = KeepReforgeService.GetOrderStatusDisplayName((KeepReforgeOrderStatus)order.Status);
            crafterName = order.CrafterName;
            crafterSignature = KeepReforgeService.BuildCrafterSignature(order);
            secondsRemaining = order.CompletesAt > System.DateTime.UtcNow && order.Status == (int)KeepReforgeOrderStatus.InProgress
                ? (int)(order.CompletesAt - System.DateTime.UtcNow).TotalSeconds
                : 0;
            isMine = order.OwnerPlayerId == player.ObjectId;
            bool atOrderKeep = currentKeep?.KeepID == order.KeepId && order.Realm == (int)player.Realm;
            bool needsStartResources = order.AlbionResourcesStored < order.AlbionResourcesRequired
                || order.MidgardResourcesStored < order.MidgardResourcesRequired
                || order.HiberniaResourcesStored < order.HiberniaResourcesRequired
                || order.VeilDustResourcesStored < order.VeilDustResourcesRequired;
            bool atExposedKeep = ExposedKeepService.Instance.IsExposed(currentKeep, player.Realm);
            canDeposit = atOrderKeep && KeepReforgeService.CanDepositResources(
                (KeepReforgeOrderStatus)order.Status,
                needsStartResources,
                atExposedKeep);
            canStart = currentKeep?.KeepID == order.KeepId && order.Realm == (int)player.Realm && atExposedKeep
                && order.Status == (int)KeepReforgeOrderStatus.ReadyForCrafter;
            canClaim = isMine && order.Status == (int)KeepReforgeOrderStatus.Complete;
            canCancel = isMine && order.Status is (int)KeepReforgeOrderStatus.AwaitingMaterials or (int)KeepReforgeOrderStatus.ReadyForCrafter;
            canEditStats = isMine
                && (order.Status == (int)KeepReforgeOrderStatus.AwaitingMaterials
                    || order.Status == (int)KeepReforgeOrderStatus.ReadyForCrafter
                    || order.Status == (int)KeepReforgeOrderStatus.Complete);
            stats = string.IsNullOrWhiteSpace(order.RequestedStatsJson)
                ? new List<KeepReforgeStatLine>()
                : JsonConvert.DeserializeObject<List<KeepReforgeStatLine>>(order.RequestedStatsJson) ?? new List<KeepReforgeStatLine>();
            // The saved plan can reduce/remove restricted bonuses. Caps must
            // come from the original escrow item rather than that edited plan.
            if (canEditStats && originalItem != null && originalItem.ObjectId == order.ItemObjectId
                && originalItem.OwnerID == "keep_reforge:" + order.OrderId)
                originalStats = KeepReforgeService.GetCurrentStatLines(originalItem);
            wantsSkin = order.WantsSkin;
            wantsGlow = order.WantsGlow;
            appearanceApplierName = order.AppearanceApplierName;
            appliedSkinModel = order.AppliedSkinModel;
            appliedSkinName = order.AppliedSkinName;
            appliedSkinBy = order.AppliedSkinBy;
            appliedGlowEffect = order.AppliedGlowEffect;
            appliedGlowName = order.AppliedGlowName;
            appliedGlowBy = order.AppliedGlowBy;
            canEditAppearanceRequest = isMine && KeepReforgeAppearanceService.IsRequestEditableStatus((KeepReforgeOrderStatus)order.Status);
            mayApplySkin = KeepReforgeAppearanceService.IsPermittedToApply(player, order, EExtractionKind.Skin, out _);
            mayApplyGlow = KeepReforgeAppearanceService.IsPermittedToApply(player, order, EExtractionKind.Glow, out _);
        }
        // Load editable originals in one batch, rather than one DB lookup per order.
        public static List<KeepReforgeOrderDto> CreateMany(List<DbKeepReforgeOrder> orders, BTPlayer player, AbstractGameKeep keep)
        {
            List<string> itemIds = new();
            foreach (DbKeepReforgeOrder order in orders)
            {
                if (order.OwnerPlayerId == player.ObjectId && order.Status is
                    (int)KeepReforgeOrderStatus.AwaitingMaterials or
                    (int)KeepReforgeOrderStatus.ReadyForCrafter or
                    (int)KeepReforgeOrderStatus.Complete)
                    itemIds.Add(order.ItemObjectId);
            }

            Dictionary<string, DbInventoryItem> originals = new();
            if (itemIds.Count > 0)
            {
                foreach (DbInventoryItem item in GameServer.Database.SelectObjects<DbInventoryItem>(
                    DB.Column("Inventory_ID").IsIn(itemIds.ToArray())))
                    originals[item.ObjectId] = item;
            }

            List<KeepReforgeOrderDto> result = new(orders.Count);
            foreach (DbKeepReforgeOrder order in orders)
            {
                originals.TryGetValue(order.ItemObjectId, out DbInventoryItem original);
                result.Add(new KeepReforgeOrderDto(order, player, keep, original));
            }
            return result;
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/crafter-orders", "Get keep reforge orders ready for a realm crafter")]
    public class KeepReforgeCrafterOrdersRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            string btToken = c.Request.Headers["BT"];
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player found" });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            AbstractGameKeep currentKeep = KeepReforgeService.GetNearbyFriendlyKeep(player);

            List<DbKeepReforgeOrder> orders = GameServer.Database
                .SelectObjects<DbKeepReforgeOrder>(
                    DB.Column(nameof(DbKeepReforgeOrder.Status)).IsEqualTo((int)KeepReforgeOrderStatus.ReadyForCrafter)
                    .And(DB.Column(nameof(DbKeepReforgeOrder.Realm)).IsEqualTo((int)player.Realm)))
                .Where(order => !dto.requiredCraftSkill.HasValue || order.RequiredCraftSkill == dto.requiredCraftSkill.Value)
                .OrderByDescending(order => order.CreatedAt)
                .Take(80)
                .ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                crafterBountyReward = KeepReforgeService.CrafterBountyReward,
                crafterSkillReward = KeepReforgeService.CrafterSkillReward,
                orders = KeepReforgeOrderDto.CreateMany(orders, player, currentKeep),
            });
        }
    }

    [APIRoute(APIMethod.GET, "/keep-reforge/state", "Get keep reforge state")]
    public class KeepReforgeStateRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            string btToken = c.Request.Headers["BT"];
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player found" });
                return;
            }

            AbstractGameKeep keep = KeepReforgeService.GetNearbyFriendlyKeep(player);
            List<DbInventoryItem> items = KeepReforgeService.GetEligibleInventoryItems(player).ToList();
            List<DbKeepReforgeOrder> orders = KeepReforgeService.GetVisibleOrders(player);
            var carriedResources = KeepReforgeService.GetCarriedResourceCounts(player);
            var resourceTask = KeepReforgeService.RefreshResourceTaskProgress(player);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                keep = keep == null ? null : new
                {
                    keepId = keep.KeepID,
                    name = keep.Name,
                    realm = (int)keep.Realm,
                    isExposed = ExposedKeepService.Instance.IsExposed(keep, player.Realm),
                    reforgeIntel = KeepReforgeService.GetIntelForKeep(keep),
                    storedResources = new
                    {
                        albion = FrontierResourceStore.GetKeepRealmCount(keep, eRealm.Albion),
                        midgard = FrontierResourceStore.GetKeepRealmCount(keep, eRealm.Midgard),
                        hibernia = FrontierResourceStore.GetKeepRealmCount(keep, eRealm.Hibernia),
                    },
                    canUseStorage = FrontierResourceStore.CanUseForReforge(player, keep),
                },
                maxLines = KeepReforgeService.MaxLines,
                reforgeHours = KeepReforgeService.ActiveReforgeHours,
                inactiveReforgeHours = KeepReforgeService.InactiveReforgeHours,
                currentReforgeHours = keep == null ? KeepReforgeService.ActiveReforgeHours : KeepReforgeService.GetReforgeDurationHours(keep: keep, crafter: player),
                initiationSeconds = KeepReforgeService.InitiationSeconds,
                frontierResourceCarryCap = KeepReforgeService.GetFrontierResourceCarryCap(player),
                crafterBountyReward = KeepReforgeService.CrafterBountyReward,
                crafterSkillReward = KeepReforgeService.CrafterSkillReward,
                carriedResources,
                resourceTask,
                items = items.Select(item => new AppInventoryItem(item)).ToList(),
                orders = KeepReforgeOrderDto.CreateMany(orders, player, keep),
                extractionCrafter = KeepReforgeAppearanceService.HasBonus(player),
                appearanceResourceCost = KeepReforgeAppearanceService.ApplicationResourceCost,
                repertoire = KeepReforgeAppearanceService.GetRepertoire(player, keep),
                depositablePatterns = KeepReforgeAppearanceService.GetDepositablePatterns(player),
            });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/preview", "Preview keep reforge stats")]
    public class KeepReforgePreviewRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new KeepReforgeValidationResult { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            KeepReforgeValidationResult result;
            if (!string.IsNullOrWhiteSpace(dto?.orderId))
            {
                result = KeepReforgeService.ValidateCompletedOrderStats(player, dto.orderId, dto.stats);
            }
            else
            {
                DbInventoryItem item = player?.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    .FirstOrDefault(inventoryItem => inventoryItem?.ObjectId == dto?.itemId);
                result = KeepReforgeService.ValidateStats(item, dto?.stats);
            }

            await c.Response.WriteAsJsonAsync(result);
        }

        internal static async Task<KeepReforgeRequestDto> ReadDto(HttpContext c)
        {
            using StreamReader reader = new(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            return string.IsNullOrWhiteSpace(body)
                ? new KeepReforgeRequestDto()
                : JsonConvert.DeserializeObject<KeepReforgeRequestDto>(body);
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/create", "Create keep reforge order")]
    public class KeepReforgeCreateRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player found" });
                return;
            }

            DbKeepReforgeOrder order = KeepReforgeService.CreateOrder(player, dto.itemId, dto.stats, out string error);
            if (order == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error });
                return;
            }

            await c.Response.WriteAsJsonAsync(new { success = true, orderId = order.OrderId });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/deposit", "Deposit keep reforge materials")]
    public class KeepReforgeDepositRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeService.DepositMaterials(player, dto.orderId, out string error, dto.resources, dto.timerVersion);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/deposit-storage", "Fill keep reforge resources from keep storage")]
    public class KeepReforgeDepositStorageRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeService.DepositKeepStorage(player, dto.orderId, out string error);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/update", "Update keep reforge stats")]
    public class KeepReforgeUpdateRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeService.UpdateStats(player, dto.orderId, dto.stats, out string error);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/start", "Start keep reforge craft")]
    public class KeepReforgeStartRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeService.StartCraft(player, dto.orderId, out string error);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/claim", "Claim keep reforge item")]
    public class KeepReforgeClaimRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeService.Claim(player, dto.orderId, dto.stats, out string error);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/cancel", "Cancel keep reforge order")]
    public class KeepReforgeCancelRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeService.Cancel(player, dto.orderId, out string error);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/appearance-request", "Set the skin and glow an owner wants on a keep reforge")]
    public class KeepReforgeAppearanceRequestRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeAppearanceService.SetRequest(player, dto.orderId, dto.wantsSkin, dto.wantsGlow, dto.applierName, out string error);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/appearance-options", "List the skins and glows a player may apply to a keep reforge")]
    public class KeepReforgeAppearanceOptionsRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            await c.Response.WriteAsJsonAsync(KeepReforgeAppearanceService.GetOptions(player, dto.orderId));
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/apply-appearance", "Apply a skin or glow from the keep repertoire to a keep reforge")]
    public class KeepReforgeApplyAppearanceRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            bool success = KeepReforgeAppearanceService.TryApply(player, dto.orderId, dto.depositId, dto.effectId, out string error);
            await c.Response.WriteAsJsonAsync(new { success, error });
        }
    }

    [APIRoute(APIMethod.POST, "/keep-reforge/deposit-pattern", "Deposit a skin or glow pattern into the keep repertoire")]
    public class KeepReforgeDepositPatternRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!KeepReforgeService.IsEnabled)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Keep reforging is not enabled." });
                return;
            }

            KeepReforgeRequestDto dto = await KeepReforgePreviewRoute.ReadDto(c);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(c.Request.Headers["BT"]);
            DbInventoryItem item = KeepReforgeAppearanceService.FindBackpackPattern(player, dto.itemId);
            if (item == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "The pattern must be in your backpack." });
                return;
            }

            bool success = KeepReforgeAppearanceService.TryDeposit(player, KeepReforgeService.GetNearbyFriendlyKeep(player), item, out string message);
            await c.Response.WriteAsJsonAsync(new { success, error = success ? null : message, message });
        }
    }
}
