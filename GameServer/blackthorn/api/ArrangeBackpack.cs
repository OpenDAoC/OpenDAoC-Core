using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>
    /// The Character window's backpack buttons. "stack" pours partial stacks together and leaves every
    /// other item where it is; "type" also orders the unlocked items by kind (weapons, armour by slot,
    /// jewellery, then everything else) and name. Locked items and their slots are never touched.
    /// Items only ever move into an empty slot, so no move can combine (dye, poison) or swap by accident.
    /// </summary>
    [APIRoute(APIMethod.POST, "/arrange-backpack", "Stack or sort the backpack by item type")]
    public class ArrangeBackpack : InGameRouteHandler
    {
        private sealed class ArrangeRequest
        {
            public string mode { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            ArrangeRequest request = null;
            try { request = JsonConvert.DeserializeObject<ArrangeRequest>(body); } catch { }
            bool byType = !string.Equals(request?.mode, "stack", StringComparison.OrdinalIgnoreCase);

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, byType, completionSource) = state;

                try
                {
                    List<object> merges = new();
                    int moved = 0;
                    string error = null;

                    lock (player.Inventory.Lock)
                    {
                        player.Inventory.BeginChanges();

                        try
                        {
                            SortInventory.MergePartialStacks(player, merges);

                            if (byType)
                                moved = SortByType(player, out error);
                        }
                        finally
                        {
                            player.Inventory.CommitChanges();
                        }
                    }

                    completionSource.SetResult(new { success = error == null, error, merged = merges.Count, moved });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, byType, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        private static int KindOrder(DbInventoryItem item)
        {
            eObjectType type = (eObjectType) item.Object_Type;
            if (GlobalConstants.IsWeapon(item.Object_Type) || type == eObjectType.Shield)
                return 0;
            if (GlobalConstants.IsArmor(item.Object_Type))
                return 1;
            if (type == eObjectType.Magical && item.Item_Type >= (int) eInventorySlot.MinEquipable && item.Item_Type <= (int) eInventorySlot.MaxEquipable)
                return 2;
            if (item.IsStackable)
                return 4;
            return 3;
        }

        private static int SlotOrder(DbInventoryItem item) => item.Item_Type switch
        {
            (int) eInventorySlot.HeadArmor => 0,
            (int) eInventorySlot.TorsoArmor => 1,
            (int) eInventorySlot.ArmsArmor => 2,
            (int) eInventorySlot.HandsArmor => 3,
            (int) eInventorySlot.LegsArmor => 4,
            (int) eInventorySlot.FeetArmor => 5,
            _ => 6 + item.Item_Type,
        };

        private static int SortByType(GamePlayer player, out string error)
        {
            error = null;
            var free = new List<eInventorySlot>();
            var items = new List<DbInventoryItem>();

            for (eInventorySlot slot = eInventorySlot.FirstBackpack; slot <= eInventorySlot.LastBackpack; slot++)
            {
                DbInventoryItem item = player.Inventory.GetItem(slot);
                if (item != null && item.IsLocked)
                    continue;
                free.Add(slot);
                if (item != null)
                    items.Add(item);
            }

            List<DbInventoryItem> order = items
                .OrderBy(KindOrder)
                .ThenBy(SlotOrder)
                .ThenBy(i => i.Object_Type)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(i => i.Count)
                .ToList();

            if (order.Count == 0)
                return 0;

            // Moving only into empty slots needs one empty unlocked slot to start the chain.
            if (order.Count == free.Count && !order.Select((item, i) => item.SlotPosition == (int) free[i]).All(x => x))
            {
                error = "Sorting needs one empty, unlocked backpack slot.";
                return 0;
            }

            int moved = 0;
            for (int i = 0; i < order.Count; i++)
            {
                eInventorySlot target = free[i];
                DbInventoryItem wanted = order[i];
                if (wanted.SlotPosition == (int) target)
                    continue;

                DbInventoryItem occupant = player.Inventory.GetItem(target);
                if (occupant != null)
                {
                    // Park the occupant in the last empty unlocked slot; it gets its own place later.
                    eInventorySlot parking = eInventorySlot.Invalid;
                    for (int j = free.Count - 1; j > i; j--)
                    {
                        if (player.Inventory.GetItem(free[j]) == null)
                        {
                            parking = free[j];
                            break;
                        }
                    }

                    if (parking == eInventorySlot.Invalid || !player.Inventory.MoveItem(target, parking, occupant.Count))
                    {
                        error = "Could not finish sorting; some items were left in place.";
                        return moved;
                    }
                    moved++;
                }

                if (!player.Inventory.MoveItem((eInventorySlot) wanted.SlotPosition, target, wanted.Count))
                {
                    error = "Could not finish sorting; some items were left in place.";
                    return moved;
                }
                moved++;
            }

            return moved;
        }
    }
}
