using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using static DOL.Database.DbArtifactBonus;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/templates/save", "Save a gear template")]
    public class SaveTemplate : TemplateRouteHandler
    {
        public class SaveTemplateRequest
        {
            public string id
            {
                get;
                set;

            }
            public string Name { get; set; }
            public string Description { get; set; }
            public bool IsPublic { get; set; }
            public string AccountName { get; set; }
            public int ClassId { get; set; }
            public int Level { get; set; }
            public object Items { get; set; }
        }

        private const int MaxDescriptionLength = 350;

        private static string TruncateDescription(string description)
        {
            if (string.IsNullOrEmpty(description))
                return description;

            if (description.Length <= MaxDescriptionLength)
                return description;

            return description.Substring(0, MaxDescriptionLength - 3) + "...";
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            
            using var reader = new StreamReader(c.Request.Body);
            string text = await reader.ReadToEndAsync();
            var request = JsonConvert.DeserializeObject<SaveTemplateRequest>(text);
            string accountName = ResolveRequestedAccountName(request?.AccountName);
            if (!await EnsureResolvedAccountName(c, accountName))
                return;
             

            try
            {
                if (string.IsNullOrEmpty(request.Name))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Name is required" });
                    return;
                }

                // Process items - store id_nb for database items, full data for crafted items
                var itemsJson = JsonConvert.SerializeObject(request.Items);
                var itemsDict = JsonConvert.DeserializeObject<Dictionary<string, JObject>>(itemsJson);
                var templateItems = new Dictionary<int, object>();

                if (itemsDict != null)
                {
                    foreach (var kvp in itemsDict)
                    {
                        if (int.TryParse(kvp.Key, out int slot))
                        {
                            if (kvp.Value.TryGetValue("id_nb", out JToken idToken))
                            {
                                string id = idToken.ToString();
                                if (!string.IsNullOrEmpty(id))
                                {
                                    // Check if this is a crafted item (id starts with "crafted_")
                                    if (id.StartsWith("crafted_"))
                                    {
                                        // Store the full crafted item data
                                        templateItems[slot] = new {
                                            isCrafted = true,
                                            id_nb = id,
                                            name = kvp.Value["name"]?.ToString() ?? "",
                                            model = kvp.Value["model"]?.Value<int>() ?? 0,
                                            level = kvp.Value["level"]?.Value<int>() ?? 51,
                                            quality = kvp.Value["quality"]?.Value<int>() ?? 100,
                                            object_type = kvp.Value["object_type"]?.Value<int>() ?? 0,
                                            item_type = kvp.Value["item_type"]?.Value<int>() ?? 0,
                                            dps_af = kvp.Value["dps_af"]?.Value<int>() ?? 0,
                                            spd_abs = kvp.Value["spd_abs"]?.Value<int>() ?? 0,
                                            hand = kvp.Value["hand"]?.Value<int>() ?? 0,
                                            conditionPercent = kvp.Value["conditionPercent"]?.Value<int>() ?? 100,
                                            isTradable = kvp.Value["isTradable"]?.Value<bool>() ?? true,
                                            craftedBy = kvp.Value["craftedBy"]?.ToString() ?? "",
                                            bonus1 = kvp.Value["bonus1"]?.Value<int>() ?? 0,
                                            bonus1Type = kvp.Value["bonus1Type"]?.Value<int>() ?? 0,
                                            bonus2 = kvp.Value["bonus2"]?.Value<int>() ?? 0,
                                            bonus2Type = kvp.Value["bonus2Type"]?.Value<int>() ?? 0,
                                            bonus3 = kvp.Value["bonus3"]?.Value<int>() ?? 0,
                                            bonus3Type = kvp.Value["bonus3Type"]?.Value<int>() ?? 0,
                                            bonus4 = kvp.Value["bonus4"]?.Value<int>() ?? 0,
                                            bonus4Type = kvp.Value["bonus4Type"]?.Value<int>() ?? 0,
                                            bonus5 = kvp.Value["bonus5"]?.Value<int>() ?? 0,
                                            bonus5Type = kvp.Value["bonus5Type"]?.Value<int>() ?? 0,
                                            bonus6 = kvp.Value["bonus6"]?.Value<int>() ?? 0,
                                            bonus6Type = kvp.Value["bonus6Type"]?.Value<int>() ?? 0,
                                            bonus7 = kvp.Value["bonus7"]?.Value<int>() ?? 0,
                                            bonus7Type = kvp.Value["bonus7Type"]?.Value<int>() ?? 0,
                                            bonus8 = kvp.Value["bonus8"]?.Value<int>() ?? 0,
                                            bonus8Type = kvp.Value["bonus8Type"]?.Value<int>() ?? 0,
                                            bonus9 = kvp.Value["bonus9"]?.Value<int>() ?? 0,
                                            bonus9Type = kvp.Value["bonus9Type"]?.Value<int>() ?? 0,
                                            bonus10 = kvp.Value["bonus10"]?.Value<int>() ?? 0,
                                            bonus10Type = kvp.Value["bonus10Type"]?.Value<int>() ?? 0,
                                            procType = kvp.Value["procType"]?.ToString() ?? "",
                                            procValue = kvp.Value["procValue"]?.Value<int>() ?? 0,
                                            chargeType = kvp.Value["chargeType"]?.ToString() ?? "",
                                            chargeValue = kvp.Value["chargeValue"]?.Value<int>() ?? 0
                                        };
                                    }
                                    else if (TemplateReforgedItem.IsReforged(kvp.Value))
                                    {
                                        if (!TemplateReforgedItem.TryCreateStoredData(source: kvp.Value, stored: out JObject stored, error: out string reforgeError))
                                        {
                                            string itemName = kvp.Value["name"]?.ToString();
                                            await c.Response.WriteAsJsonAsync(new { success = false, error = $"{(string.IsNullOrEmpty(itemName) ? "An item" : itemName)} can't be reforged that way: {reforgeError}" });
                                            return;
                                        }

                                        templateItems[slot] = stored;
                                    }
                                    else
                                    {
                                        // Regular database item - just store id_nb
                                        templateItems[slot] = id;
                                    }
                                }
                            }
                        }
                    }
                }

                var templateData = JsonConvert.SerializeObject(templateItems);
                var description = TruncateDescription(request.Description);
                var now = DateTime.UtcNow;
                var displayName = Player?.Client?.Account?.DisplayName?.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    var account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
                    displayName = account?.DisplayName?.Trim();
                }

                DBTemplate template = null;
                if (!string.IsNullOrEmpty(request.id))
                {
                    template = GameServer.Database.FindObjectByKey<DBTemplate>(request.id);
                    if (template != null)
                    {
                        if (!string.Equals(template.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                        {
                            await c.Response.WriteAsJsonAsync(new { success = false, error = "You do not own this template" });
                            return;
                        }

                        template.Name = request.Name;
                        template.Description = description;
                        template.IsPublic = request.IsPublic;
                        template.ClassID = request.ClassId;
                        template.Level = request.Level;
                        template.DisplayName = displayName;
                        template.TemplateData = templateData;
                        template.Dirty = true;
                        GameServer.Database.SaveObject(template);
                    }
                }
                if (template == null)
                {
                    template = new DBTemplate
                    {
                        Name = request.Name,
                        Description = description,
                        IsPublic = request.IsPublic,
                        AccountName = accountName,
                        DisplayName = displayName,
                        ClassID = request.ClassId,
                        Level = request.Level,
                        TemplateData = templateData,
                        LastTimeRowUpdated = now
                    };

                    GameServer.Database.AddObject(template);
                }

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    templateId = template.ObjectId,
                    lastTimeRowUpdated = now.ToString("o")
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
