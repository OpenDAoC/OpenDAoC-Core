using System;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/templates/favourite/toggle", "Toggle template favourite status")]
    public class ToggleTemplateFavourite : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public class ToggleRequest
        {
            public string TemplateId { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            base.HandleRequest(c, taskCompletionSource);

            if (string.IsNullOrEmpty(AccountName)) return;

            try
            {
                using var reader = new System.IO.StreamReader(c.Request.Body);
                string text = await reader.ReadToEndAsync();
                var request = JsonConvert.DeserializeObject<ToggleRequest>(text);

                if (string.IsNullOrEmpty(request.TemplateId))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "TemplateId is required" });
                    return;
                }

                var accountName = AccountName;

                // Check if already favourite
                var fav = GameServer.Database.SelectObject<DBTemplateFavourite>(
                    DB.Column(nameof(DBTemplateFavourite.AccountName)).IsEqualTo(accountName).And(
                    DB.Column(nameof(DBTemplateFavourite.TemplateId)).IsEqualTo(request.TemplateId)));

                bool isFavourite = false;

                if (fav != null)
                {
                    // Remove favourite
                    GameServer.Database.DeleteObject(fav);
                    isFavourite = false;
                }
                else
                {
                    // Add favourite
                    var newFav = new DBTemplateFavourite
                    {
                        AccountName = accountName,
                        TemplateId = request.TemplateId
                    };
                    GameServer.Database.AddObject(newFav);
                    isFavourite = true;
                }

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    isFavourite = isFavourite,
                    templateId = request.TemplateId
                });
            }
            catch (Exception ex)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = ex.Message });
            }
        }
    }
}
