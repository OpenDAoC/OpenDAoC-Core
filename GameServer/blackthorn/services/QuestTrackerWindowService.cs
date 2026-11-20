using System;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Remembers, per character, whether the /questsview tracker was left open, and opens it again
    /// at login. The flag is set by /quests and cleared by /quests or the tracker's close button,
    /// never by the launcher hiding windows for character select or a game exit.
    /// </summary>
    public static class QuestTrackerWindowService
    {
        public const string WindowName = "QuestLog";
        private const string OpenKey = "QuestTrackerOpen";
        private const string ScaleKey = "QuestTrackerScale";

        /// <summary>The launcher connects a moment after the character enters the world.</summary>
        private static readonly int[] LoginRetryDelays = [1000, 3000, 6000, 12000, 25000];

        public static bool IsOpen(GamePlayer player) => ReadParam(player, OpenKey) == "true";

        public static int GetScale(GamePlayer player) =>
            int.TryParse(ReadParam(player, ScaleKey), out int scale) && scale is >= 50 and <= 150 ? scale : 100;

        public static void SetOpen(GamePlayer player, bool open, int? scale = null)
        {
            WriteParam(player, OpenKey, open ? "true" : "false");
            if (scale.HasValue)
                WriteParam(player, ScaleKey, scale.Value.ToString());
        }

        /// <summary>Opens the tracker and remembers it for the next login. False when the launcher is not connected.</summary>
        public static bool Open(GamePlayer player, int scale)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
                return false;

            SetOpen(player, true, scale);
            BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow
            {
                WindowName = WindowName,
                Scale = scale,
            });
            return true;
        }

        /// <summary>Closes the tracker and forgets it. False when the launcher is not connected.</summary>
        public static bool Close(GamePlayer player)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
                return false;

            SetOpen(player, false);
            BlackthornWebSocket.PushCloseWindow(token, WindowName);
            return true;
        }

        /// <summary>Reopens a tracker left open last session, once the launcher has connected.</summary>
        public static void OnGameEntered(GamePlayer player)
        {
            if (player is null or FakePlayer || !IsOpen(player))
                return;

            bool sent = false;
            foreach (int delay in LoginRetryDelays)
            {
                new ECSGameTimer(player, _ =>
                {
                    if (sent || player.ObjectState != GameObject.eObjectState.Active || !IsOpen(player))
                        return 0;

                    // A token alone is not a launcher: it stays on the account after the launcher quits.
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)
                        || !API.Realtime.LauncherHubConnectionStore.HasConnectionsForAccount(player.Client?.Account?.Name))
                        return 0;

                    sent = true;
                    BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow
                    {
                        WindowName = WindowName,
                        Scale = GetScale(player),
                    });
                    return 0;
                }, delay);
            }
        }

        private static string ReadParam(GamePlayer player, string key)
        {
            // Loaded with the character; no DB read.
            foreach (var param in player?.DBCharacter?.CustomParams ?? [])
            {
                if (param.KeyName == key)
                    return param.Value;
            }

            return null;
        }

        private static void WriteParam(GamePlayer player, string key, string value)
        {
            DbCoreCharacter character = player?.DBCharacter;
            if (character == null)
                return;

            var customParams = character.CustomParams ?? [];
            foreach (var param in customParams)
            {
                if (param.KeyName != key)
                    continue;

                if (param.Value == value)
                    return;

                param.Value = value;
                GameServer.Database.SaveObject(param);
                return;
            }

            var setting = new DbCoreCharacterXCustomParam(player.ObjectId, key, value);
            GameServer.Database.AddObject(setting);
            Array.Resize(ref customParams, customParams.Length + 1);
            customParams[^1] = setting;
            character.CustomParams = customParams;
        }
    }
}
