using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/loot-chest/take", "Take one item from an opened loot chest")]
    public class TakeLootChestItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player is not BTPlayer player)
            {
                return;
            }

            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                TakeLootChestItemDto dto = JsonConvert.DeserializeObject<TakeLootChestItemDto>(body);

                if (dto == null || string.IsNullOrWhiteSpace(dto.chestId) || string.IsNullOrWhiteSpace(dto.itemId))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid loot chest request" });
                    return;
                }

                LootChest chest = LootChest.FindChestForPlayer(player, dto.chestId, 5000);
                if (chest == null)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Chest not found" });
                    return;
                }

                if (!chest.TryTakeLoot(player, dto.itemId, out string error))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error });
                    return;
                }

                await c.Response.WriteAsJsonAsync(new { success = true });
            }
            catch (System.Exception ex)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = $"Could not take loot: {ex.Message}" });
            }
        }
    }

    internal class TakeLootChestItemDto
    {
        public string chestId { get; set; }
        public string itemId { get; set; }
    }
}
