using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using WebSocketSharp;
using WebSocketSharp.Server;

namespace BlackthornLauncher
{
    public class BlackthornWebSocket : WebSocketBehavior
    {
        private static List<BlackthornWebSocket> connectedClients = new List<BlackthornWebSocket>();

        protected override void OnOpen()
        {
            connectedClients.Add(this);
        }


        public static void SendInteract(string name)
        {
            /*
            MyWebSocket client = connectedClients.Find(c => c.ID == clientId);
            if (client != null && client.Context.WebSocket != null && client.Context.WebSocket.IsAlive)
            {
                client.Send(message);
            }*/
            Console.WriteLine($"We have {connectedClients.Count} clients"); 
            foreach (var socket in connectedClients)
            {
                WebSocketMessageDto_PlayerInteract iii = new WebSocketMessageDto_PlayerInteract()
                {
                    PlayerName = name,
                };

                dynamic msg = new
                {
                    Type = WebSocketMessageType.PlayerInteract,
                    Data = JsonConvert.SerializeObject(iii)
                };
                string str = JsonConvert.SerializeObject(msg);

                socket.Send(str);
            }
        }


        protected override void OnClose(CloseEventArgs e)
        {
            connectedClients.Remove(this);
        }

        protected override void OnMessage(MessageEventArgs e)
        {
            var msg = e.Data == "BALUS"
                      ? "Are you kidding?"
                      : "I'm not available now.";


            Dictionary<WebSocketMessageType, WebSocketMessageHandler> handlers = new Dictionary<WebSocketMessageType, WebSocketMessageHandler>()
            {
                { WebSocketMessageType.Login, new WebSocketMessageHandler_Login() }
            };

            Console.WriteLine($"received message from id {this.ID}    {e.Data}");
            try
            {
              //  Context.Headers.Add("hi", "22");


                WebSocketBaseMessage baseMessage = JsonConvert.DeserializeObject<WebSocketBaseMessage>(e.Data);
                Console.WriteLine($"Message type {baseMessage.Type}");
                Console.WriteLine($"Message data {baseMessage.Data}");
          
                if (handlers.ContainsKey(baseMessage.Type))
                {
                    Console.WriteLine($"Have handler :)");
                    WebSocketMessageHandler handler = handlers[baseMessage.Type];
                    try
                    {
                        handler.Handle(baseMessage.Data);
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

                Send(msg);


            }
            catch (Exception ex)
            {
                Console.WriteLine($"blewwww up {ex.Message}");

            }


            //WebSocketMessage message = Newtonsoft.Json.JsonConvert.DeserializeAnonymousType
        }
    }

    public enum WebSocketMessageType: int
    {
        Login = 1,
        PlayerInteract = 2
    }
    public class WebSocketBaseMessage
    {
        public WebSocketMessageType Type { get; set; }
        public string Data { get; set; }
    }
    public class WebSocketMessage<T>
    {
        public WebSocketMessageType Type { get; set; }
        public T Data { get; set; }
    }

    public class WebSocketMessageHandler
    {
        public virtual void Handle(string data)
        {

        }
    }
    public class WebSocketMessageHandler_Login : WebSocketMessageHandler
    {
        public override void Handle(string data)
        {
            WebSocketMessageDto_Login type = Newtonsoft.Json.JsonConvert.DeserializeObject<WebSocketMessageDto_Login>(data);
            Console.WriteLine($"hello {type.Username}");
        }

    }
    public class WebSocketMessageDto
    {
    }
    public class WebSocketMessageDto_Login : WebSocketMessageDto
    {
        public string Username
        {
            get;
            set;
        }
    }
    public class WebSocketMessageDto_PlayerInteract : WebSocketMessageDto
    {
        public string PlayerName
        {
            get;
            set;
        }
    }

}