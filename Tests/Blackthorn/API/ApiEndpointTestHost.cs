using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Config;
using DOL.Database;
using DOL.GS.API;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;

namespace DOL.GS.Blackthorn.API
{
    internal sealed class ApiEndpointTestHost : IAsyncDisposable
    {
        private readonly CancellationTokenSource _pumpCancellation = new();
        private readonly WebApplication _app;
        private readonly Task _gameLoopPump;
        private readonly TestTokenResolver _tokenResolver = new();

        private ApiEndpointTestHost(WebApplication app, InMemoryObjectDatabase database)
        {
            _app = app;
            Database = database;
            Client = app.GetTestClient();
            BlackthornWebSocket.TokenResolverOverride = _tokenResolver;
            _gameLoopPump = Task.Run(PumpGameLoopAsync);
        }

        public HttpClient Client { get; }

        public InMemoryObjectDatabase Database { get; }

        public static async Task<ApiEndpointTestHost> StartAsync()
        {
            EnsureGameServerInstance();

            var database = new InMemoryObjectDatabase();
            SetGameServerDatabase(database);
            ResetLfgPostingService();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);

            WebApplication app = builder.Build();
            app.Use(ApiEndpointProfiler.MeasureApiRequest());
            APIRouteMgr.LoadAPIRoutes();
            APIRouteMgr.RegisterRoutes(app);
            await app.StartAsync();

            return new ApiEndpointTestHost(app, database);
        }

        public string SignInAccount(string accountName, BTPlayer player = null, int privLevel = 1)
        {
            string token = $"test-token-{Guid.NewGuid():N}";
            _tokenResolver.Add(token, accountName, player, privLevel);
            return token;
        }

        public HttpRequestMessage CreateJsonRequest(HttpMethod method, string uri, string token, string json)
        {
            var request = new HttpRequestMessage(method, uri)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };
            request.Headers.Add("BT", token);
            return request;
        }

        public async ValueTask DisposeAsync()
        {
            _pumpCancellation.Cancel();

            try
            {
                await _gameLoopPump;
            }
            catch (OperationCanceledException)
            {
            }

            Client.Dispose();
            BlackthornWebSocket.TokenResolverOverride = null;
            await _app.DisposeAsync();
            _pumpCancellation.Dispose();
        }

        private static void EnsureGameServerInstance()
        {
            if (GameServer.Instance != null)
                return;

            FileInfo logConfig = new("./config/logconfig.xml");
            if (!logConfig.Exists)
                ResourceUtil.ExtractResource("logconfig.xml", logConfig.FullName);

            Logging.LoggerManager.Initialize(logConfig.FullName);
            BTFakeServer.CreateInstance();
        }

        private static void SetGameServerDatabase(IObjectDatabase database)
        {
            FieldInfo databaseField = typeof(GameServer).GetField("m_database", BindingFlags.Instance | BindingFlags.NonPublic);
            databaseField?.SetValue(GameServer.Instance, database);
        }

        private static void ResetLfgPostingService()
        {
            FieldInfo instanceField = typeof(LFGPostingService).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
            instanceField?.SetValue(null, null);
        }

        private async Task PumpGameLoopAsync()
        {
            while (!_pumpCancellation.IsCancellationRequested)
            {
                GameLoopService.Instance.ProcessPostedActions();
                await Task.Delay(1, _pumpCancellation.Token);
            }
        }

        private sealed class TestTokenResolver : IBlackthornTokenResolver
        {
            private readonly ConcurrentDictionary<string, TokenState> _tokens = new(StringComparer.Ordinal);

            public void Add(string token, string accountName, BTPlayer player, int privLevel)
            {
                _tokens[token] = new TokenState(accountName.Trim().ToLowerInvariant(), player, privLevel);
            }

            public string GetAccountToken(string accountName)
            {
                if (string.IsNullOrWhiteSpace(accountName))
                    return string.Empty;

                foreach ((string token, TokenState state) in _tokens)
                {
                    if (string.Equals(state.AccountName, accountName.Trim(), StringComparison.OrdinalIgnoreCase))
                        return token;
                }

                return string.Empty;
            }

            public BTPlayer GetPlayerFromToken(string token)
            {
                return _tokens.TryGetValue(token, out TokenState state) ? state.Player : null;
            }

            public bool TryGetCurrentTokenClaims(string token, out BlackthornJwtClaims claims)
            {
                if (_tokens.TryGetValue(token, out TokenState state))
                {
                    claims = new BlackthornJwtClaims(state.AccountName, "api-test", state.PrivLevel);
                    return true;
                }

                claims = null;
                return false;
            }
        }

        private sealed record TokenState(string AccountName, BTPlayer Player, int PrivLevel);
    }
}
