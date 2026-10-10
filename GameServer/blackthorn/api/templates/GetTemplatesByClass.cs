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
    [APIRoute(APIMethod.POST, "/templates/get-by-class", "Get all templates for a specific class")]
    public class GetTemplatesByClass : TemplateRouteHandler
    {
        public class GetTemplatesByClassRequest
        {
            public int ClassId { get; set; }
            public string AccountName { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            
            using var reader = new StreamReader(c.Request.Body);
            string text = await reader.ReadToEndAsync();
            var request = JsonConvert.DeserializeObject<GetTemplatesByClassRequest>(text);
            string accountName = ResolveRequestedAccountName(request?.AccountName);
            if (!await EnsureResolvedAccountName(c, accountName))
                return;

                
            try 
            {
                var templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("ClassID").IsEqualTo(request.ClassId));
                    
                var result = new List<object>();
                foreach(var t in templates)
                {
                    bool isOwner = string.Equals(t.AccountName, accountName, StringComparison.OrdinalIgnoreCase);
                    if (!t.IsPublic && !isOwner)
                        continue;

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
                                    var appItem = LoadDatabaseItem(id_nb: itemData.ToString(), slot: slot);
                                    if (appItem != null)
                                        loadedItems[slot.ToString()] = appItem;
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
                                            model = craftedItem["model"]?.Value<int>() ?? 0,
                                            level = craftedItem["level"]?.Value<int>() ?? 51,
                                            quality = craftedItem["quality"]?.Value<int>() ?? 100,
                                            object_type = craftedItem["object_type"]?.Value<int>() ?? 0,
                                            item_type = craftedItem["item_type"]?.Value<int>() ?? 0,
                                            dps_af = craftedItem["dps_af"]?.Value<int>() ?? 0,
                                            spd_abs = craftedItem["spd_abs"]?.Value<int>() ?? 0,
                                            hand = craftedItem["hand"]?.Value<int>() ?? 0,
                                            conditionPercent = craftedItem["conditionPercent"]?.Value<int>() ?? 100,
                                            isTradable = craftedItem["isTradable"]?.Value<bool>() ?? true,
                                            craftedBy = craftedItem["craftedBy"]?.ToString() ?? "",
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
                                            procType = craftedItem["procType"]?.ToString() ?? "",
                                            procValue = craftedItem["procValue"]?.Value<int>() ?? 0,
                                            chargeType = craftedItem["chargeType"]?.ToString() ?? "",
                                            chargeValue = craftedItem["chargeValue"]?.Value<int>() ?? 0,
                                            isCrafted = true
                                        };
                                    }
                                    else if (TemplateReforgedItem.IsReforged(craftedItem))
                                    {
                                        var appItem = LoadDatabaseItem(id_nb: craftedItem["id_nb"]?.ToString(), slot: slot, reforgedBonuses: craftedItem);
                                        if (appItem != null)
                                            loadedItems[slot.ToString()] = appItem;
                                    }
                                }
                            }
                        }
                    } catch (Exception) {
                        // In case of error, return empty/partial items
                    }

                    result.Add(new {
                        id = t.ObjectId,
                        name = t.Name,
                        description = t.Description,
                        classId = t.ClassID,
                        level = t.Level,
                        accountName = t.AccountName,
                        displayName = t.DisplayName,
                        isPublic = t.IsPublic,
                        isOwner = isOwner,
                        items = loadedItems
                    });
                }

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    templates = result
                });
            }
            catch (Exception ex)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = ex.Message });
            }
            finally
            {
                taskCompletionSource.SetResult();
            }
            
            await taskCompletionSource.Task;
        }
    }
}
