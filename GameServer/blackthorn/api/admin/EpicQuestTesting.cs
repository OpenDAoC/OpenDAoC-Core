using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Blackthorn.GS.QuestDirector;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

[APIRoute(APIMethod.GET, "/admin/quests/epic", "List loaded epic quest definitions for testing")]
public sealed class GetEpicQuestTestingCatalogue : AdminRouteHandler
{
    public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        await base.HandleRequest(c, taskCompletionSource);
        if (c.Response.StatusCode != StatusCodes.Status200OK) return;
        List<QuestDirectorDefinition> quests = new();
        foreach (var definition in QuestDirectorRegistry.Definitions)
            if (QuestDirectorNavigationService.IsEpicQuest(definition)) quests.Add(definition);
        quests.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
        await c.Response.WriteAsJsonAsync(new { success = true, quests });
    }
}

[APIRoute(APIMethod.POST, "/admin/quests/epic/position", "Position an online player at an epic quest step")]
public sealed class PositionEpicQuestTestingPlayer : AdminRouteHandler
{
    public sealed record Request(string PlayerName, string QuestId, string StepId, Dictionary<string, string> Variables = null);

    public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        await base.HandleRequest(c, taskCompletionSource);
        if (c.Response.StatusCode != StatusCodes.Status200OK) return;
        Request request;
        try { request = await c.Request.ReadFromJsonAsync<Request>(); }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or InvalidOperationException)
        {
            c.Response.StatusCode = 400;
            await c.Response.WriteAsJsonAsync(new { success = false, error = "A JSON request body is required." });
            return;
        }
        if (request == null || string.IsNullOrWhiteSpace(request.PlayerName) || string.IsNullOrWhiteSpace(request.QuestId) || string.IsNullOrWhiteSpace(request.StepId))
        {
            c.Response.StatusCode = 400;
            await c.Response.WriteAsJsonAsync(new { success = false, error = "playerName, questId and stepId are required." });
            return;
        }
        var completion = new TaskCompletionSource<(int Status, object Body)>(TaskCreationOptions.RunContinuationsAsynchronously);
        GameLoopService.Instance.Post(_ =>
        {
            try
            {
                var player = ClientService.Instance.GetPlayerByExactName(request.PlayerName.Trim());
                if (player?.Client?.IsPlaying != true || player.DBCharacter == null)
                    completion.SetResult((404, new { success = false, error = "Player must be online and playing." }));
                else
                    completion.SetResult((200, new { success = true, result = QuestDirectorTestingService.Position(player,
                        request.QuestId.Trim(), request.StepId.Trim(), request.Variables) }));
            }
            catch (ArgumentException ex) { completion.SetResult((400, new { success = false, error = ex.Message })); }
            catch (Exception ex) { completion.SetException(ex); }
        }, 0);
        var result = await completion.Task;
        c.Response.StatusCode = result.Status;
        await c.Response.WriteAsJsonAsync(result.Body);
    }
}
