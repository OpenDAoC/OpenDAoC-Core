using BlackthornLauncher;
using DOL.Events;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace DOL.GS
{
    public class BTWebSocketServer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static HttpListener _listener;

        public static async Task StartWebSocketServer()
        {
            _listener = new HttpListener();
            if (System.IO.File.Exists("local.txt"))
            {
                _listener.Prefixes.Add("http://localhost:5001/"); // Change the URL as needed
            } else
            {

                _listener.Prefixes.Add("http://*:5001/"); // Change the URL as needed
            }
            _listener.Start();

            Console.WriteLine("WebSocket server is running...");

            while (true)
            {
                HttpListenerContext context = await _listener.GetContextAsync();
                if (context.Request.IsWebSocketRequest)
                {
                    _ = ProcessWebSocketRequest(context); // Fire and forget with proper async Task
                }
                else
                {
                    context.Response.StatusCode = 400;
                    context.Response.Close();
                }
            }
        }

        static async Task ProcessWebSocketRequest(HttpListenerContext context)
        {
            WebSocket webSocket = null;
            string token = null;
            try
            {
                log.Info("ProcessWebSocketRequest");
                WebSocketContext webSocketContext = await context.AcceptWebSocketAsync(null);
                webSocket = webSocketContext.WebSocket;
                
                // Try to get token from headers first, then from query string
                string blackthornToken = webSocketContext.Headers["blackthorn-token"];
                if (string.IsNullOrEmpty(blackthornToken))
                {
                    var query = context.Request.Url.Query;
                    if (!string.IsNullOrEmpty(query))
                    {
                        var queryParams = System.Web.HttpUtility.ParseQueryString(query);
                        blackthornToken = queryParams["token"] ?? queryParams["blackthorn-token"];
                    }
                }
                
                token = blackthornToken;
                CustomWebSocketState customState = new CustomWebSocketState(webSocket);
                customState.Token = blackthornToken;

                if (!string.IsNullOrEmpty(blackthornToken))
                {
                    AllOpenSockets.TryAdd(blackthornToken, webSocket);
                    _sendSemaphores.TryAdd(blackthornToken, new SemaphoreSlim(1, 1));
                }

                // Handle WebSocket communication here
                await HandleWebSocketCommunication(customState);
                
                // Update token from state in case it changed during communication
                token = customState.Token;
                
            }
            catch (Exception ex)
            {
                log.Error($"Error in ProcessWebSocketRequest: {ex.Message}");
            }
            finally
            {
                // Ensure cleanup happens regardless of how we exit
                CleanupWebSocket(webSocket, token);
            }
        }

        static void CleanupWebSocket(WebSocket webSocket, string token)
        {
            try
            {
                if (webSocket != null && webSocket.State != WebSocketState.Closed && webSocket.State != WebSocketState.Aborted)
                {
                    webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Connection closed", CancellationToken.None).Wait(1000);
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error closing WebSocket: {ex.Message}");
            }
            finally
            {
                // Dispose of the WebSocket to free unmanaged resources
                try
                {
                    webSocket?.Dispose();
                }
                catch (Exception ex)
                {
                    log.Error($"Error disposing WebSocket: {ex.Message}");
                }
            }

            // Clean up from AllOpenSockets dictionary
            if (!string.IsNullOrEmpty(token))
            {
                AllOpenSockets.TryRemove(token, out _);
                if (_sendSemaphores.TryRemove(token, out var semaphore))
                {
                    semaphore.Dispose();
                }
            }
            else if (webSocket != null)
            {
                // If token is null, find and remove by WebSocket reference
                var keyToRemove = AllOpenSockets.FirstOrDefault(kvp => kvp.Value == webSocket).Key;
                if (!string.IsNullOrEmpty(keyToRemove))
                {
                    AllOpenSockets.TryRemove(keyToRemove, out _);
                    if (_sendSemaphores.TryRemove(keyToRemove, out var semaphore))
                    {
                        semaphore.Dispose();
                    }
                    token = keyToRemove; // Set token for AccountTokens cleanup below
                }
            }

            // Clean up from AccountTokens dictionary - only if game client is also gone
            if (!string.IsNullOrEmpty(token))
            {
                var accountsToRemove = BlackthornLauncher.BlackthornWebSocket.AccountTokens
                    .Where(kvp => kvp.Value == token)
                    .Select(kvp => kvp.Key)
                    .ToList();

                bool anyGameClientActive = false;
                foreach (var account in accountsToRemove)
                {
                    if (ClientService.Instance.GetClientFromAccountName(account) != null)
                    {
                        // Game client still active - preserve token so REST API calls keep working
                        log.Debug($"WebSocket closed for {account} but game client still active - preserving token");
                        anyGameClientActive = true;
                    }
                    else
                    {
                        BlackthornLauncher.BlackthornWebSocket.AccountTokens.TryRemove(account, out _);
                        log.Info($"Removed account token for {account} on WebSocket close");
                    }
                }

                if (!anyGameClientActive)
                {
                    // Clean up from TokenXAccount and TokenXPlayer dictionaries
                    BlackthornLauncher.BlackthornWebSocket.TokenXAccount.TryRemove(token, out _);
                    BlackthornLauncher.BlackthornWebSocket.TokenXPlayer.TryRemove(token, out _);
                }
            }
        }
        public static ConcurrentDictionary<string, WebSocket> AllOpenSockets = new ConcurrentDictionary<string, WebSocket>();
        private static ConcurrentDictionary<string, SemaphoreSlim> _sendSemaphores = new ConcurrentDictionary<string, SemaphoreSlim>();
        static Dictionary<BTWebSocketMessageType, WebSocketMessageHandler> handlers = new Dictionary<BTWebSocketMessageType, WebSocketMessageHandler>()
        {
            { BTWebSocketMessageType.Login, new WebSocketMessageHandler_Login() },
            { BTWebSocketMessageType.Dialog, new DialogResponseHandler() },
        };
        static async Task HandleWebSocketCommunication(CustomWebSocketState state)
        {
            var webSocket = state.WebSocket;
            string currentToken = state.Token;
            
            byte[] buffer = ArrayPool<byte>.Shared.Rent(4096);
            try
            {
                while (webSocket.State == WebSocketState.Open)
                {
                    // CleanupWebSocket(webSocket, currentToken);
                    //  return;
                    WebSocketReceiveResult result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        string message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        //log.Info($"WS Message {message}");
                        WebSocketBaseMessage baseMessage = JsonConvert.DeserializeObject<WebSocketBaseMessage>(message);
                        if (baseMessage.Type.ToString() == "99")
                        {
                            //log.Info($"Ping received");
                            byte[] bytesToSend = Encoding.UTF8.GetBytes("pong");
                            await webSocket.SendAsync(new ArraySegment<byte>(bytesToSend, 0, bytesToSend.Length), WebSocketMessageType.Text, true, CancellationToken.None);
                        }
                        else if (handlers.ContainsKey(baseMessage.Type))
                        {
                            WebSocketMessageHandler handler = handlers[baseMessage.Type];
                            try
                            {
                                string toSend = handler.Handle(webSocket, baseMessage.Data);
                                if (handler is WebSocketMessageHandler_Login && toSend != null)
                                {
                                    // Update token mapping in dictionary
                                    if (!string.IsNullOrEmpty(currentToken))
                                    {
                                        AllOpenSockets.TryRemove(currentToken, out _);
                                        if (_sendSemaphores.TryRemove(currentToken, out var oldSemaphore))
                                        {
                                            oldSemaphore.Dispose();
                                        }
                                    }
                                    AllOpenSockets.TryAdd(toSend, webSocket);
                                    _sendSemaphores.TryAdd(toSend, new SemaphoreSlim(1, 1));
                                    currentToken = toSend;
                                    state.Token = toSend;
                                }
                                else if (toSend != null)
                                {
                                    byte[] bytesToSend = Encoding.UTF8.GetBytes(toSend);
                                    await webSocket.SendAsync(new ArraySegment<byte>(bytesToSend, 0, bytesToSend.Length), WebSocketMessageType.Text, true, CancellationToken.None);
                                }
                            }
                            catch (Exception ex)
                            {
                                log.Error($"ws Handler error: {ex.Message}");
                            }
                        }
                        else
                        {
                            log.Info($"No ws handler for {baseMessage.Type}");
                        }
                    }
                    else if (result.MessageType == WebSocketMessageType.Close)
                    {
                        log.Info("Received  websocket close message");
                        break; // Exit the loop to trigger cleanup
                    }
                }
            }
            catch (WebSocketException ex)
            {
                if (ex.InnerException != null)
                {
                    log.Info($"WebSocket Exception {ex.Message} - Inner Exception: {ex.Message}");
                } else {
                    
                log.Info($"WebSocket exception: {ex.Message}");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Unexpected error in HandleWebSocketCommunication: {ex.Message}");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                // Cleanup will be handled by ProcessWebSocketRequest's finally block
               // log.Info("Exiting WebSocket communication handler");
                CleanupWebSocket(webSocket, currentToken);
            }
        }

        public static async Task<bool> SendTo(string token, string jsonStr)
        {
            if (string.IsNullOrEmpty(token)) return false;

            AllOpenSockets.TryGetValue(token, out WebSocket webSocket);
            if (webSocket == null || webSocket.State != WebSocketState.Open)
            {
                return false;
            }
             
            // Get or create semaphore for this token
            if (!_sendSemaphores.TryGetValue(token, out SemaphoreSlim semaphore))
            {
                // If semaphore doesn't exist, the connection might have been cleaned up
                return false;
            }

            try
            {
                // Wait for exclusive access to send on this WebSocket
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                {
                    await semaphore.WaitAsync(cts.Token);
                }

                // Double-check connection is still valid after acquiring semaphore
                if (webSocket.State != WebSocketState.Open)
                {
                    return false;
                }

                using (var sendCts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                {
                    int maxBytes = Encoding.UTF8.GetMaxByteCount(jsonStr.Length);
                    byte[] buffer = ArrayPool<byte>.Shared.Rent(maxBytes);
                    try
                    {
                        int bytesWritten = Encoding.UTF8.GetBytes(jsonStr, 0, jsonStr.Length, buffer, 0);
                        await webSocket.SendAsync(new ArraySegment<byte>(buffer, 0, bytesWritten), WebSocketMessageType.Text, true, sendCts.Token);
                        return true;
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                log.Error($"WebSocket send operation timed out for token: {token}");
                // Remove the problematic connection due to timeout
                AllOpenSockets.TryRemove(token, out _);
                if (_sendSemaphores.TryRemove(token, out var semToDispose))
                {
                    semToDispose.Dispose();
                }

                // Clean up token mappings to prevent memory leak
                var accountsToRemove = BlackthornLauncher.BlackthornWebSocket.AccountTokens
                    .Where(kvp => kvp.Value == token)
                    .Select(kvp => kvp.Key)
                    .ToList();
                foreach (var account in accountsToRemove)
                {
                    BlackthornLauncher.BlackthornWebSocket.AccountTokens.TryRemove(account, out _);
                }
                BlackthornLauncher.BlackthornWebSocket.TokenXAccount.TryRemove(token, out _);
                BlackthornLauncher.BlackthornWebSocket.TokenXPlayer.TryRemove(token, out _);

                webSocket.Abort();
                return false;
            }
            catch (Exception ex)
            {
                log.Error($"Error sending websocket message: {ex.Message}");
                // Remove the problematic connection
                AllOpenSockets.TryRemove(token, out _);
                if (_sendSemaphores.TryRemove(token, out var semToDispose))
                {
                    semToDispose.Dispose();
                }

                // Clean up token mappings to prevent memory leak
                var accountsToRemove = BlackthornLauncher.BlackthornWebSocket.AccountTokens
                    .Where(kvp => kvp.Value == token)
                    .Select(kvp => kvp.Key)
                    .ToList();
                foreach (var account in accountsToRemove)
                {
                    BlackthornLauncher.BlackthornWebSocket.AccountTokens.TryRemove(account, out _);
                }
                BlackthornLauncher.BlackthornWebSocket.TokenXAccount.TryRemove(token, out _);
                BlackthornLauncher.BlackthornWebSocket.TokenXPlayer.TryRemove(token, out _);

                return false;
            }
            finally
            {
                // Always release the semaphore
                try
                {
                    semaphore?.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Semaphore was disposed, which is fine
                }
            }
        }

        /// <summary>
        /// Shutdown the WebSocket server and dispose of the HttpListener
        /// </summary>
        public static void Shutdown()
        {
            try
            {
                log.Info("Shutting down WebSocket server");

                // Close all open WebSocket connections
                foreach (var socket in AllOpenSockets.Values)
                {
                    try
                    {
                        if (socket.State == WebSocketState.Open)
                        {
                            socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Server shutting down", CancellationToken.None).Wait(1000);
                        }
                        socket.Dispose();
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Error closing WebSocket on shutdown: {ex.Message}");
                    }
                }

                AllOpenSockets.Clear();

                // Dispose all semaphores
                foreach (var semaphore in _sendSemaphores.Values)
                {
                    try
                    {
                        semaphore.Dispose();
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Error disposing semaphore on shutdown: {ex.Message}");
                    }
                }

                _sendSemaphores.Clear();

                // Stop and dispose the HttpListener
                if (_listener != null)
                {
                    _listener.Stop();
                    _listener.Close();
                    log.Info("HttpListener stopped and closed");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error shutting down WebSocket server: {ex.Message}");
            }
        }

        /// <summary>
        /// Handle server shutdown event
        /// </summary>
        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            Shutdown();
        }

    }
    public class CustomWebSocketState
    {
        public WebSocket WebSocket { get; }
        public string Token { get; set; }

        public CustomWebSocketState(WebSocket webSocket)
        {
            WebSocket = webSocket;
        }
    }
}
