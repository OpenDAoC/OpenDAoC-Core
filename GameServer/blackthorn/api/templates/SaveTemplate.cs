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
            /// <summary>The template a copy was made from, whose stored items the copy keeps.</summary>
            public string SourceId { get; set; }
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

                DBTemplate template = null;
                if (!string.IsNullOrEmpty(request.id))
                {
                    template = GameServer.Database.FindObjectByKey<DBTemplate>(request.id);
                    if (template != null && !string.Equals(template.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                    {
                        await c.Response.WriteAsJsonAsync(new { success = false, error = "You do not own this template" });
                        return;
                    }
                }

                string previousData = template?.TemplateData;
                if (template == null && !string.IsNullOrEmpty(request.SourceId))
                {
                    DBTemplate source = GameServer.Database.FindObjectByKey<DBTemplate>(request.SourceId);
                    if (source != null && (source.IsPublic || string.Equals(source.AccountName, accountName, StringComparison.OrdinalIgnoreCase)))
                        previousData = source.TemplateData;
                }

                Dictionary<int, JToken> previousItems = TemplateItemStorage.ReadStoredItems(templateData: previousData);
                Dictionary<string, List<JToken>> previousById = TemplateItemStorage.GroupStoredItemsById(storedItems: previousItems);
                var itemsJson = JsonConvert.SerializeObject(request.Items);
                var itemsDict = JsonConvert.DeserializeObject<Dictionary<string, JObject>>(itemsJson);

                // Every item is prepared first, so the unique items seen for the first time are found together.
                List<(int slot, PendingItem item)> pendingItems = new(itemsDict?.Count ?? 0);
                HashSet<string> lookupIds = new(StringComparer.OrdinalIgnoreCase);
                if (itemsDict != null)
                {
                    foreach (var kvp in itemsDict)
                    {
                        if (!int.TryParse(kvp.Key, out int slot))
                            continue;

                        previousById.TryGetValue(key: kvp.Value["id_nb"]?.ToString() ?? string.Empty, value: out List<JToken> previous);
                        previousItems.TryGetValue(key: slot, value: out JToken previousInSlot);
                        PendingItem pending = TemplateItemStorage.Prepare(source: kvp.Value, previous: previous, previousInSlot: previousInSlot);
                        pendingItems.Add(item: (slot, pending));
                        if (pending.LookupId != null)
                            lookupIds.Add(item: pending.LookupId);
                    }
                }

                UniqueItemLookup lookup = new(player: Player, ids: lookupIds);
                var templateItems = new Dictionary<int, object>();
                List<int> missingSlots = new();
                List<object> rejectedReforges = new();
                // What was stored for each item that differs from what the builder sent, so it can show the same.
                Dictionary<string, object> corrections = new();
                foreach ((int slot, PendingItem pending) in pendingItems)
                {
                    StoredItem stored = TemplateItemStorage.Complete(pending: pending, lookup: lookup);
                    if (stored.Missing)
                        missingSlots.Add(item: slot);
                    else if (stored.Data != null)
                        templateItems[slot] = stored.Data;

                    if (stored.ReforgeRejection != null)
                        rejectedReforges.Add(item: new { slot, reason = stored.ReforgeRejection, keptPrevious = stored.KeptPreviousReforge });

                    if (stored.Missing)
                        corrections[slot.ToString()] = null;
                    else if (stored.Corrected && TemplateItemStorage.LoadStoredItem(stored: stored.Data, slot: slot) is object shown)
                        corrections[slot.ToString()] = shown;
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

                if (template != null)
                {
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
                else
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
                    missingSlots = missingSlots,
                    rejectedReforges = rejectedReforges,
                    corrections = corrections,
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
