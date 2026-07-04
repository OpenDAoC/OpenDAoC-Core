using System;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/equip-item", "Equip an inventory item")]
    public class EquipItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            EquipItemDto dto = JsonConvert.DeserializeObject<EquipItemDto>(body);

            if (dto == null || string.IsNullOrEmpty(dto.objectId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, objectId, completionSource) = state;

                try
                {
                    DbInventoryItem item = null;

                    foreach (DbInventoryItem backpackItem in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        if (backpackItem.OwnerID == player.InternalID && backpackItem.ObjectId == objectId)
                        {
                            item = backpackItem;
                            break;
                        }
                    }

                    if (item == null)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "item not found"
                        });
                        return;
                    }

                    eInventorySlot fromSlot = (eInventorySlot)item.SlotPosition;
                    eInventorySlot toSlot = ResolveEquipSlot(player, item);

                    // Shared with the move-item packet handler so equipping behaves identically (e.g. left hand weapon correction).
                    bool equipped = PlayerMoveItemRequestHandler.EquipItem(player, fromSlot, toSlot, item.Count);

                    completionSource.SetResult(new
                    {
                        success = equipped
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, objectId: dto.objectId, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        // The item's Item_Type maps directly to its equipment slot. Rings and bracers can occupy either
        // of two slots, so prefer an empty one to avoid replacing an already-equipped item.
        private static eInventorySlot ResolveEquipSlot(GamePlayer player, DbInventoryItem item)
        {
            eInventorySlot primary = (eInventorySlot)item.Item_Type;

            if (primary is eInventorySlot.LeftRing or eInventorySlot.RightRing)
                return FirstFreeSlot(player, eInventorySlot.LeftRing, eInventorySlot.RightRing, primary);

            if (primary is eInventorySlot.LeftBracer or eInventorySlot.RightBracer)
                return FirstFreeSlot(player, eInventorySlot.LeftBracer, eInventorySlot.RightBracer, primary);

            return primary;
        }

        private static eInventorySlot FirstFreeSlot(GamePlayer player, eInventorySlot first, eInventorySlot second, eInventorySlot fallback)
        {
            if (player.Inventory.GetItem(first) == null)
                return first;

            if (player.Inventory.GetItem(second) == null)
                return second;

            return fallback;
        }
    }

    public class EquipItemDto
    {
        public string objectId
        {
            get;
            set;
        }
    }
}
