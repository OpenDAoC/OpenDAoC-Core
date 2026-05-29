using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/inventory/equipped", "Get player's currently equipped items")]
    public class GetEquippedItems : InGameRouteHandler
    {
        private static readonly HashSet<eInventorySlot> IncludedSlots = new HashSet<eInventorySlot>
        {
            eInventorySlot.HeadArmor,
            eInventorySlot.TorsoArmor,
            eInventorySlot.ArmsArmor,
            eInventorySlot.HandsArmor,
            eInventorySlot.LegsArmor,
            eInventorySlot.FeetArmor,
            eInventorySlot.Neck,
            eInventorySlot.Cloak,
            eInventorySlot.Jewelry,
            eInventorySlot.Waist,
            eInventorySlot.LeftRing,
            eInventorySlot.RightRing,
            eInventorySlot.LeftBracer,
            eInventorySlot.RightBracer,
            eInventorySlot.RightHandWeapon,
            eInventorySlot.LeftHandWeapon,
            eInventorySlot.TwoHandWeapon,
            eInventorySlot.DistanceWeapon
        };

        private const int MaxIncludedSlotCount = 18;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            BTPlayer player = Player;
            if (player == null)
            {
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, player, taskCompletionSource) = state;
                try
                {
                    Dictionary<int, AppInventoryItem> equippedBySlot = new Dictionary<int, AppInventoryItem>(MaxIncludedSlotCount);

                    foreach (DbInventoryItem item in player.Inventory.EquippedItems)
                    {
                        eInventorySlot slot = (eInventorySlot)item.SlotPosition;
                        if (!IncludedSlots.Contains(slot))
                        {
                            continue;
                        }

                        AppInventoryItem appItem = new AppInventoryItem(item);
                        appItem.slot = item.SlotPosition;
                        equippedBySlot[item.SlotPosition] = appItem;
                    }

                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        equippedBySlot
                    });
                }
                catch
                {
                    if (!context.Response.HasStarted)
                    {
                        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "Failed to load equipped items"
                        });
                    }

                    throw;
                }
                finally
                {
                    taskCompletionSource.SetResult();
                }
            }, (context: c, player, taskCompletionSource));

            await taskCompletionSource.Task;
        }
    }
}
