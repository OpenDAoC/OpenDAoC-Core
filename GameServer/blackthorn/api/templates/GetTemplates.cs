using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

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
                     var templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("CharacterID").IsEqualTo(player.InternalID));
                     
                     var result = new List<object>();
                     foreach(var t in templates)
                     {
                         var loadedItems = new Dictionary<string, AppInventoryItem>();
                         
                         try {
                             // Deserialize stored data: Slot -> ID
                             var savedItems = JsonConvert.DeserializeObject<Dictionary<int, string>>(t.TemplateData);
                             
                             if (savedItems != null)
                             {
                                 foreach(var kvp in savedItems)
                                 {
                                     int slot = kvp.Key;
                                     string id_nb = kvp.Value;
                                     
                                     var template = GameServer.Database.FindObjectByKey<DbItemTemplate>(id_nb);
                                     if(template != null)
                                     {
                                         var appItem = new AppInventoryItem(template);
                                         appItem.slot = slot;
                                         loadedItems[slot.ToString()] = appItem;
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
