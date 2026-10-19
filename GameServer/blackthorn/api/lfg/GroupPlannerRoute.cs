using System;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

[APIRoute(APIMethod.POST, "/lfg/planner", "Shared website, Discord and btgrp planner")]
public sealed class GroupPlannerRoute : PlannerRouteBase { }

public abstract class PlannerRouteBase : InGameRouteHandler
{
    public override bool RequiresPlayerInGame => false;
    protected virtual Task<PlannerCommand> ReadCommand(HttpContext context) => context.Request.ReadFromJsonAsync<PlannerCommand>().AsTask();

    public override async Task HandleRequest(HttpContext context, TaskCompletionSource completion)
    {
        try
        {
            // Never trust an account name or character ID supplied as authentication.
            string token = context.Request.Headers["BT"];
            if (string.IsNullOrWhiteSpace(token) || !BlackthornWebSocket.TryGetCurrentTokenClaims(token, out var claims))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(PlannerResult.Fail("Sign in to your game account."));
                return;
            }
            PlannerCommand command;
            try { command = await ReadCommand(context); }
            catch (System.Text.Json.JsonException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(PlannerResult.Fail("Invalid planner request."));
                return;
            }
            var response = new TaskCompletionSource<PlannerResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                try { state.response.SetResult(GroupPlannerService.Execute(state.AccountName, state.command)); }
                catch (Exception exception) { state.response.SetException(exception); }
            }, (claims.AccountName, command, response));
            await context.Response.WriteAsJsonAsync(await response.Task);
        }
        finally { completion.TrySetResult(); }
    }
}
