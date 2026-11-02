using BlackthornLauncher;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Linq;
using Blackthorn.GS;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.API.Realtime
{
    public sealed class LauncherHub : Hub<ILauncherHubClient>
    {
        private const string MiniMenuToggleHiddenMessage = "To re-open Blackthorn's Mini Menu at any time, use the /bto command";
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task OnConnectedAsync()
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token) || !BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims))
            {
                log.Warn($"SignalR launcher connection rejected for connection '{Context.ConnectionId}' because token resolution failed: {DescribeTokenResolutionFailure(token)}");
                Context.Abort();
                return;
            }

            LauncherHubConnectionStore.TrackContext(Context);
            LauncherHubConnectionStore.AddConnection(claims.AccountName, token, Context.ConnectionId);
            log.Debug($"SignalR launcher connected: account='{claims.AccountName}', connection='{Context.ConnectionId}', userAgent='{Context.GetHttpContext()?.Request?.Headers["User-Agent"].ToString()}', remoteIp='{Context.GetHttpContext()?.Connection?.RemoteIpAddress}', totalConnections={LauncherHubConnectionStore.CountConnections()}");
            LauncherQueueService.Instance.NotifyLauncherConnected(claims.AccountName, token, claims.PrivLevel);
            await base.OnConnectedAsync();
        }

        public async Task RefreshQueueState()
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token) ||
                !BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims))
            {
                log.Warn($"SignalR queue refresh rejected because token resolution failed for connection '{Context.ConnectionId}'");
                return;
            }

            LauncherHubConnectionStore.AddConnection(claims.AccountName, token, Context.ConnectionId);
            QueueStateUpdateMessage snapshot = LauncherQueueService.Instance.RefreshLauncherQueueState(claims.AccountName, token);
            await Clients.Caller.QueueStateUpdated(snapshot);
        }

        public override async Task OnDisconnectedAsync(Exception exception)
        {
            var snapshot = LauncherHubConnectionStore.DescribeConnection(Context.ConnectionId);
            LauncherHubConnectionStore.RemoveConnection(Context.ConnectionId);

            if (exception != null)
            {
                log.Warn($"SignalR launcher disconnected with error: connection='{Context.ConnectionId}', snapshot={snapshot}, totalConnections={LauncherHubConnectionStore.CountConnections()}", exception);
            }
            else
            {
                log.Info($"SignalR launcher disconnected cleanly: connection='{Context.ConnectionId}', snapshot={snapshot}, totalConnections={LauncherHubConnectionStore.CountConnections()}");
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

        public Task SendChatMessage(LauncherChatSendRequest request)
        {
            if (!Properties.ENABLE_BTCHAT)
            {
                log.Warn($"SignalR chat message rejected because BTChat is disabled for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                log.Warn($"SignalR chat message rejected because token resolution failed for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            if (!LauncherChatBridge.SendFromLauncher(token, request, out string error))
            {
                log.Warn($"SignalR chat message rejected for connection '{Context.ConnectionId}': {error}");
            }

            return Task.CompletedTask;
        }

        public Task SendCommandCenterCommand(CommandCenterCommandRequest request)
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                log.Warn($"SignalR command center command rejected because token resolution failed for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            if (!CommandCenterBridge.SendCommand(token, request?.Command, out string error))
            {
                log.Warn($"SignalR command center command rejected for connection '{Context.ConnectionId}': {error}");
            }

            return Task.CompletedTask;
        }

        public Task SendMapPing(LauncherMapPingRequest request)
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token) ||
                !BlackthornWebSocket.TokenXPlayer.TryGetValue(token, out BTPlayer player) ||
                player == null ||
                request == null ||
                !TryResolvePingZoneId(request.ZoneId, out ushort pingZoneId))
            {
                log.Warn($"SignalR map ping rejected because request resolution failed for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            var marker = new BTUIMapMarker
            {
                id = $"group-map-ping-{player.Name}-{Guid.NewGuid():N}",
                name = string.IsNullOrWhiteSpace(player.Name) ? "Group Ping" : $"{player.Name}'s Ping",
                type = EMapMarkerType.MapPing.GetStringValue(),
                x = request.X,
                y = request.Y,
                z = request.Z,
                zoneId = pingZoneId,
                metadata = new
                {
                    sender = player.Name,
                    expiresAt = DateTime.UtcNow.AddSeconds(15).ToString("O")
                }
            };

            var recipients = player.Group != null
                ? player.Group.GetPlayersInTheGroup().OfType<BTPlayer>().ToList()
                : new[] { player }.ToList();

            foreach (BTPlayer recipient in recipients)
            {
                recipient.WebSocket?.SendUpdateMapObjects(new System.Collections.Generic.List<BTUIMapMarker> { marker });
            }

            return Task.CompletedTask;
        }

        private static bool TryResolvePingZoneId(int? requestedZoneId, out ushort zoneId)
        {
            zoneId = 0;

            if (!requestedZoneId.HasValue || requestedZoneId.Value < ushort.MinValue || requestedZoneId.Value > ushort.MaxValue)
            {
                return false;
            }

            ushort candidate = (ushort)requestedZoneId.Value;

            if (!WorldMgr.Zones.TryGetValue(candidate, out Zone zone) || zone == null)
            {
                return false;
            }

            zoneId = candidate;
            return true;
        }

        public Task SetWindowOpen(LauncherWindowStateRequest request)
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token) ||
                !BlackthornWebSocket.TryGetCurrentTokenClaims(token, out _) ||
                request == null ||
                string.IsNullOrWhiteSpace(request.WindowName))
            {
                log.Warn($"SignalR window state update rejected because request resolution failed for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            log.Debug($"SignalR window state update: connection='{Context.ConnectionId}', window='{request.WindowName}', isOpen={request.IsOpen}");
            LauncherHubConnectionStore.SetWindowOpen(Context.ConnectionId, request.WindowName, request.IsOpen);

            if (request.IsOpen &&
                IsMapWindow(request.WindowName) &&
                BlackthornWebSocket.GetPlayerFromToken(token) is BTPlayer player &&
                player.WebSocket != null)
            {
                player.WebSocket.SendAllMapObjects();
            }

            return Task.CompletedTask;
        }

        private static bool IsMapWindow(string windowName)
        {
            string normalizedWindowName = windowName?.Trim();
            return string.Equals(normalizedWindowName, "Map", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(normalizedWindowName, "RealmWarMap", StringComparison.OrdinalIgnoreCase);
        }

        public Task NotifyMiniMenuToggleHidden()
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token) ||
                !BlackthornWebSocket.TokenXPlayer.TryGetValue(token, out BTPlayer player) ||
                player == null)
            {
                log.Warn($"SignalR mini menu hide reminder rejected because token/player resolution failed for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            player.Out.SendMessage(MiniMenuToggleHiddenMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return Task.CompletedTask;
        }

        public Task NotifyNameplateDistanceApplied(NameplateDistanceAppliedRequest request)
        {
            string token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token) ||
                !BlackthornWebSocket.TokenXPlayer.TryGetValue(token, out BTPlayer player) ||
                player == null)
            {
                log.Warn($"SignalR nameplate distance applied notification rejected because token resolution failed for connection '{Context.ConnectionId}'");
                return Task.CompletedTask;
            }

            player.PlayerObjectCache.Clear();
            log.Info($"SignalR nameplate distance applied: player='{player.Name}', monsterRange={request?.MonsterRange}");
            return Task.CompletedTask;
        }

        public Task<LiveSpecSwapReply> AcknowledgeLiveSpecSwap(string swapId, string phase)
        {
            string token = ResolveToken();
            if (!BlackthornWebSocket.TryGetCurrentTokenClaims(token, out var claims))
                throw new HubException("Your launcher session has expired.");
            var result = new TaskCompletionSource<LiveSpecSwapReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(_ =>
            {
                try
                {
                    if (!BlackthornWebSocket.TokenXPlayer.TryGetValue(token, out BTPlayer player) ||
                        player?.Client?.ClientState != GameClient.eClientState.Playing ||
                        player.ObjectState != GameObject.eObjectState.Active || player.Client.Player != player ||
                        !string.Equals(player.Client.Account.Name, claims.AccountName, StringComparison.OrdinalIgnoreCase))
                        throw new HubException("The character is no longer in game.");
                    result.SetResult(LiveSpecSwapService.Acknowledge(player, swapId, phase));
                }
                catch (Exception exception) { result.SetException(exception); }
            }, 0);
            return result.Task;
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

        private static string DescribeTokenResolutionFailure(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return "token=empty";
            }

            if (!BlackthornJwtHelper.TryDecode(token, out BlackthornJwtClaims claims, out string error))
            {
                return $"token=unreadable ({error})";
            }

            string currentToken = BlackthornWebSocket.GetAccountToken(claims.AccountName);
            return $"account='{claims.AccountName}', tokenIsCurrent={string.Equals(currentToken, token, StringComparison.Ordinal)}, hasCurrentToken={!string.IsNullOrWhiteSpace(currentToken)}";
        }
    }

    public sealed class LauncherWindowStateRequest
    {
        public string WindowName { get; set; }
        public bool IsOpen { get; set; }
    }

    public sealed class CommandCenterCommandRequest
    {
        public string Command { get; set; }
    }

    public sealed class LauncherMapPingRequest
    {
        public int? ZoneId { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
    }

    public sealed class NameplateDistanceAppliedRequest
    {
        public int MonsterRange { get; set; }
    }
}
