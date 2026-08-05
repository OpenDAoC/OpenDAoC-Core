using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/switch-weapon-slot", "Switch the player's active weapon slot without moving any items")]
    public class SwitchWeaponSlot : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            SwitchWeaponSlotDto dto = JsonConvert.DeserializeObject<SwitchWeaponSlotDto>(body);

            if (dto == null || !TryParseSlot(dto.slot, out eActiveWeaponSlot requestedSlot))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "slot must be one of: standard, twohand, ranged"
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, requestedSlot, completionSource) = state;

                try
                {
                    if (!player.IsAlive)
                    {
                        completionSource.SetResult(BuildResult(player, success: false, changed: false, error: "you can't do that while dead"));
                        return;
                    }

                    if (player.ActiveWeaponSlot == requestedSlot)
                    {
                        completionSource.SetResult(BuildResult(player, success: true, changed: false, error: null));
                        return;
                    }

                    // The client's own swap ignores a slot it has no weapon for, so refuse rather than leave the
                    // player holding nothing.
                    if (!HasWeaponForSlot(player, requestedSlot))
                    {
                        completionSource.SetResult(BuildResult(player, success: false, changed: false, error: "no weapon in that slot"));
                        return;
                    }

                    // Handles stopping the current attack, cancelling casts and instrument pulses, the equip/unequip
                    // bonus swap, and the client inventory refresh.
                    player.SwitchWeapon(requestedSlot);

                    completionSource.SetResult(BuildResult(player, success: true, changed: true, error: null));
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, requestedSlot, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        private static object BuildResult(GamePlayer player, bool success, bool changed, string error)
        {
            return new
            {
                success,
                changed,
                error,
                activeWeaponSlot = (byte) player.ActiveWeaponSlot,
                activeWeaponSlotName = GetSlotName(player.ActiveWeaponSlot)
            };
        }

        private static bool HasWeaponForSlot(GamePlayer player, eActiveWeaponSlot slot)
        {
            switch (slot)
            {
                // A left hand weapon alone is still a valid standard set (SwitchWeapon empties the unused hand).
                case eActiveWeaponSlot.Standard:
                    return player.Inventory.GetItem(eInventorySlot.RightHandWeapon) != null
                        || player.Inventory.GetItem(eInventorySlot.LeftHandWeapon) != null;
                case eActiveWeaponSlot.TwoHanded:
                    return player.Inventory.GetItem(eInventorySlot.TwoHandWeapon) != null;
                case eActiveWeaponSlot.Distance:
                    return player.Inventory.GetItem(eInventorySlot.DistanceWeapon) != null;
                default:
                    return false;
            }
        }

        private static bool TryParseSlot(string slot, out eActiveWeaponSlot parsed)
        {
            parsed = eActiveWeaponSlot.Standard;

            if (string.IsNullOrEmpty(slot))
                return false;

            switch (slot.Trim().ToLowerInvariant())
            {
                case "0":
                case "standard":
                case "melee":
                case "righthand":
                case "lefthand":
                    parsed = eActiveWeaponSlot.Standard;
                    return true;
                case "1":
                case "twohand":
                case "twohanded":
                    parsed = eActiveWeaponSlot.TwoHanded;
                    return true;
                case "2":
                case "ranged":
                case "distance":
                    parsed = eActiveWeaponSlot.Distance;
                    return true;
                default:
                    return false;
            }
        }

        private static string GetSlotName(eActiveWeaponSlot slot)
        {
            switch (slot)
            {
                case eActiveWeaponSlot.TwoHanded:
                    return "twohand";
                case eActiveWeaponSlot.Distance:
                    return "ranged";
                default:
                    return "standard";
            }
        }
    }

    public class SwitchWeaponSlotDto
    {
        // "standard" | "twohand" | "ranged" (also accepts righthand/lefthand/melee/twohanded/distance, or 0/1/2).
        public string slot
        {
            get;
            set;
        }
    }
}
