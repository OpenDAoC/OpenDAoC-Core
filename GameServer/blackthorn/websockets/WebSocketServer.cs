using System;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Collections.Generic;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Concurrent;
using System.Xml.Linq;
using BlackthornLauncher;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class BTWebSocketServer
    {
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
                    ProcessWebSocketRequest(context);
                }
                else
                {
                    context.Response.StatusCode = 400;
                    context.Response.Close();
                }
            }
        }

        static async void ProcessWebSocketRequest(HttpListenerContext context)
        {
            try
            {
                Console.WriteLine("ProcessWebSocketRequest");
                WebSocketContext webSocketContext = await context.AcceptWebSocketAsync(null);
                WebSocket webSocket = webSocketContext.WebSocket;
                string blackthornToken = webSocketContext.Headers["blackthorn-token"];
                Console.WriteLine($"Received blackthorn-token: {blackthornToken}");
                CustomWebSocketState customState = new CustomWebSocketState(webSocket);
                customState.Token = blackthornToken;

                if (!string.IsNullOrEmpty(blackthornToken))
                {
                    AllOpenSockets.TryAdd(blackthornToken, webSocket);
                }

                // Handle WebSocket communication here
                await HandleWebSocketCommunication(customState);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error: {ex.Message}");
            }
        }

        public static ConcurrentDictionary<string, WebSocket> AllOpenSockets = new ConcurrentDictionary<string, WebSocket>();
        static Dictionary<BTWebSocketMessageType, WebSocketMessageHandler> handlers = new Dictionary<BTWebSocketMessageType, WebSocketMessageHandler>()
        {
            { BTWebSocketMessageType.Login, new WebSocketMessageHandler_Login() }
        };
        static async Task HandleWebSocketCommunication(CustomWebSocketState state)
        {
            var webSocket = state.WebSocket;
            string token = state.Token;
            try
            {
                byte[] buffer = new byte[1024];
                while (webSocket.State == WebSocketState.Open)
                {
                    Console.WriteLine("Open WebSocket");
                    WebSocketReceiveResult result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        string message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        Console.WriteLine($"Received message: {message}");
                        WebSocketBaseMessage baseMessage = JsonConvert.DeserializeObject<WebSocketBaseMessage>(message);
                        if (handlers.ContainsKey(baseMessage.Type))
                        {
                            Console.WriteLine($"Have handler :)");
                            WebSocketMessageHandler handler = handlers[baseMessage.Type];
                            try
                            {
                                string toSend = handler.Handle(webSocket, baseMessage.Data);
                                if (handler is WebSocketMessageHandler_Login && toSend != null)
                                {
                                    //horrible workaround !
                                    token = toSend;
                                }
                                else if (toSend != null)
                                {
                                    Console.WriteLine($"Sending to user: {toSend}");
                                    //Send(toSend);
                                    byte[] bytesToSend = Encoding.UTF8.GetBytes(toSend);
                                    await webSocket.SendAsync(new ArraySegment<byte>(bytesToSend, 0, bytesToSend.Length), WebSocketMessageType.Text, true, CancellationToken.None);
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"blew up {ex.Message}");

                            }

                        }
                        else
                        {
                            Console.WriteLine($"No handler for {baseMessage.Type}");
                        }


                        // Echo back the received message
                        //await webSocket.SendAsync(new ArraySegment<byte>(buffer, 0, result.Count), WebSocketMessageType.Text, true, CancellationToken.None);
                    }
                    else if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Connection closed by the server", CancellationToken.None);
                        Console.WriteLine("Closing websocket");

                        if (!string.IsNullOrEmpty(token))
                        {
                            AllOpenSockets.TryRemove(token, out _);
                        } else
                        {
                            Console.WriteLine($"hmm token isnull, can't remove");
                            foreach (var socket in AllOpenSockets)
                            {
                              
                            }
                        }
                    }
                }
            }
            catch (WebSocketException)
            {
                //AllOpenSockets.Remove(webSocket);
                Console.WriteLine("Websocket closed?");
                AllOpenSockets.TryRemove(token, out _);
                // WebSocket may be closed abruptly
                // Handle as needed
            }
        }

        public static async Task<bool> SendTo(string token, string jsonStr)
        {
            AllOpenSockets.TryGetValue(token, out WebSocket webSocket);
            if (webSocket == null)
            {
                Console.WriteLine($"Can't find websocket for {jsonStr} there are {AllOpenSockets.Count} opensockets");
                /*Console.WriteLine("Missing: " + token);
                Console.WriteLine(" ");
                foreach (var kvp in AllOpenSockets)
                {
                    Console.WriteLine($"{kvp.Key} is there? {kvp.Value != null}");
                }*/
                return false;
            }
            byte[] buffer = Encoding.UTF8.GetBytes(jsonStr);
            Console.WriteLine($"Sending to {token}");
            await webSocket.SendAsync(new ArraySegment<byte>(buffer), WebSocketMessageType.Text, true, CancellationToken.None);
            return true;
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
