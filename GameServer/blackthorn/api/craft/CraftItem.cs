using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Commands;
using DOL.GS.GameEvents;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    //as of 16th no v2025, this is deprecated, we should move everything to the queue system (I think)
    [APIRoute(APIMethod.POST, "/craft-item", "craft")]
    public class CraftItem : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
             
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            CraftItemDto dto = JsonConvert.DeserializeObject<CraftItemDto>(body);

            //log.Info($"API CreateMacroDto CraftItem");
            if (dto.count <= 0 || (dto.id == 0 && string.IsNullOrEmpty(dto.id_nb)))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }
            player.TempProperties.SetProperty(CraftAction.CRAFT_QUEUE_LENGTH_PROPERTY, dto.count);
            player.TempProperties.SetProperty(CraftAction.CRAFT_QUEUE_REMAINING_PROPERTY, dto.count);


            ushort itemToCraftId = 0;
            if (!string.IsNullOrEmpty(dto.id_nb) && dto.crafting_skill_type != null && dto.crafting_skill_type != 0) {
                DbCraftedItem craftItem = GameServer.Database.SelectObject<DbCraftedItem>(DB.Column("Id_Nb").IsEqualTo(dto.id_nb).And(DB.Column("CraftingSkillType").IsEqualTo(dto.crafting_skill_type)));
                if (craftItem == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no player found"
                    });
                    return;
                }
                //player.CraftItem(ushort.Parse(craftItem.CraftedItemID));
                itemToCraftId = ushort.Parse(craftItem.CraftedItemID);
            }
             else if (!string.IsNullOrEmpty(dto.id_nb)) {
                DbCraftedItem craftItem = GameServer.Database.SelectObject<DbCraftedItem>(DB.Column("Id_Nb").IsEqualTo(dto.id_nb));
                if (craftItem == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no player found"
                    });
                    return;
                }
                itemToCraftId = ushort.Parse(craftItem.CraftedItemID);
            }
            else {
                itemToCraftId = (ushort)dto.id;
            }

            if (itemToCraftId > 0)
            {

                var responseCompletionSource = new TaskCompletionSource<object>();
                GameLoopService.Instance.Post(static state =>
                {
                    var (player, responseCompletionSource, itemToCraftId) = state;
                    player.CraftItem(itemToCraftId);
                    responseCompletionSource.SetResult(new
                    {
                        success = true,
                        crafting = player.craftComponent.CraftState
                    });
                }, (player, responseCompletionSource, itemToCraftId));

                await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
                taskCompletionSource.SetResult();

            } else {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    crafting = player.craftComponent.CraftState
                });
                taskCompletionSource.SetResult();
            }
            await taskCompletionSource.Task;
        }
    }
    public class CraftItemDto
    {
        public string id_nb
        {
            get;
            set;
        }
        public int id
        {
            get;
            set;
        }
        public int count
        {
            get;
            set;
        }
        public int crafting_skill_type
        {
            get;
            set;
        }
    }
}
