using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/sort-inventory", "Compact backpack items into the lowest free slots")]
    public class SortInventory : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, completionSource) = state;

                try
                {
                    List<object> merges = new();
                    List<object> moves = new();

                    lock (player.Inventory.Lock)
                    {
                        // One flush for the whole sort instead of one per move.
                        player.Inventory.BeginChanges();

                        try
                        {
                            // Merge first: every stack that disappears into another one is a slot the
                            // compaction below no longer has to fill.
                            MergePartialStacks(player, merges);

                            // Walk an empty-slot cursor up from the first backpack slot and an item cursor
                            // down from the last one. Every item above a gap has to move exactly once, so
                            // pairing them this way is the minimum number of moves that closes all gaps.
                            eInventorySlot emptySlot = eInventorySlot.FirstBackpack;
                            eInventorySlot itemSlot = eInventorySlot.LastBackpack;

                            while (emptySlot < itemSlot)
                            {
                                if (player.Inventory.GetItem(emptySlot) != null)
                                {
                                    emptySlot++;
                                    continue;
                                }

                                DbInventoryItem item = player.Inventory.GetItem(itemSlot);

                                // Locked items stay where the player put them.
                                if (item == null || item.IsLocked)
                                {
                                    itemSlot--;
                                    continue;
                                }

                                if (!player.Inventory.MoveItem(fromSlot: itemSlot, toSlot: emptySlot, itemCount: item.Count))
                                {
                                    // A slot the inventory refuses to empty would otherwise spin the cursor
                                    // forever, so skip past it.
                                    itemSlot--;
                                    continue;
                                }

                                moves.Add(new
                                {
                                    from = (int) itemSlot,
                                    to = (int) emptySlot
                                });

                                emptySlot++;
                                itemSlot--;
                            }
                        }
                        finally
                        {
                            player.Inventory.CommitChanges();
                        }
                    }

                    completionSource.SetResult(new
                    {
                        success = true,
                        merges,
                        moves
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        // Pours every partially filled backpack stack into the lowest partial stack of the same item,
        // which is what the inventory does when one stack is dropped onto another. Only one open stack
        // per item name can survive, so tracking that one slot is enough to keep this a single pass.
        internal static void MergePartialStacks(GamePlayer player, ICollection<object> merges)
        {
            Dictionary<string, eInventorySlot> openStacks = new();

            for (eInventorySlot slot = eInventorySlot.FirstBackpack; slot <= eInventorySlot.LastBackpack; slot++)
            {
                DbInventoryItem item = player.Inventory.GetItem(slot);

                // Locked items keep their exact stack, so they neither absorb nor feed other stacks.
                if (item == null || item.IsLocked || !item.IsStackable || item.Count >= item.MaxCount)
                    continue;

                if (!openStacks.TryGetValue(item.Name, out eInventorySlot targetSlot))
                {
                    openStacks[item.Name] = slot;
                    continue;
                }

                if (!player.Inventory.MoveItem(fromSlot: slot, toSlot: targetSlot, itemCount: 0))
                    continue;

                merges.Add(new
                {
                    from = (int) slot,
                    to = (int) targetSlot
                });

                // The source is emptied unless it overfilled the target, in which case the leftover
                // becomes the open stack the following slots pour into. Once no partial stack is left
                // the name is dropped, so a topped up stack is never picked as a target again.
                DbInventoryItem leftover = player.Inventory.GetItem(slot);

                if (leftover != null && leftover.Count < leftover.MaxCount)
                    openStacks[item.Name] = slot;
                else
                {
                    DbInventoryItem target = player.Inventory.GetItem(targetSlot);

                    if (target == null || target.Count >= target.MaxCount)
                        openStacks.Remove(item.Name);
                }
            }
        }
    }
}
