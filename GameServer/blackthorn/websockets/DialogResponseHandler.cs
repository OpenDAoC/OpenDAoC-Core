using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using Newtonsoft.Json;
using BlackthornLauncher;

namespace DOL.GS
{
    /// <summary>
    /// Delegate for dialog response callbacks
    /// </summary>
    /// <param name="player">The player who responded to the dialog</param>
    /// <param name="response">The dialog response data</param>
    public delegate void DialogResponseCallback(BTPlayer player, DialogResponse response);

    /// <summary>
    /// Handler for processing dialog responses from clients
    /// </summary>
    public class DialogResponseHandler : WebSocketMessageHandler
    {
        // Dictionary to store registered callbacks for dialog responses
        private static ConcurrentDictionary<string, DialogResponseCallback> _callbacks = 
            new ConcurrentDictionary<string, DialogResponseCallback>();

        /// <summary>
        /// Handles incoming dialog response messages
        /// </summary>
        /// <param name="webSocket">The WebSocket connection</param>
        /// <param name="data">The message data</param>
        /// <returns>Response to send back to the client, if any</returns>
        public override string Handle(System.Net.WebSockets.WebSocket webSocket, string data)
        {
            try
            {
                // Deserialize the response data
                DialogResponse response = JsonConvert.DeserializeObject<DialogResponse>(data);
                
                if (response == null)
                {
                    return null;
                }

                // Find the player associated with this WebSocket
                string token = null;
                foreach (var pair in BTWebSocketServer.AllOpenSockets)
                {
                    if (pair.Value == webSocket)
                    {
                        token = pair.Key;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(token))
                {
                    return null;
                }

                BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(token);
                if (player == null)
                {
                    return null;
                }

                // If there's a callback registered for this dialog, invoke it
                if (!string.IsNullOrEmpty(response.CallbackId) && _callbacks.TryGetValue(response.CallbackId, out DialogResponseCallback callback))
                {
                    callback(player, response);
                    
                    // Remove one-time callbacks
                    if (!response.CallbackId.StartsWith("persistent_"))
                    {
                        _callbacks.TryRemove(response.CallbackId, out _);
                    }
                }

                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling dialog response: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Registers a callback for a specific dialog
        /// </summary>
        /// <param name="callbackId">The callback ID to register for</param>
        /// <param name="callback">The callback function to invoke when a response is received</param>
        /// <param name="persistent">Whether the callback should persist after being invoked once</param>
        public static void RegisterCallback(string callbackId, DialogResponseCallback callback, bool persistent = false)
        {
            if (string.IsNullOrEmpty(callbackId) || callback == null)
            {
                return;
            }

            // Add "persistent_" prefix to persistent callbacks
            string actualCallbackId = persistent ? $"persistent_{callbackId}" : callbackId;
            _callbacks[actualCallbackId] = callback;
        }

        /// <summary>
        /// Unregisters a callback
        /// </summary>
        /// <param name="callbackId">The callback ID to unregister</param>
        public static void UnregisterCallback(string callbackId)
        {
            if (string.IsNullOrEmpty(callbackId))
            {
                return;
            }

            _callbacks.TryRemove(callbackId, out _);
            _callbacks.TryRemove($"persistent_{callbackId}", out _);
        }
    }
}
