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
        public List<KeepReforgeStatLine> stats { get; set; } = new();
    }

    public sealed class KeepReforgeOrderDto
    {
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
        public List<KeepReforgeStatLine> stats { get; set; } = new();

        public KeepReforgeOrderDto(DbKeepReforgeOrder order, BTPlayer player, AbstractGameKeep currentKeep)
        {
            orderId = order.OrderId;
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
            requiredMaterialId = order.RequiredMaterialId;
            requiredMaterialName = order.RequiredMaterialName;
            materialsRequired = order.MaterialsRequired;
            materialsDeposited = order.MaterialsDeposited;
            status = order.Status;
            statusName = ((KeepReforgeOrderStatus)order.Status).ToString();
            crafterName = order.CrafterName;
            crafterSignature = KeepReforgeService.BuildCrafterSignature(order);
            secondsRemaining = order.CompletesAt > System.DateTime.UtcNow && order.Status == (int)KeepReforgeOrderStatus.InProgress
                ? (int)(order.CompletesAt - System.DateTime.UtcNow).TotalSeconds
                : 0;
            isMine = order.OwnerPlayerId == player.ObjectId;
            canDeposit = currentKeep?.KeepID == order.KeepId && order.Realm == (int)player.Realm
                && order.Status is (int)KeepReforgeOrderStatus.AwaitingMaterials or (int)KeepReforgeOrderStatus.ReadyForCrafter
                && order.MaterialsDeposited < order.MaterialsRequired;
            canStart = currentKeep?.KeepID == order.KeepId && order.Realm == (int)player.Realm
                && order.Status == (int)KeepReforgeOrderStatus.ReadyForCrafter;
            canClaim = isMine && order.Status == (int)KeepReforgeOrderStatus.Complete;
            canCancel = isMine && order.Status is (int)KeepReforgeOrderStatus.AwaitingMaterials or (int)KeepReforgeOrderStatus.ReadyForCrafter;
            stats = string.IsNullOrWhiteSpace(order.RequestedStatsJson)
                ? new List<KeepReforgeStatLine>()
                : JsonConvert.DeserializeObject<List<KeepReforgeStatLine>>(order.RequestedStatsJson) ?? new List<KeepReforgeStatLine>();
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

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                keep = keep == null ? null : new { keepId = keep.KeepID, name = keep.Name, realm = (int)keep.Realm, reforgeIntel = KeepReforgeService.GetIntelForKeep(keep) },
                maxLines = KeepReforgeService.MaxLines,
                reforgeHours = KeepReforgeService.ReforgeHours,
                crafterBountyReward = KeepReforgeService.CrafterBountyReward,
                items = items.Select(item => new AppInventoryItem(item)).ToList(),
                orders = orders.Select(order => new KeepReforgeOrderDto(order, player, keep)).ToList(),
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
            DbInventoryItem item = player?.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .FirstOrDefault(inventoryItem => inventoryItem?.ObjectId == dto?.itemId);

            KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(item, dto?.stats);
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
            bool success = KeepReforgeService.DepositMaterials(player, dto.orderId, out string error);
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
            bool success = KeepReforgeService.Claim(player, dto.orderId, out string error);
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
}
