using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class RealmObjectiveActionDto
    {
        /// <summary>"rvr" or "pve".</summary>
        public string category { get; set; }

        /// <summary>The key of the objective, as the status lists it.</summary>
        public string objective { get; set; }
    }

    internal static class RealmObjectiveRouteHelper
    {
        public static bool TryParseCategory(string text, out ERealmObjectiveCategory category)
        {
            category = ERealmObjectiveCategory.None;

            return !string.IsNullOrWhiteSpace(text)
                && Enum.TryParse(text.Trim(), ignoreCase: true, out category)
                && category is not ERealmObjectiveCategory.None
                && Enum.IsDefined(category);
        }

        public static async Task<bool> RejectIfUnavailable(HttpContext c, int? privLevel)
        {
            if (RealmStandingService.IsAllowedForPrivLevel(privLevel))
                return false;

            await c.Response.WriteAsJsonAsync(new
            {
                success = false,
                error = "Realm standing is currently disabled."
            });

            return true;
        }
    }

    /// <summary>
    /// The realm objectives of one category for the realm of the character the player is on. With
    /// no character in the world there is no realm to show, which the launcher reads from needsCharacter.
    /// </summary>
    [APIRoute(APIMethod.GET, "/realm/objectives", "Get the realm objectives of a category for the realm being played")]
    public class GetRealmObjectives : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName) || await RealmObjectiveRouteHelper.RejectIfUnavailable(c, AccountPrivLevel))
            {
                taskCompletionSource.SetResult();
                return;
            }

            if (!RealmObjectiveRouteHelper.TryParseCategory(c.Request.Query["category"], out ERealmObjectiveCategory category))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Name a category of rvr or pve."
                });

                taskCompletionSource.SetResult();
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                needsCharacter = Player == null,
                objectives = Player == null ? null : RealmObjectiveService.BuildStatus(Player, category)
            });

            taskCompletionSource.SetResult();
        }
    }

    /// <summary>Shared plumbing for the objective write routes, which run on the game loop.</summary>
    public abstract class RealmObjectiveActionRouteHandler : InGameRouteHandler
    {
        protected abstract RealmStandingResult Execute(BTPlayer player, ERealmObjectiveCategory category, string objective);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player == null || await RealmObjectiveRouteHelper.RejectIfUnavailable(c, AccountPrivLevel))
            {
                taskCompletionSource.SetResult();
                return;
            }

            using StreamReader reader = new(c.Request.Body);
            RealmObjectiveActionDto dto = JsonConvert.DeserializeObject<RealmObjectiveActionDto>(await reader.ReadToEndAsync()) ?? new RealmObjectiveActionDto();

            if (!RealmObjectiveRouteHelper.TryParseCategory(dto.category, out ERealmObjectiveCategory category))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Name a category of rvr or pve."
                });

                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<RealmStandingResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (handler, player, category, objective, completionSource) = state;

                try
                {
                    completionSource.SetResult(handler.Execute(player, category, objective));
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (this, Player, category, dto.objective, completionSource));

            RealmStandingResult result = await completionSource.Task;

            await c.Response.WriteAsJsonAsync(new
            {
                success = result.Success,
                message = result.Message,
                error = result.Success ? string.Empty : result.Message,
                objectives = RealmObjectiveService.BuildStatus(Player, category)
            });

            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/realm/objectives/start", "Start a realm objective while the realm has none running")]
    public class PostRealmObjectiveStart : RealmObjectiveActionRouteHandler
    {
        protected override RealmStandingResult Execute(BTPlayer player, ERealmObjectiveCategory category, string objective)
        {
            return RealmObjectiveService.TryStart(player: player, category: category, optionKey: objective);
        }
    }

    [APIRoute(APIMethod.POST, "/realm/objectives/vote", "Vote for the realm objective to follow the one running")]
    public class PostRealmObjectiveVote : RealmObjectiveActionRouteHandler
    {
        protected override RealmStandingResult Execute(BTPlayer player, ERealmObjectiveCategory category, string objective)
        {
            return RealmObjectiveService.TryVote(player: player, category: category, optionKey: objective);
        }
    }
}
