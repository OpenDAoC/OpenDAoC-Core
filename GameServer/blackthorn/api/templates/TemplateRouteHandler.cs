using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.GS.API.Routes;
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

        /// <summary>Reads a template's stored items. See <see cref="TemplateItemStorage"/>.</summary>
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
                    object item = TemplateItemStorage.Load(stored: kvp.Value, slot: kvp.Key);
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
