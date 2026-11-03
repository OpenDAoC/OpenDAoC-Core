using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.GS.API.Realtime;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class LiveSpecSwapService
    {
        private static readonly ConditionalWeakTable<BTPlayer, LiveSpecSwapSession> Sessions = new();
        private static readonly DOL.Logging.Logger Log = DOL.Logging.LoggerManager.Create(typeof(LiveSpecSwapService));
        public const string ReadyMarker = "[BT-SPEC-READY:";

        // Called on the game loop; no build changes until the launcher has
        // acknowledged a successful native save and outgoing slot backup.
        public static void Begin(BTPlayer player, int target)
        {
            Sessions.TryGetValue(player, out var session);
            if (session == null || session.Status == "complete" || session.Status == "aborted" ||
                (session.Status == "prepared" && DateTime.UtcNow > session.Deadline))
            {
                session = new LiveSpecSwapSession(SpecSwapService.NormalizeSpecSwapId(player.DBCharacter.SpecSwapId), target, DateTime.UtcNow);
                Sessions.Remove(player);
                Sessions.Add(player, session);
            }
            Tell(player, session.Status == "committed"
                ? "Retrying the quickbar reload for your pending spec swap."
                : "Saving quickbars through the launcher. Your spec will change when it is ready. If nothing happens, update and restart the launcher.");
            _ = Notify(player, session);
        }

        private static async Task Notify(BTPlayer player, LiveSpecSwapSession session)
        {
            try
            {
                bool sent = await LauncherSignalRNotifier.NotifyLiveSpecSwapAsync(
                    BlackthornWebSocket.GetPlayerToken(player), new SpecSwapUpdateMessage
                    {
                        SwapId = session.Id, CharacterName = player.Name,
                        PreviousSpecSwapId = session.Previous, NewSpecSwapId = session.Target
                    });
                if (!sent) throw new InvalidOperationException("No connected launcher.");
            }
            catch (Exception error)
            {
                Log.Warn("Could not deliver live spec swap request", error);
                GameLoopService.Instance.Post(_ => Tell(player, "The launcher is unavailable. Reconnect it and request the swap again."), 0);
            }
        }

        public static LiveSpecSwapReply Acknowledge(BTPlayer player, string id, string phase)
        {
            if (!Sessions.TryGetValue(player, out var session) || session.Id != id)
                return new LiveSpecSwapReply { Status = "obsolete", Error = "This spec swap is no longer pending." };
            if (phase == "abort")
                session.Abort("The launcher could not save your quickbars. Update the launcher and try again.");
            else if (phase == "commit")
            {
                session.Commit(DateTime.UtcNow, SpecSwapService.NormalizeSpecSwapId(player.DBCharacter.SpecSwapId), () =>
                {
                    if (!SpecSwapService.TryValidateSwap(player, session.Target, out string error)) return error;
                    try
                    {
                        return player.TryActivateSpecWithoutLogout(session.Target, out error) ? null : error;
                    }
                    catch (Exception exception)
                    {
                        Log.Error("Live spec swap activation failed", exception);
                        return "The spec could not be activated.";
                    }
                });
                if ((session.Status == "committed" || session.Status == "aborted") && player.Client?.ClientState == GameClient.eClientState.Playing)
                {
                    if (!session.SkillsSent)
                    {
                        player.RefreshAfterSpecSwap();
                        session.SkillsSent = true;
                    }
                    // This travels behind the new skill lists on the game TCP
                    // stream. SignalR delivery alone cannot establish ordering.
                    player.Out.SendRawMessage(ReadyMarker + session.Id + "]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else if (phase == "complete" && session.Status == "committed")
            {
                session.Complete();
                player.WebSocket?.SendPlayerInfo();
                Tell(player, $"You switched to spec swap #{session.Target}.");
            }
            if (session.Status == "aborted") Tell(player, session.Error);
            return new LiveSpecSwapReply { Status = session.Status, Error = session.Error };
        }

        public static bool RetryPending(BTPlayer player)
        {
            if (!Sessions.TryGetValue(player, out var session) || session.Status != "committed") return false;
            Begin(player, session.Target);
            return true;
        }

        private static void Tell(BTPlayer player, string message) =>
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }

    public sealed class LiveSpecSwapReply
    {
        public string Status { get; set; }
        public string Error { get; set; }
    }
}
