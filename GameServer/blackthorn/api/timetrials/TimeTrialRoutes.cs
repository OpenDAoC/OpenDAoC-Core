using System;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/time-trials/current", "Get the current Time Trial for the logged-in player realm")]
    public class GetCurrentTimeTrialRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            TimeTrialDefinition definition = TimeTrialService.Instance.GetCurrentTrial(Player.Realm);
            if (definition == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "No Time Trial available for this realm", supportedTypes = TimeTrialRules.SupportedObjectives });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                supportedTypes = TimeTrialRules.SupportedObjectives,
                trials = TimeTrialService.Instance.GetCurrentTrials(Player.Realm),
                trial = new
                {
                    definitionId = definition.DefinitionId,
                    startsAtUtc = definition.StartsAtUtc == DateTime.MinValue ? (DateTime?)null : definition.StartsAtUtc,
                    endsAtUtc = definition.EndsAtUtc == DateTime.MinValue ? (DateTime?)null : definition.EndsAtUtc,
                    displayName = definition.DisplayName,
                    realm = definition.Realm.ToString(),
                    sourceRegionId = definition.SourceRegionId,
                    sourceZoneId = definition.SourceZoneId,
                    objectiveType = definition.ObjectiveType,
                    mobLevelBonus = definition.Rules.MobLevelBonus,
                    meleeCleaveRadius = definition.MeleeCleaveRadius,
                    missingMobPenaltySeconds = definition.Rules.MissingMobPenaltySeconds,
                    rulesetKey = definition.RulesetKey,
                    rulesetJson = definition.RulesetJson
                }
            });
        }
    }

    [APIRoute(APIMethod.GET, "/time-trials/window", "Get the Time Trial Guide window: this week's trials and group readiness")]
    public class GetTimeTrialWindowRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            await c.Response.WriteAsJsonAsync(TimeTrialWindowSnapshot.Build(Player));
        }
    }

    [APIRoute(APIMethod.GET, "/time-trials/leaderboard", "Get a Time Trial leaderboard")]
    public class GetTimeTrialLeaderboardRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            string definitionId = c.Request.Query["definitionId"];
            int limit = 10;
            int.TryParse(c.Request.Query["limit"], out limit);

            TimeTrialDefinition current = TimeTrialService.Instance.GetCurrentTrial(Player.Realm);
            if (string.IsNullOrWhiteSpace(definitionId))
                definitionId = current?.DefinitionId;

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                definitionId,
                entries = TimeTrialService.Instance.GetLeaderboard(definitionId, limit)
            });
        }
    }

    [APIRoute(APIMethod.POST, "/time-trials/return", "Return to your running Time Trial")]
    public class ReturnToTimeTrialRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            (bool success, string message) = await TimeTrialService.Instance.ReturnToTrialOnGameLoop(Player);
            await c.Response.WriteAsJsonAsync(new { success, message });
        }
    }

    [APIRoute(APIMethod.POST, "/time-trials/start", "Start the current Time Trial")]
    public class StartTimeTrialRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            (bool success, string message) = await TimeTrialService.Instance.StartSelectedTrialOnGameLoop(Player, c.Request.Query["definitionId"]);
            await c.Response.WriteAsJsonAsync(new
            {
                success,
                message
            });
        }
    }
}
