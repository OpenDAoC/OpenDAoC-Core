using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/templates/get", "Get player gear templates")]
    public class GetTemplates : TemplateRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            try
            {
                var q = c.Request.Query;
                string requestedAccountName = q.TryGetValue("accountName", out var accountNameVal)
                    ? accountNameVal.ToString()
                    : null;
                string myAccountName = ResolveRequestedAccountName(requestedAccountName);
                if (!await EnsureResolvedAccountName(c, myAccountName))
                    return;

                // type: optional, defaults to "mine"
                var type = q.TryGetValue("type", out var typeVal)
                    ? typeVal.ToString().Trim()
                    : "mine";

                type = string.IsNullOrWhiteSpace(type) ? "mine" : type.ToLowerInvariant();

                var typeAll = type == "all";
                var typeMine = type == "mine";
                var typeFavourites = type == "favourites";

                if (!typeAll && !typeMine && !typeFavourites && !q.ContainsKey("id"))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid 'type'. Allowed values: all, mine, favourites." });
                    return;
                }

                // id: optional, specific template
                string id = null;
                if (q.TryGetValue("id", out var idVal) && !string.IsNullOrWhiteSpace(idVal))
                {
                    id = idVal.ToString();
                }

                // classId: optional
                int? classIdFilter = null;
                if (q.TryGetValue("classId", out var classIdVal) && !string.IsNullOrWhiteSpace(classIdVal))
                {
                    if (int.TryParse(classIdVal.ToString(), out var parsedClassId))
                        classIdFilter = parsedClassId;
                    else
                    {
                        await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid 'classId'. Must be an integer." });
                        return;
                    }
                }
                var favourites = GameServer.Database.SelectObjects<DBTemplateFavourite>(DB.Column(nameof(DBTemplateFavourite.AccountName)).IsEqualTo(myAccountName));
                var favouriteIds = new HashSet<string>();
                foreach (var fav in favourites) favouriteIds.Add(fav.TemplateId);

                IList<DBTemplate> templates = new List<DBTemplate>();

                if (!string.IsNullOrEmpty(id))
                {
                    var tmpl = GameServer.Database.FindObjectByKey<DBTemplate>(id);
                    if (tmpl != null)
                    {
                        templates.Add(tmpl);
                    }
                }
                else if (typeFavourites)
                {
                    // Fetch each favourited template
                    foreach (var favId in favouriteIds)
                    {
                        var tmpl = GameServer.Database.FindObjectByKey<DBTemplate>(favId);
                        if (tmpl != null)
                        {
                            if (classIdFilter.HasValue && tmpl.ClassID != classIdFilter.Value)
                                continue;
                                
                            templates.Add(tmpl);
                        }
                    }
                }
                else if (typeAll)
                {
                    if (classIdFilter.HasValue)
                        templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("ClassID").IsEqualTo(classIdFilter.Value));
                    else
                        templates = GameServer.Database.SelectAllObjects<DBTemplate>();
                }
                else // typeMine
                {
                    if (classIdFilter.HasValue)
                    {
                        templates = GameServer.Database.SelectObjects<DBTemplate>( 
                                DB.Column("AccountName").IsEqualTo(myAccountName).And(
                                DB.Column("ClassID").IsEqualTo(classIdFilter.Value))
                            
                        );
                    }
                    else
                    {
                        templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("AccountName").IsEqualTo(myAccountName));
                    }
                }

                var result = new List<object>();

                foreach (var t in templates)
                {
                    bool isOwner = string.Equals(t.AccountName, myAccountName, StringComparison.OrdinalIgnoreCase);
                    if (!t.IsPublic && !isOwner)
                        continue;

                    var loadedItems = new Dictionary<string, object>();

                    try
                    {
                        // Deserialize stored data - can be either string (id_nb) or object (crafted item)
                        var savedItems = JsonConvert.DeserializeObject<Dictionary<int, JToken>>(t.TemplateData);

                        if (savedItems != null)
                        {
                            foreach (var kvp in savedItems)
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
                                        var fallbackId = $"crafted_{DateTime.Now.Ticks}";
                                        loadedItems[slot.ToString()] = new
                                        {
                                            id_nb = craftedItem["id_nb"]?.ToString() ?? fallbackId,
                                            objectId = craftedItem["id_nb"]?.ToString() ?? fallbackId,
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
                    }
                    catch (Exception)
                    {
                        // In case of error (e.g. old data format), we might skip or handle gracefully
                        // For now, we return empty/partial items
                    }

                    result.Add(new
                    {
                        id = t.ObjectId,
                        name = t.Name,
                        description = t.Description,
                        classId = t.ClassID,
                        level = t.Level,
                        accountName = t.AccountName,
                        displayName = t.DisplayName,
                        isPublic = t.IsPublic,
                        isOwner = isOwner,
                        isFavourite = favouriteIds.Contains(t.ObjectId),
                        lastTimeRowUpdated = t.LastTimeRowUpdated.ToString("o"),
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
        }
    }
}
