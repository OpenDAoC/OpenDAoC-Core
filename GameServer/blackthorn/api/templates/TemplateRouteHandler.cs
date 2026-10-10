using System;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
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

        protected static AppInventoryItem LoadDatabaseItem(string id_nb, int slot, JObject reforgedBonuses = null)
        {
            if (string.IsNullOrEmpty(id_nb))
                return null;

            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(id_nb);
            if (template == null)
                return null;

            AppInventoryItem item = reforgedBonuses == null
                ? new AppInventoryItem(template)
                : new TemplateReforgedItem(template: template, reforgedBonuses: reforgedBonuses);
            item.slot = slot;
            return item;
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
