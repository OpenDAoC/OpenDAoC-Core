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

namespace DOL.GS
{
    public class WebSocketServer
    {
        public static async Task StartWebSocketServer()
        {
            HttpListener listener = new HttpListener();
            listener.Prefixes.Add("http://localhost:8080/"); // Change the URL as needed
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

                AllOpenSockets.TryAdd(blackthornToken, webSocket);
                // Handle WebSocket communication here
                await HandleWebSocketCommunication(customState);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error: {ex.Message}");
            }
        }

        static ConcurrentDictionary<string, WebSocket> AllOpenSockets = new ConcurrentDictionary<string, WebSocket>();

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

                        // Echo back the received message
                        await webSocket.SendAsync(new ArraySegment<byte>(buffer, 0, result.Count), WebSocketMessageType.Text, true, CancellationToken.None);
                    }
                    else if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Connection closed by the server", CancellationToken.None);
                        Console.WriteLine("Closing websocket");
                        AllOpenSockets.TryRemove(token, out _);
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

        public static async Task SendTo(string token, string jsonStr)
        {
            AllOpenSockets.TryGetValue(token, out WebSocket webSocket);
            if (webSocket == null)
            {
                Console.WriteLine($"Can't find websocket for {jsonStr} there are {AllOpenSockets.Count} opensockets");
                Console.WriteLine("Missing: " + token);
                Console.WriteLine(" ");
                foreach (var kvp in AllOpenSockets)
                {
                    Console.WriteLine($"{kvp.Key} is there? {kvp.Value != null}");
                }
                return;
            }
            byte[] buffer = Encoding.UTF8.GetBytes(jsonStr);
            Console.WriteLine($"Sending to {token}");
            await webSocket.SendAsync(new ArraySegment<byte>(buffer), WebSocketMessageType.Text, true, CancellationToken.None);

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
