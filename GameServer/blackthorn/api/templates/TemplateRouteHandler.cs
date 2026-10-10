using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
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

        /// <summary>Reads a template's stored items. See <see cref="TemplateItemStorage"/>.</summary>
        protected static Dictionary<string, object> LoadTemplateItems(string templateData)
        {
            Dictionary<int, JToken> stored = TemplateItemStorage.ReadStoredItems(templateData: templateData);
            Dictionary<string, object> loadedItems = new(stored.Count);
            foreach (KeyValuePair<int, JToken> kvp in stored)
                AddLoadedItem(loadedItems: loadedItems, slot: kvp.Key, stored: kvp.Value);

            return loadedItems;
        }

        /// <summary>Loads items a save has just stored, without reading them back from their JSON.</summary>
        protected static Dictionary<string, object> LoadTemplateItems(IReadOnlyDictionary<int, object> storedItems)
        {
            Dictionary<string, object> loadedItems = new(storedItems.Count);
            foreach (KeyValuePair<int, object> kvp in storedItems)
                AddLoadedItem(loadedItems: loadedItems, slot: kvp.Key, stored: TemplateItemStorage.ToToken(stored: kvp.Value));

            return loadedItems;
        }

        private static void AddLoadedItem(Dictionary<string, object> loadedItems, int slot, JToken stored)
        {
            object item;
            try
            {
                item = TemplateItemStorage.Load(stored: stored, slot: slot);
            }
            catch (Exception)
            {
                // One malformed item leaves its slot empty rather than failing the whole template.
                return;
            }

            if (item != null)
                loadedItems[slot.ToString()] = item;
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
