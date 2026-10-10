using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/templates/get-by-class", "Get all templates for a specific class")]
    public class GetTemplatesByClass : TemplateRouteHandler
    {
        public class GetTemplatesByClassRequest
        {
            public int ClassId { get; set; }
            public string AccountName { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            
            using var reader = new StreamReader(c.Request.Body);
            string text = await reader.ReadToEndAsync();
            var request = JsonConvert.DeserializeObject<GetTemplatesByClassRequest>(text);
            string accountName = ResolveRequestedAccountName(request?.AccountName);
            if (!await EnsureResolvedAccountName(c, accountName))
                return;

                
            try 
            {
                var templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("ClassID").IsEqualTo(request.ClassId));
                    
                var result = new List<object>();
                foreach(var t in templates)
                {
                    bool isOwner = string.Equals(t.AccountName, accountName, StringComparison.OrdinalIgnoreCase);
                    if (!t.IsPublic && !isOwner)
                        continue;

                    var loadedItems = LoadTemplateItems(templateData: t.TemplateData);

                    result.Add(new {
                        id = t.ObjectId,
                        name = t.Name,
                        description = t.Description,
                        classId = t.ClassID,
                        level = t.Level,
                        accountName = t.AccountName,
                        displayName = t.DisplayName,
                        isPublic = t.IsPublic,
                        isOwner = isOwner,
                        items = loadedItems
                    });
                }

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    templates = result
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
