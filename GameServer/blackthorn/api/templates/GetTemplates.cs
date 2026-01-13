using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/templates/get", "Get player gear templates", runOnGameLoop: true)]
    public class GetTemplates : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            base.HandleRequest(c, taskCompletionSource);
            
            if (Player == null) return;

             GameLoopService.Instance.Post(static async state =>
            {
                 var (context, player, taskCompletionSource) = state;
                
                 try 
                 {
                     var templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("AccountName").IsEqualTo(player.Client.Account.Name));
                     
                     var result = new List<object>();
                     foreach(var t in templates)
                     {
                         var loadedItems = new Dictionary<string, object>();
                         
                         try {
                             // Deserialize stored data - can be either string (id_nb) or object (crafted item)
                             var savedItems = JsonConvert.DeserializeObject<Dictionary<int, JToken>>(t.TemplateData);
                             
                             if (savedItems != null)
                             {
                                 foreach(var kvp in savedItems)
                                 {
                                     int slot = kvp.Key;
                                     var itemData = kvp.Value;
                                     
                                     // Check if it's a string (database item id_nb) or object (crafted item)
                                     if (itemData.Type == JTokenType.String)
                                     {
                                         // Regular database item
                                         string id_nb = itemData.ToString();
                                         var template = GameServer.Database.FindObjectByKey<DbItemTemplate>(id_nb);
                                         if(template != null)
                                         {
                                             var appItem = new AppInventoryItem(template);
                                             appItem.slot = slot;
                                             loadedItems[slot.ToString()] = appItem;
                                         }
                                     }
                                     else if (itemData.Type == JTokenType.Object)
                                     {
                                         // Crafted item - return the full stored data
                                         var craftedItem = itemData.ToObject<JObject>();
                                         if (craftedItem != null && craftedItem["isCrafted"]?.Value<bool>() == true)
                                         {
                                             loadedItems[slot.ToString()] = new {
                                                 id_nb = craftedItem["id_nb"]?.ToString() ?? $"crafted_{DateTime.Now.Ticks}",
                                                 objectId = craftedItem["id_nb"]?.ToString() ?? $"crafted_{DateTime.Now.Ticks}",
                                                 name = craftedItem["name"]?.ToString() ?? "Crafted Item",
                                                 slot = slot,
                                                 model = 0,
                                                 level = craftedItem["level"]?.Value<int>() ?? 51,
                                                 quality = craftedItem["quality"]?.Value<int>() ?? 100,
                                                 bonus1 = craftedItem["bonus1"]?.Value<int>() ?? 0,
                                                 bonus1Type = craftedItem["bonus1Type"]?.Value<int>() ?? 0,
                                                 bonus2 = craftedItem["bonus2"]?.Value<int>() ?? 0,
                                                 bonus2Type = craftedItem["bonus2Type"]?.Value<int>() ?? 0,
                                                 bonus3 = craftedItem["bonus3"]?.Value<int>() ?? 0,
                                                 bonus3Type = craftedItem["bonus3Type"]?.Value<int>() ?? 0,
                                                 bonus4 = craftedItem["bonus4"]?.Value<int>() ?? 0,
                                                 bonus4Type = craftedItem["bonus4Type"]?.Value<int>() ?? 0,
                                                 bonus5 = craftedItem["bonus5"]?.Value<int>() ?? 0,
                                                 bonus5Type = craftedItem["bonus5Type"]?.Value<int>() ?? 0,
                                                 bonus6 = craftedItem["bonus6"]?.Value<int>() ?? 0,
                                                 bonus6Type = craftedItem["bonus6Type"]?.Value<int>() ?? 0,
                                                 bonus7 = craftedItem["bonus7"]?.Value<int>() ?? 0,
                                                 bonus7Type = craftedItem["bonus7Type"]?.Value<int>() ?? 0,
                                                 bonus8 = craftedItem["bonus8"]?.Value<int>() ?? 0,
                                                 bonus8Type = craftedItem["bonus8Type"]?.Value<int>() ?? 0,
                                                 bonus9 = craftedItem["bonus9"]?.Value<int>() ?? 0,
                                                 bonus9Type = craftedItem["bonus9Type"]?.Value<int>() ?? 0,
                                                 bonus10 = craftedItem["bonus10"]?.Value<int>() ?? 0,
                                                 bonus10Type = craftedItem["bonus10Type"]?.Value<int>() ?? 0,
                                                 isCrafted = true,
                                                 craftedBy = "Template Builder"
                                             };
                                         }
                                     }
                                 }
                             }
                         } catch (Exception) {
                             // In case of error (e.g. old data format), we might skip or handle gracefully
                             // For now, we return empty/partial items
                         }

                         result.Add(new {
                             id = t.ObjectId,
                             name = t.Name,
                             classId = t.ClassID,
                             items = loadedItems
                         });
                     }

                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        templates = result
                    });
                 }
                 catch (Exception ex)
                 {
                     await context.Response.WriteAsJsonAsync(new { success = false, error = ex.Message });
                 }
                 finally
                 {
                    taskCompletionSource.SetResult();
                 }

            }, (context: c, Player, taskCompletionSource));
            
            await taskCompletionSource.Task;
        }
    }
}
