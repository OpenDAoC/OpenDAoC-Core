using BlackthornLauncher;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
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
        public static async Task StartWebSocketServer()
        {
            HttpListener listener = new HttpListener();
            if (System.IO.File.Exists("local.txt"))
            {
                listener.Prefixes.Add("http://localhost:5001/"); // Change the URL as needed
            } else
            {

                listener.Prefixes.Add("http://*:5001/"); // Change the URL as needed
            }
            listener.Start();

            Console.WriteLine("WebSocket server is running...");

            while (true)
            {
                HttpListenerContext context = await listener.GetContextAsync();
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
                string blackthornToken = webSocketContext.Headers["blackthorn-token"];
                token = blackthornToken;
                CustomWebSocketState customState = new CustomWebSocketState(webSocket);
                customState.Token = blackthornToken;

                if (!string.IsNullOrEmpty(blackthornToken))
                {
                    AllOpenSockets.TryAdd(blackthornToken, webSocket);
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
            }
            else if (webSocket != null)
            {
                // If token is null, find and remove by WebSocket reference
                var keyToRemove = AllOpenSockets.FirstOrDefault(kvp => kvp.Value == webSocket).Key;
                if (!string.IsNullOrEmpty(keyToRemove))
                {
                    AllOpenSockets.TryRemove(keyToRemove, out _);
                    token = keyToRemove; // Set token for AccountTokens cleanup below
                }
            }

            // Clean up from AccountTokens dictionary - find and remove account entries with this token
            if (!string.IsNullOrEmpty(token))
            {
                var accountsToRemove = BlackthornLauncher.BlackthornWebSocket.AccountTokens
                    .Where(kvp => kvp.Value == token)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var account in accountsToRemove)
                {
                    BlackthornLauncher.BlackthornWebSocket.AccountTokens.TryRemove(account, out _);
                    log.Info($"Removed account token for {account} on WebSocket close");
                }
            }
        }

        public static ConcurrentDictionary<string, WebSocket> AllOpenSockets = new ConcurrentDictionary<string, WebSocket>();
        static Dictionary<BTWebSocketMessageType, WebSocketMessageHandler> handlers = new Dictionary<BTWebSocketMessageType, WebSocketMessageHandler>()
        {
            { BTWebSocketMessageType.Login, new WebSocketMessageHandler_Login() },
            { BTWebSocketMessageType.Dialog, new DialogResponseHandler() },
        };
        static async Task HandleWebSocketCommunication(CustomWebSocketState state)
        {
            var webSocket = state.WebSocket;
            string currentToken = state.Token;
            
            try
            {
                byte[] buffer = new byte[1024];
                while (webSocket.State == WebSocketState.Open)
                {
                   // CleanupWebSocket(webSocket, currentToken);
                  //  return;
                    WebSocketReceiveResult result;
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    {
                        try
                        {
                            result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            log.Warn($"WebSocket receive operation timed out after 30 seconds for token: {currentToken}");
                            break; // Exit the loop to trigger cleanup
                        }
                    }

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        string message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        WebSocketBaseMessage baseMessage = JsonConvert.DeserializeObject<WebSocketBaseMessage>(message);
                        if (handlers.ContainsKey(baseMessage.Type))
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
                                    }
                                    AllOpenSockets.TryAdd(toSend, webSocket);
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
                                Console.WriteLine($"Handler error: {ex.Message}");
                            }
                        }
                        else
                        {
                            Console.WriteLine($"No handler for {baseMessage.Type}");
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
                log.Error($"WebSocket exception: {ex.Message}");
                if (ex.InnerException != null)
                {
                    log.Error($"WebSocket Inner Exception: {ex.Message}");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Unexpected error in HandleWebSocketCommunication: {ex.Message}");
            }
            finally
            {
                // Cleanup will be handled by ProcessWebSocketRequest's finally block
                log.Info("Exiting WebSocket communication handler");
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

            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30)))
                {
                    byte[] buffer = Encoding.UTF8.GetBytes(jsonStr);
                    await webSocket.SendAsync(new ArraySegment<byte>(buffer), WebSocketMessageType.Text, true, cts.Token);
                    return true;
                }
            }
            catch (OperationCanceledException)
            {
                log.Error($"WebSocket send operation timed out after 30ms for token: {token}");
                // Remove the problematic connection due to timeout
                AllOpenSockets.TryRemove(token, out _);
                webSocket.Abort();
                return false;
            }
            catch (Exception ex)
            {
                log.Error($"Error sending websocket message: {ex.Message}");
                // Remove the problematic connection
                AllOpenSockets.TryRemove(token, out _);
                return false;
            }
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
