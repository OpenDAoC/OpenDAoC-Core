using System;
using System.Collections.Concurrent;
using DOL.Events;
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
    public static class DialogResponseHandler
    {
        private static readonly ConcurrentDictionary<string, DialogResponseCallback> _callbacks = new();

        static DialogResponseHandler()
        {
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
        }

        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player)
                return;

            string suffix = $"_{player.ObjectID}";
            foreach (var key in _callbacks.Keys)
            {
                if (key.EndsWith(suffix))
                    _callbacks.TryRemove(key, out _);
            }
        }

        /// <summary>
        /// Handles incoming dialog response messages
        /// </summary>
        /// <param name="token">The access token associated with the launcher connection</param>
        /// <param name="data">The message data</param>
        public static void Handle(string token, string data)
        {
            try
            {
                // Deserialize the response data
                DialogResponse response = JsonConvert.DeserializeObject<DialogResponse>(data);
                
                if (response == null)
                {
                    return;
                }

                BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(token);
                if (player == null)
                {
                    return;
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
            }
            catch (Exception)
            {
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
