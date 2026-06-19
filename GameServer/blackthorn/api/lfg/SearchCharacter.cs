using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/lfg/search-character", "Search for a character by name")]
    public class SearchCharacter : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            
            // Allow searching even if not logged in? Probably safer to require login to prevent scraping
            if (Player == null)
            {
                taskCompletionSource.SetResult();
                return;
            }

            string nameQuery = c.Request.Query["name"];
            if (string.IsNullOrEmpty(nameQuery) || nameQuery.Length < 3)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Search query must be at least 3 characters long"
                });
                taskCompletionSource.SetResult();
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, query) = state;

                try
                {
                    // Search for characters starting with the query
                    // Limit to 10 results to prevent massive data transfer
                    // Filter by realm to only show friendly characters? Or allow cross-realm?
                    // LFG is usually realm-specific, so let's filter by realm.

                    /* var characters = DOLDB<DbCoreCharacter>.SelectObjects(
                         DB.Column("Name").Like(query + "%")
                         .And(DB.Column("Realm").IsEqualTo(player.Realm))
                     ).Take(10).ToList();*/

                    if (log.IsWarnEnabled)
                        log.WarnFormat("[DBTRACE_CONTEXT] LFG character search: SelectObjects<DbCoreCharacter> by name LIKE before taking 10 results. account={0} query={1}", player.Client?.Account?.Name, query);

                    var characters = DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("Name").IsLike($"%{query}%")).Take(10);

                    var results = characters.Select(c => new
                    {
                        id = c.ObjectId,
                        name = c.Name,
                        level = c.Level,
                        classId = c.Class,
                        realm = c.Realm,
                        className = ScriptMgr.FindCharacterClass(c.Class)?.Name ?? "Unknown"
                    });

                    responseCompletionSource.SetResult(new
                    {
                        success = true,
                        results = results
                    });
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error searching for character: {ex.Message}", ex);
                    responseCompletionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while searching"
                    });
                }

            }, (Player, responseCompletionSource, query: nameQuery));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }
    }
}
