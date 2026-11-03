using System;
using System.IO;
using System.Threading.Tasks;
using Discord;
using Discord.Rest;
using DOL.GS.API;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

// Only the authenticated Markjacobs relay can supply the application's public key.
[APIRoute(APIMethod.POST, "/discord/planner-interaction", "Handle planner interactions relayed by Markjacobs")]
public sealed class DiscordPlannerInteractionRoute : IAPIRouteHandler
{
    private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(DiscordPlannerInteractionRoute));

    private static readonly Lazy<Task<DiscordRestClient>> Client = new(CreateClientAsync);

    private static async Task<DiscordRestClient> CreateClientAsync()
    {
        var client = new DiscordRestClient();
        try { await client.LoginAsync(TokenType.Bot, Properties.DISCORD_BOT_TOKEN); return client; }
        catch { client.Dispose(); throw; }
    }

    public async Task HandleRequest(HttpContext context, TaskCompletionSource completion)
    {
        try
        {
            if (string.IsNullOrEmpty(Properties.BTAPI_KEY) ||
                context.Request.Headers["BTAPI_KEY"] != Properties.BTAPI_KEY)
            {
                context.Response.StatusCode = 401;
                return;
            }
            if (context.Request.ContentLength > 65536) { context.Response.StatusCode = 413; return; }
            string timestamp = context.Request.Headers["X-Signature-Timestamp"];
            if (!long.TryParse(timestamp, out var seconds) ||
                seconds < DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 300 ||
                seconds > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300)
            { context.Response.StatusCode = 401; return; }
            using var reader = new StreamReader(context.Request.Body);
            string body = await reader.ReadToEndAsync();
            if (body.Length > 65536) { context.Response.StatusCode = 413; return; }
            var client = await Client.Value;
            {
                RestInteraction interaction;
                try
                {
                    interaction = await client.ParseHttpInteractionAsync(
                        context.Request.Headers["X-Discord-Public-Key"],
                        context.Request.Headers["X-Signature-Ed25519"], timestamp, body);
                }
                catch (BadSignatureException) { context.Response.StatusCode = 401; return; }
                bool supported = interaction is ISlashCommandInteraction slash &&
                    (slash.Data.Name == "btgrp" || slash.Data.Name == "grp") ||
                    interaction is IComponentInteraction component &&
                    component.Data.CustomId.StartsWith("btplan:", StringComparison.Ordinal);
                if (!supported) { context.Response.StatusCode = 400; return; }
                string acknowledgement = interaction.Defer(ephemeral: true);
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(acknowledgement);
                await context.Response.CompleteAsync();
                // Discord must receive the acknowledgement before any follow-up is posted.
                _ = ProcessAsync(interaction);
            }
        }
        finally { completion.TrySetResult(); }
    }

    private static async Task ProcessAsync(RestInteraction interaction)
    {
        try { await DiscordGroupPlanner.HandleHttpAsync(interaction); }
        catch (Exception exception) { Log.Error("Discord planner relay failed", exception); }
    }
}
