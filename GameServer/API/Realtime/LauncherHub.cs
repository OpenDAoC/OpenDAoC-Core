using BlackthornLauncher;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Reflection;
using System.Threading.Tasks;
using DOL.GS;

namespace DOL.GS.API.Realtime
{
    public sealed class LauncherHub : Hub<ILauncherHubClient>
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task OnConnectedAsync()
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token) || !BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims))
            {
                log.Warn($"SignalR launcher connection rejected for connection '{Context.ConnectionId}' because token resolution failed");
                Context.Abort();
                return;
            }

            LauncherHubConnectionStore.AddConnection(claims.AccountName, token, Context.ConnectionId);
            log.Info($"SignalR launcher connected: account='{claims.AccountName}', connection='{Context.ConnectionId}'");
            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception exception)
        {
            LauncherHubConnectionStore.RemoveConnection(Context.ConnectionId);

            if (exception != null)
            {
                log.Error($"SignalR launcher disconnected with error: connection='{Context.ConnectionId}'", exception);
            }
            else
            {
                log.Info($"SignalR launcher disconnected cleanly: connection='{Context.ConnectionId}'");
            }

            await base.OnDisconnectedAsync(exception);
        }

        public Task SubmitDialogResponse(string responseJson)
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                log.Warn($"SignalR dialog response rejected because token resolution failed for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            DialogResponseHandler.Handle(token, responseJson);
            return Task.CompletedTask;
        }

        private string ResolveToken()
        {
            var httpContext = Context.GetHttpContext();
            if (httpContext == null)
            {
                return string.Empty;
            }

            string accessToken = httpContext.Request.Query["access_token"];
            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                return accessToken;
            }

            string blackthornQueryToken = httpContext.Request.Query["blackthorn-token"];
            if (!string.IsNullOrWhiteSpace(blackthornQueryToken))
            {
                return blackthornQueryToken;
            }

            string blackthornHeaderToken = httpContext.Request.Headers["blackthorn-token"];
            if (!string.IsNullOrWhiteSpace(blackthornHeaderToken))
            {
                return blackthornHeaderToken;
            }

            string authorizationHeader = httpContext.Request.Headers["Authorization"];
            if (!string.IsNullOrWhiteSpace(authorizationHeader) && authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return authorizationHeader.Substring("Bearer ".Length).Trim();
            }

            return string.Empty;
        }
    }
}