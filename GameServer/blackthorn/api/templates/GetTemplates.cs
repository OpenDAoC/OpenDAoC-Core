using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/templates/get", "Get player gear templates")]
    public class GetTemplates : TemplateRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            try
            {
                var q = c.Request.Query;
                string requestedAccountName = q.TryGetValue("accountName", out var accountNameVal)
                    ? accountNameVal.ToString()
                    : null;
                string myAccountName = ResolveRequestedAccountName(requestedAccountName);
                if (!await EnsureResolvedAccountName(c, myAccountName))
                    return;

                // type: optional, defaults to "mine"
                var type = q.TryGetValue("type", out var typeVal)
                    ? typeVal.ToString().Trim()
                    : "mine";

                type = string.IsNullOrWhiteSpace(type) ? "mine" : type.ToLowerInvariant();

                var typeAll = type == "all";
                var typeMine = type == "mine";
                var typeFavourites = type == "favourites";

                if (!typeAll && !typeMine && !typeFavourites && !q.ContainsKey("id"))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid 'type'. Allowed values: all, mine, favourites." });
                    return;
                }

                // id: optional, specific template
                string id = null;
                if (q.TryGetValue("id", out var idVal) && !string.IsNullOrWhiteSpace(idVal))
                {
                    id = idVal.ToString();
                }

                // classId: optional
                int? classIdFilter = null;
                if (q.TryGetValue("classId", out var classIdVal) && !string.IsNullOrWhiteSpace(classIdVal))
                {
                    if (int.TryParse(classIdVal.ToString(), out var parsedClassId))
                        classIdFilter = parsedClassId;
                    else
                    {
                        await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid 'classId'. Must be an integer." });
                        return;
                    }
                }
                var favourites = GameServer.Database.SelectObjects<DBTemplateFavourite>(DB.Column(nameof(DBTemplateFavourite.AccountName)).IsEqualTo(myAccountName));
                var favouriteIds = new HashSet<string>();
                foreach (var fav in favourites) favouriteIds.Add(fav.TemplateId);

                IList<DBTemplate> templates = new List<DBTemplate>();

                if (!string.IsNullOrEmpty(id))
                {
                    var tmpl = GameServer.Database.FindObjectByKey<DBTemplate>(id);
                    if (tmpl != null)
                    {
                        templates.Add(tmpl);
                    }
                }
                else if (typeFavourites)
                {
                    // Fetch each favourited template
                    foreach (var favId in favouriteIds)
                    {
                        var tmpl = GameServer.Database.FindObjectByKey<DBTemplate>(favId);
                        if (tmpl != null)
                        {
                            if (classIdFilter.HasValue && tmpl.ClassID != classIdFilter.Value)
                                continue;
                                
                            templates.Add(tmpl);
                        }
                    }
                }
                else if (typeAll)
                {
                    if (classIdFilter.HasValue)
                        templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("ClassID").IsEqualTo(classIdFilter.Value));
                    else
                        templates = GameServer.Database.SelectAllObjects<DBTemplate>();
                }
                else // typeMine
                {
                    if (classIdFilter.HasValue)
                    {
                        templates = GameServer.Database.SelectObjects<DBTemplate>( 
                                DB.Column("AccountName").IsEqualTo(myAccountName).And(
                                DB.Column("ClassID").IsEqualTo(classIdFilter.Value))
                            
                        );
                    }
                    else
                    {
                        templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("AccountName").IsEqualTo(myAccountName));
                    }
                }

                var result = new List<object>();

                foreach (var t in templates)
                {
                    bool isOwner = string.Equals(t.AccountName, myAccountName, StringComparison.OrdinalIgnoreCase);
                    if (!t.IsPublic && !isOwner)
                        continue;

                    var loadedItems = LoadTemplateItems(templateData: t.TemplateData);

                    result.Add(new
                    {
                        id = t.ObjectId,
                        name = t.Name,
                        description = t.Description,
                        classId = t.ClassID,
                        level = t.Level,
                        accountName = t.AccountName,
                        displayName = t.DisplayName,
                        isPublic = t.IsPublic,
                        isOwner = isOwner,
                        isFavourite = favouriteIds.Contains(t.ObjectId),
                        lastTimeRowUpdated = t.LastTimeRowUpdated.ToString("o"),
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
        }
    }
}
