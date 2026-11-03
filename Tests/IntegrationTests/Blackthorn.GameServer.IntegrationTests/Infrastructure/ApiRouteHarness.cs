using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Blackthorn.GameLab;
using BlackthornLauncher;
using DOL.GS;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace Blackthorn.GameServer.IntegrationTests.Infrastructure;

/// <summary>
/// Calls API route handlers directly against a GameLab world: signs players in through a token
/// override and pumps the manual game loop until the handler (and anything it posted) finishes.
/// </summary>
internal sealed class ApiRouteHarness : IBlackthornTokenResolver, IDisposable
{
    private readonly GameLabWorld _game;
    private readonly IBlackthornTokenResolver? _previousResolver;
    private readonly ConcurrentDictionary<string, (BTPlayer Player, int PrivLevel)> _tokens = new(StringComparer.Ordinal);

    public ApiRouteHarness(GameLabWorld game)
    {
        _game = game;
        _previousResolver = BlackthornWebSocket.TokenResolverOverride;
        BlackthornWebSocket.TokenResolverOverride = this;
    }

    public string SignIn(GameLabPlayer player)
    {
        BTPlayer btPlayer = (BTPlayer)player.Value;
        string token = $"gamelab-token-{Guid.NewGuid():N}";
        _tokens[token] = (btPlayer, (int)btPlayer.Client.Account.PrivLevel);
        return token;
    }

    /// <summary>Runs one request to completion.</summary>
    public ApiRouteResponse Invoke(IAPIRouteHandler handler, string token, string json)
        => InvokeConcurrently(new[] { (handler, token, json) })[0];

    /// <summary>
    /// Starts every request at once (released together by a barrier), then pumps the game loop until
    /// all of them have answered.
    /// </summary>
    public ApiRouteResponse[] InvokeConcurrently(IReadOnlyList<(IAPIRouteHandler Handler, string Token, string Json)> requests)
    {
        var contexts = new DefaultHttpContext[requests.Count];
        var tasks = new Task[requests.Count];
        using var start = new Barrier(requests.Count);

        for (int i = 0; i < requests.Count; i++)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = "POST";
            context.Request.Headers["BT"] = requests[i].Token;
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(requests[i].Json));
            context.Response.Body = new MemoryStream();
            contexts[i] = context;

            IAPIRouteHandler handler = requests[i].Handler;
            tasks[i] = Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                handler.HandleRequest(context, new TaskCompletionSource()).GetAwaiter().GetResult();
            }, TaskCreationOptions.LongRunning);
        }

        // Give every request time to reach its GameLoopService.Post before the first tick, so posted
        // actions from one burst run in the same (parallel) tick.
        Thread.Sleep(200);
        Stopwatch timeout = Stopwatch.StartNew();
        while (!Task.WhenAll(tasks).IsCompleted)
        {
            if (timeout.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException("An API route did not finish.");
            _game.AdvanceBy(TimeSpan.FromMilliseconds(50));
            Thread.Sleep(5);
        }

        Task.WhenAll(tasks).GetAwaiter().GetResult();
        return contexts.Select(ToResponse).ToArray();
    }

    private static ApiRouteResponse ToResponse(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        string body = new StreamReader(context.Response.Body).ReadToEnd();
        return new ApiRouteResponse(context.Response.StatusCode, body);
    }

    public string GetAccountToken(string accountName)
    {
        foreach ((string token, (BTPlayer player, int _)) in _tokens)
        {
            if (string.Equals(player.Client.Account.Name, accountName, StringComparison.OrdinalIgnoreCase))
                return token;
        }
        return string.Empty;
    }

    public BTPlayer GetPlayerFromToken(string token)
        => _tokens.TryGetValue(token, out var state) ? state.Player : null!;

    public bool TryGetCurrentTokenClaims(string token, out BlackthornJwtClaims claims)
    {
        if (_tokens.TryGetValue(token, out var state))
        {
            claims = new BlackthornJwtClaims(state.Player.Client.Account.Name, "gamelab", state.PrivLevel);
            return true;
        }

        claims = null!;
        return false;
    }

    public void Dispose() => BlackthornWebSocket.TokenResolverOverride = _previousResolver;
}

internal sealed record ApiRouteResponse(int StatusCode, string Body)
{
    public JsonElement Json => JsonDocument.Parse(string.IsNullOrEmpty(Body) ? "{}" : Body).RootElement;

    public bool Success => Json.TryGetProperty("success", out JsonElement success) && success.ValueKind == JsonValueKind.True;

    public string? Error => Json.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
}
