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
            public Dictionary<string, JObject> Items { get; set; }
            /// <summary>The template a copy was made from, whose stored items the copy keeps.</summary>
            public string SourceId { get; set; }
        }

        private const int MaxDescriptionLength = 350;

        /// <summary>The fewest stored items a public template may have; the launcher's MIN_ITEMS_TO_PUBLISH.</summary>
        private const int MinItemsToPublish = 12;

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
            SaveTemplateRequest request;
            try
            {
                request = JsonConvert.DeserializeObject<SaveTemplateRequest>(value: text);
            }
            catch (JsonException)
            {
                request = null;
            }

            if (request is null)
            {
                await c.Response.WriteAsJsonAsync(value: new { success = false, error = "The template data could not be read" });
                return;
            }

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
                if (!string.IsNullOrEmpty(value: request.id))
                {
                    template = GameServer.Database.FindObjectByKey<DBTemplate>(key: request.id);
                    // A save of a template deleted meanwhile must not bring it back as a new one.
                    if (template is null)
                    {
                        await c.Response.WriteAsJsonAsync(value: new { success = false, templateMissing = true, error = "This template no longer exists" });
                        return;
                    }

                    if (!string.Equals(a: template.AccountName, b: accountName, comparisonType: StringComparison.OrdinalIgnoreCase))
                    {
                        await c.Response.WriteAsJsonAsync(value: new { success = false, error = "You do not own this template" });
                        return;
                    }
                }

                string previousData = template?.TemplateData;
                if (template is null && !string.IsNullOrEmpty(value: request.SourceId))
                {
                    DBTemplate source = GameServer.Database.FindObjectByKey<DBTemplate>(key: request.SourceId);
                    if (source is not null && (source.IsPublic || string.Equals(a: source.AccountName, b: accountName, comparisonType: StringComparison.OrdinalIgnoreCase)))
                        previousData = source.TemplateData;
                }

                // The items sent, by slot; an empty or unnumbered slot is skipped.
                Dictionary<int, JObject> sentItems = new(request.Items?.Count ?? 0);
                if (request.Items is not null)
                {
                    foreach (KeyValuePair<string, JObject> kvp in request.Items)
                    {
                        if (kvp.Value is not null && int.TryParse(s: kvp.Key, result: out int slot))
                            sentItems[slot] = kvp.Value;
                    }
                }

                TemplateSaveContext context = new(stored: TemplateItemStorage.ReadStoredItems(templateData: previousData), sent: sentItems);

                // Every item is prepared first, so the unique items seen for the first time are found together.
                List<(int slot, PendingItem item)> pendingItems = new(sentItems.Count);
                HashSet<string> lookupIds = new(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<int, JObject> sent in sentItems)
                {
                    PendingItem pending = TemplateItemStorage.Prepare(source: sent.Value, slot: sent.Key, context: context);
                    pendingItems.Add(item: (sent.Key, pending));
                    if (pending.LookupId is not null)
                        lookupIds.Add(item: pending.LookupId);
                }

                UniqueItemLookup lookup = new(player: Player, ids: lookupIds);
                var templateItems = new Dictionary<int, object>();
                List<int> missingSlots = new();
                List<object> rejectedReforges = new();
                // Slots stored differently from what the builder sent; the saved items go back with the reply.
                List<int> correctedSlots = new();
                foreach ((int slot, PendingItem pending) in pendingItems)
                {
                    StoredItem stored = TemplateItemStorage.Complete(pending: pending, lookup: lookup);
                    if (stored.Missing)
                        missingSlots.Add(item: slot);
                    else if (stored.Data is not null)
                        templateItems[slot] = stored.Data;

                    if (stored.ReforgeRejection is not null)
                        rejectedReforges.Add(item: new { slot, reason = stored.ReforgeRejection, keptPrevious = stored.KeptPreviousReforge });

                    // Anything not stored as sent counts, an item with no id among them.
                    if (stored.Corrected || stored.Data is null)
                        correctedSlots.Add(item: slot);
                }

                var templateData = JsonConvert.SerializeObject(templateItems);
                // Leaving out a missing item can take a template below the public minimum.
                bool isPublic = request.IsPublic && templateItems.Count >= MinItemsToPublish;
                var description = TruncateDescription(request.Description);
                var now = DateTime.UtcNow;
                var displayName = Player?.Client?.Account?.DisplayName?.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    var account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
                    displayName = account?.DisplayName?.Trim();
                }

                if (template is not null)
                {
                    template.Name = request.Name;
                    template.Description = description;
                    template.IsPublic = isPublic;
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
                        IsPublic = isPublic,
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
                    correctedSlots = correctedSlots,
                    isPublic = isPublic,
                    savedItems = correctedSlots.Count > 0 ? LoadTemplateItems(storedItems: templateItems) : null,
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
