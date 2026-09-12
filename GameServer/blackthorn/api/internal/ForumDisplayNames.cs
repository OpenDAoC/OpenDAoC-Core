using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// Returns authoritative account display names for the forum identity
    /// reconciler. The endpoint accepts account names instead of exposing a
    /// complete account export, so the forum only asks about mappings it
    /// already owns.
    /// </summary>
    [APIRoute(APIMethod.POST, "/internal/forum/display-names", "Reconcile forum display names")]
    public class ForumDisplayNamesRouteHandler : InGameRouteHandler
    {
        private const int MaxAccountsPerRequest = 1000;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
            List<string> accountNames = ReadAccountNames(
                InternalCommunityTicketsRouteHandler.GetValue(request, "accounts"));

            if (accountNames.Count > MaxAccountsPerRequest)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"A maximum of {MaxAccountsPerRequest} accounts may be requested at once."
                });
                return;
            }

            if (accountNames.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    accounts = Array.Empty<object>()
                });
                return;
            }

            string[] parameterNames = accountNames
                .Select((_, index) => "@account" + index)
                .ToArray();
            var parameters = accountNames
                .Select((accountName, index) => new QueryParameter(
                    parameterNames[index], accountName, typeof(string)))
                .ToList();
            var accounts = new List<object>();

            GameServer.Database.ExecuteReader(
                $"SELECT `Name`, `DisplayName` FROM `Account` WHERE `Name` IN ({string.Join(",", parameterNames)})",
                parameters,
                reader =>
                {
                    while (reader.Read())
                    {
                        string accountName = reader["Name"]?.ToString()?.Trim();
                        if (string.IsNullOrWhiteSpace(accountName))
                            continue;

                        string displayName = reader["DisplayName"] == DBNull.Value
                            ? string.Empty
                            : reader["DisplayName"]?.ToString()?.Trim() ?? string.Empty;

                        accounts.Add(new
                        {
                            account = accountName.ToLowerInvariant(),
                            displayName
                        });
                    }
                });

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                accounts
            });
        }

        private static List<string> ReadAccountNames(object value)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IEnumerable values = value is string
                ? new[] { value }
                : value as IEnumerable;

            if (values == null)
                return result;

            foreach (object item in values)
            {
                string accountName = item?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(accountName) || accountName.Length > 255)
                    continue;

                accountName = accountName.ToLowerInvariant();
                if (seen.Add(accountName))
                    result.Add(accountName);
            }

            return result;
        }
    }
}
