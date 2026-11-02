using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.ServerProperties;
using DOL.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace DOL.GS.Network
{
    /// <summary>
    /// Lets the browser client (daoc-blackthorn/play) reach the game port directly. Browsers cannot open TCP sockets, so
    /// each WebSocket on ws://host:websocket_bridge_port/game gets a loopback TCP connection to this server's own game
    /// port and the two are copied into each other byte for byte: binary WebSocket messages carry the same stream the
    /// real client sends. The game server sees an ordinary TCP client (no UDP, so it keeps everything on TCP), and
    /// <see cref="ForwardedAddresses"/> gives it the browser's real address. TLS (wss) is left to a reverse proxy.
    /// </summary>
    public static class WebSocketGameBridge
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private const int BUFFER_SIZE = 8192;

        private static readonly ConcurrentDictionary<string, int> _connectionsPerAddress = new();
        private static WebApplication _app;

        public static bool Start(IPEndPoint gamePort)
        {
            int port = Properties.WEBSOCKET_BRIDGE_PORT;

            if (port <= 0)
                return true;

            try
            {
                WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                // The web API's Kestrel settings (Kestrel__Endpoints__*, ASPNETCORE_URLS) are in the process environment
                // too; the bridge listens on its own port only.
                builder.Configuration.Sources.Clear();
                builder.WebHost.ConfigureKestrel(o => o.ListenAnyIP(port));
                _app = builder.Build();
                _app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
                _app.Map("/game", context => Accept(context, gamePort));
                _app.StartAsync().GetAwaiter().GetResult();

                if (log.IsInfoEnabled)
                    log.Info($"WebSocket game bridge listening on port {port} (ws://*:{port}/game -> {gamePort})");

                return true;
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Could not start the WebSocket game bridge on port {port}", e);

                return false;
            }
        }

        public static void Stop()
        {
            _app?.StopAsync().GetAwaiter().GetResult();
            _app = null;
        }

        private static async Task Accept(HttpContext context, IPEndPoint gamePort)
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (!OriginAllowed(context.Request.Headers.Origin.ToString()))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            string address = ClientAddress(context);

            if (_connectionsPerAddress.AddOrUpdate(address, 1, (_, n) => n + 1) > Math.Max(1, Properties.WEBSOCKET_BRIDGE_MAX_PER_IP))
            {
                Release(address);
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return;
            }

            int loopbackPort = 0;

            try
            {
                using Socket tcp = new(gamePort.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await tcp.ConnectAsync(gamePort);
                loopbackPort = ((IPEndPoint) tcp.LocalEndPoint).Port;
                ForwardedAddresses.Register(loopbackPort, address);

                using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
                using CancellationTokenSource done = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);

                Task up = PumpToGame(ws, tcp, done.Token);
                Task down = PumpToBrowser(tcp, ws, done.Token);
                await Task.WhenAny(up, down);
                done.Cancel();

                try { tcp.Shutdown(SocketShutdown.Both); } catch { }

                if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
                }
            }
            catch (Exception e)
            {
                if (log.IsDebugEnabled)
                    log.Debug($"WebSocket game bridge connection from {address} ended: {e.Message}");
            }
            finally
            {
                if (loopbackPort != 0)
                    ForwardedAddresses.Unregister(loopbackPort);

                Release(address);
            }
        }

        private static async Task PumpToGame(WebSocket ws, Socket tcp, CancellationToken token)
        {
            byte[] buffer = new byte[BUFFER_SIZE];

            while (!token.IsCancellationRequested)
            {
                WebSocketReceiveResult result = await ws.ReceiveAsync(buffer, token);

                if (result.MessageType == WebSocketMessageType.Close)
                    return;

                // Text frames are not part of the protocol.
                if (result.MessageType != WebSocketMessageType.Binary)
                    return;

                int sent = 0;

                while (sent < result.Count)
                    sent += await tcp.SendAsync(buffer.AsMemory(sent, result.Count - sent), SocketFlags.None, token);
            }
        }

        private static async Task PumpToBrowser(Socket tcp, WebSocket ws, CancellationToken token)
        {
            byte[] buffer = new byte[BUFFER_SIZE];

            while (!token.IsCancellationRequested)
            {
                int received = await tcp.ReceiveAsync(buffer, SocketFlags.None, token);

                if (received <= 0)
                    return;

                await ws.SendAsync(buffer.AsMemory(0, received), WebSocketMessageType.Binary, true, token);
            }
        }

        private static bool OriginAllowed(string origin)
        {
            string allowed = Properties.WEBSOCKET_BRIDGE_ORIGINS;

            if (string.IsNullOrWhiteSpace(allowed))
                return true;

            return allowed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(o => string.Equals(o.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase));
        }

        // Behind a reverse proxy on this machine (the one that terminates wss) the browser's address is in X-Forwarded-For;
        // the header is only trusted from loopback, so a remote browser cannot pick its own address.
        private static string ClientAddress(HttpContext context)
        {
            IPAddress remote = context.Connection.RemoteIpAddress;

            if (remote != null && IPAddress.IsLoopback(remote))
            {
                string forwarded = context.Request.Headers["X-Forwarded-For"].ToString().Split(',')[0].Trim();

                if (IPAddress.TryParse(forwarded, out IPAddress parsed))
                    return parsed.ToString();
            }

            if (remote != null && remote.IsIPv4MappedToIPv6)
                remote = remote.MapToIPv4();

            return remote?.ToString() ?? "unknown";
        }

        private static void Release(string address)
        {
            if (_connectionsPerAddress.AddOrUpdate(address, 0, (_, n) => n - 1) <= 0)
                _connectionsPerAddress.TryRemove(address, out _);
        }
    }
}
