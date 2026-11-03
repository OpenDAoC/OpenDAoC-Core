using System;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/templates/delete", "Delete a gear template")]
    public class DeleteTemplate : TemplateRouteHandler
    {
        public class DeleteTemplateRequest
        {
            public string TemplateId { get; set; }
            public string AccountName { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string text = await reader.ReadToEndAsync();
                var request = JsonConvert.DeserializeObject<DeleteTemplateRequest>(text);
                string accountName = ResolveRequestedAccountName(request?.AccountName);
                if (!await EnsureResolvedAccountName(c, accountName))
                    return;

                if (string.IsNullOrEmpty(request?.TemplateId))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "TemplateId is required" });
                    return;
                }

                var template = GameServer.Database.FindObjectByKey<DBTemplate>(request.TemplateId);

                if (template == null)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Template not found" });
                    return;
                }

                if (!string.Equals(template.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "You do not own this template" });
                    return;
                }

                // Remove any favourites pointing to this template
                var favourites = GameServer.Database.SelectObjects<DBTemplateFavourite>(
                    DB.Column(nameof(DBTemplateFavourite.TemplateId)).IsEqualTo(request.TemplateId));
                foreach (var fav in favourites)
                    GameServer.Database.DeleteObject(fav);

                GameServer.Database.DeleteObject(template);

                await c.Response.WriteAsJsonAsync(new { success = true });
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
