using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Scripts;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    public abstract class TemplateRouteHandler : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        protected string ResolveRequestedAccountName(string requestedAccountName)
        {
            string authenticatedAccountName = Player?.Client?.Account?.Name ?? AccountName;
            string normalizedAuthenticated = authenticatedAccountName?.Trim();
            string normalizedRequested = requestedAccountName?.Trim();

            if (string.IsNullOrWhiteSpace(normalizedAuthenticated))
                return null;

            if (string.IsNullOrWhiteSpace(normalizedRequested))
                return normalizedAuthenticated;

            if (!string.Equals(normalizedAuthenticated, normalizedRequested, StringComparison.OrdinalIgnoreCase))
                return null;

            return normalizedAuthenticated;
        }

        /// <summary>
        /// Reads a template's stored items: a string is a database item's id_nb, an object is a crafted
        /// item's full data or a reforged database item's stats.
        /// </summary>
        protected static Dictionary<string, object> LoadTemplateItems(string templateData)
        {
            Dictionary<string, object> loadedItems = new();
            try
            {
                Dictionary<int, JToken> savedItems = JsonConvert.DeserializeObject<Dictionary<int, JToken>>(templateData);
                if (savedItems == null)
                    return loadedItems;

                foreach (KeyValuePair<int, JToken> kvp in savedItems)
                {
                    object item = kvp.Value switch
                    {
                        { Type: JTokenType.String } => LoadDatabaseItem(id_nb: kvp.Value.ToString(), slot: kvp.Key),
                        JObject data => LoadStoredItem(data: data, slot: kvp.Key),
                        _ => null,
                    };

                    if (item != null)
                        loadedItems[kvp.Key.ToString()] = item;
                }
            }
            catch (Exception)
            {
                // Old or malformed data returns whatever items were read before the failure.
            }

            return loadedItems;
        }

        private static AppInventoryItem LoadDatabaseItem(string id_nb, int slot)
        {
            DbItemTemplate template = string.IsNullOrEmpty(id_nb) ? null : StartDbCache.GetItemTemplate(id_nb);
            if (template == null)
                return null;

            return new AppInventoryItem(template) { slot = slot };
        }

        private static object LoadStoredItem(JObject data, int slot)
        {
            if (TemplateReforgedItem.IsReforged(data))
            {
                DbItemTemplate template = TemplateReforgedItem.FindOriginalTemplate(data["id_nb"]?.ToString());
                if (template == null)
                    return null;

                AppInventoryItem reforged = TemplateReforgedItem.Create(template: template, reforgedBonuses: data);
                reforged.slot = slot;
                return reforged;
            }

            if (data["isCrafted"]?.Value<bool>() != true)
                return null;

            string id_nb = data["id_nb"]?.ToString() ?? $"crafted_{DateTime.Now.Ticks}";
            return new
            {
                id_nb = id_nb,
                objectId = id_nb,
                name = data["name"]?.ToString() ?? "Crafted Item",
                slot = slot,
                model = data["model"]?.Value<int>() ?? 0,
                level = data["level"]?.Value<int>() ?? 51,
                quality = data["quality"]?.Value<int>() ?? 100,
                object_type = data["object_type"]?.Value<int>() ?? 0,
                item_type = data["item_type"]?.Value<int>() ?? 0,
                dps_af = data["dps_af"]?.Value<int>() ?? 0,
                spd_abs = data["spd_abs"]?.Value<int>() ?? 0,
                hand = data["hand"]?.Value<int>() ?? 0,
                conditionPercent = data["conditionPercent"]?.Value<int>() ?? 100,
                isTradable = data["isTradable"]?.Value<bool>() ?? true,
                craftedBy = data["craftedBy"]?.ToString() ?? "",
                bonus1 = data["bonus1"]?.Value<int>() ?? 0,
                bonus1Type = data["bonus1Type"]?.Value<int>() ?? 0,
                bonus2 = data["bonus2"]?.Value<int>() ?? 0,
                bonus2Type = data["bonus2Type"]?.Value<int>() ?? 0,
                bonus3 = data["bonus3"]?.Value<int>() ?? 0,
                bonus3Type = data["bonus3Type"]?.Value<int>() ?? 0,
                bonus4 = data["bonus4"]?.Value<int>() ?? 0,
                bonus4Type = data["bonus4Type"]?.Value<int>() ?? 0,
                bonus5 = data["bonus5"]?.Value<int>() ?? 0,
                bonus5Type = data["bonus5Type"]?.Value<int>() ?? 0,
                bonus6 = data["bonus6"]?.Value<int>() ?? 0,
                bonus6Type = data["bonus6Type"]?.Value<int>() ?? 0,
                bonus7 = data["bonus7"]?.Value<int>() ?? 0,
                bonus7Type = data["bonus7Type"]?.Value<int>() ?? 0,
                bonus8 = data["bonus8"]?.Value<int>() ?? 0,
                bonus8Type = data["bonus8Type"]?.Value<int>() ?? 0,
                bonus9 = data["bonus9"]?.Value<int>() ?? 0,
                bonus9Type = data["bonus9Type"]?.Value<int>() ?? 0,
                bonus10 = data["bonus10"]?.Value<int>() ?? 0,
                bonus10Type = data["bonus10Type"]?.Value<int>() ?? 0,
                procType = data["procType"]?.ToString() ?? "",
                procValue = data["procValue"]?.Value<int>() ?? 0,
                chargeType = data["chargeType"]?.ToString() ?? "",
                chargeValue = data["chargeValue"]?.Value<int>() ?? 0,
                isCrafted = true
            };
        }

        protected static async Task<bool> EnsureResolvedAccountName(HttpContext context, string resolvedAccountName)
        {
            if (!string.IsNullOrWhiteSpace(resolvedAccountName))
                return true;

            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                error = "Invalid accountName"
            });
            return false;
        }
    }
}
