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
            Dictionary<string, object> loadedItems = new();
            foreach (KeyValuePair<int, JToken> kvp in TemplateItemStorage.ReadStoredItems(templateData: templateData))
            {
                object item;
                try
                {
                    item = TemplateItemStorage.Load(stored: kvp.Value, slot: kvp.Key);
                }
                catch (Exception)
                {
                    // One malformed item leaves its slot empty rather than failing the whole template.
                    continue;
                }

                if (item != null)
                    loadedItems[kvp.Key.ToString()] = item;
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
