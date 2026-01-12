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
    [APIRoute(APIMethod.POST, "/templates/save", "Save a gear template", runOnGameLoop: true)]
    public class SaveTemplate : InGameRouteHandler
    {
        public class SaveTemplateRequest
        {
            public string Name { get; set; }
            public int ClassId { get; set; }
            public object Items { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            base.HandleRequest(c, taskCompletionSource);
            
            using var reader = new StreamReader(c.Request.Body);
            string text = await reader.ReadToEndAsync();
            var request = JsonConvert.DeserializeObject<SaveTemplateRequest>(text);

            if (Player == null) return;
             

            try
            {
                if (string.IsNullOrEmpty(request.Name))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Name is required" });
                    taskCompletionSource.SetResult();
                    return;
                }

                // Extract only id_nb for each slot
                // req.Items is expected to be a JSON object (Dictionary<string, object>)
                var itemsJson = JsonConvert.SerializeObject(request.Items);
                var itemsDict = JsonConvert.DeserializeObject<Dictionary<string, JObject>>(itemsJson);
                var simplifiedItems = new Dictionary<int, string>();

                if (itemsDict != null)
                {
                    foreach (var kvp in itemsDict)
                    {
                        if (int.TryParse(kvp.Key, out int slot))
                        {
                            // JObject should contain id_nb
                            if (kvp.Value.TryGetValue("id_nb", out JToken idToken))
                            {
                                string id = idToken.ToString();
                                if (!string.IsNullOrEmpty(id))
                                {
                                    simplifiedItems[slot] = id;
                                }
                            }
                        }
                    }
                }

                var templateData = JsonConvert.SerializeObject(simplifiedItems);

                DBTemplate template = new DBTemplate
                {
                    Name = request.Name,
                    AccountName = AccountName,
                    ClassID = request.ClassId,
                    TemplateData = templateData
                };

                GameServer.Database.AddObject(template);

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true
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
