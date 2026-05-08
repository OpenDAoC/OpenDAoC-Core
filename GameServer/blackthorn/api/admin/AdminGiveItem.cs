using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/admin/give-item", "Give an item to the logged-in GM player")]
    public class AdminGiveItem : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            AdminGiveItemDto dto = JsonConvert.DeserializeObject<AdminGiveItemDto>(body);

            if (dto == null || string.IsNullOrWhiteSpace(dto.id_nb))
            {
                c.Response.StatusCode = 400;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "id_nb is required" });
                return;
            }

            DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(dto.id_nb);
            if (item == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Item not found" });
                return;
            }
            if (Player.Client.Account.PrivLevel < (uint)ePrivLevel.GM)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Insufficient privileges" });
                return;
            }

            GameInventoryItem inventoryItem = new GameInventoryItem(item);
            Player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, inventoryItem);

            await c.Response.WriteAsJsonAsync(new { success = true });
        }
    }

    class AdminGiveItemDto
    {
        public string id_nb { get; set; }
    }
}
