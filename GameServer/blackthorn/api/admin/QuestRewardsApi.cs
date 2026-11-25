using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Blackthorn.GS.QuestDirector;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

/// <summary>How a Quest Director quest's experience reward is set.</summary>
internal static class QuestRewardKinds
{
    public static string Of(QuestDirectorDefinition quest) =>
        QuestDirectorRewardCalculator.UsesEpicExperience(quest) ? "epic"
        : quest.Rewards.AutoExperience ? "auto"
        : "fixed";

    public static object Levels(QuestDirectorDefinition quest) =>
        QuestDirectorRewardCalculator.ExperienceByLevel(quest)
            .Select(level => new { level = level.Level, experience = level.Experience, shareOfLevel = Math.Round(level.ShareOfLevel, 4) })
            .ToList();
}

/// <summary>
/// Every loaded Quest Director quest's rewards as players get them: how the experience is set
/// (auto, epic or fixed), the work units an auto quest was priced from, and the experience by
/// finishing level. The loaded prices, nothing recalculated.
/// </summary>
[APIRoute(APIMethod.GET, "/admin/quests/rewards", "List Quest Director quest rewards: kind, work units and experience by level")]
public sealed class GetQuestRewards : AdminRouteHandler
{
    public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        await base.HandleRequest(c, taskCompletionSource);
        if (c.Response.StatusCode != StatusCodes.Status200OK) return;

        string kind = c.Request.Query["kind"].ToString();
        var quests = QuestDirectorRegistry.Definitions
            .Where(quest => string.IsNullOrEmpty(kind) || string.Equals(QuestRewardKinds.Of(quest), kind, StringComparison.OrdinalIgnoreCase))
            .OrderBy(quest => quest.MinLevel)
            .ThenBy(quest => quest.Id, StringComparer.OrdinalIgnoreCase)
            .Select(quest => new
            {
                id = quest.Id,
                name = quest.Name,
                minLevel = quest.MinLevel,
                maxLevel = quest.MaxLevel,
                kind = QuestRewardKinds.Of(quest),
                units = Math.Round(quest.Rewards.AutoUnits, 2),
                fightUnits = Math.Round(quest.Rewards.AutoFightUnits, 2),
                experience = quest.Rewards.Experience,
                money = quest.Rewards.Money,
                byLevel = QuestRewardKinds.Levels(quest),
            })
            .ToList();
        await c.Response.WriteAsJsonAsync(new { success = true, count = quests.Count, quests });
    }
}

/// <summary>
/// One quest's reward worked out again step by step: each step's work and fighting, the /travel
/// time to it, the cap and the experience by finishing level, as /questdirector rewards shows it.
/// </summary>
[APIRoute(APIMethod.GET, "/admin/quests/rewards/{questId}", "Show how a Quest Director quest's reward is priced, step by step")]
public sealed class GetQuestRewardBreakdown : AdminRouteHandler
{
    public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        await base.HandleRequest(c, taskCompletionSource);
        if (c.Response.StatusCode != StatusCodes.Status200OK) return;

        string questId = c.Request.RouteValues["questId"]?.ToString()?.Trim();
        if (string.IsNullOrEmpty(questId) || !QuestDirectorRegistry.TryGet(questId, out QuestDirectorDefinition quest))
        {
            c.Response.StatusCode = StatusCodes.Status404NotFound;
            await c.Response.WriteAsJsonAsync(new { success = false, error = "No Quest Director quest with that id." });
            return;
        }

        // The calculator reads NPCs, mobs and the travel network: run it on the game loop like the GM command.
        var completion = new TaskCompletionSource<QuestDirectorRewardCalculator.Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        GameLoopService.Instance.Post(_ =>
        {
            try { completion.SetResult(QuestDirectorRewardCalculator.Calculate(quest)); }
            catch (Exception exception) { completion.SetException(exception); }
        }, 0);
        QuestDirectorRewardCalculator.Result result = await completion.Task;

        await c.Response.WriteAsJsonAsync(new
        {
            success = true,
            quest = new
            {
                id = quest.Id,
                name = quest.Name,
                minLevel = quest.MinLevel,
                maxLevel = quest.MaxLevel,
                kind = QuestRewardKinds.Of(quest),
                experience = quest.Rewards.Experience,
                money = quest.Rewards.Money,
                byLevel = QuestRewardKinds.Levels(quest),
            },
            // What the calculator makes of the quest now; an auto quest pays this (fixed and epic quests ignore it).
            calculated = new
            {
                level = result.Level,
                workUnits = Math.Round(result.WorkUnits, 2),
                fightUnits = Math.Round(result.FightUnits, 2),
                travelUnits = Math.Round(result.TravelUnits, 2),
                travelMinutes = Math.Round(result.TravelSeconds / 60, 1),
                group = result.Group,
                units = Math.Round(result.Units, 2),
                capShareOfLevel = Math.Round(result.CapShare, 4),
                experience = result.Experience,
                money = result.Money,
                steps = result.Steps.Select(step => new
                {
                    id = step.StepId,
                    units = Math.Round(step.Units, 2),
                    fightUnits = Math.Round(step.FightUnits, 2),
                    travelUnits = Math.Round(step.TravelUnits, 2),
                    travelSeconds = Math.Round(step.TravelSeconds),
                    objectives = step.Objectives,
                }),
                lines = result.Lines,
            },
        });
    }
}
