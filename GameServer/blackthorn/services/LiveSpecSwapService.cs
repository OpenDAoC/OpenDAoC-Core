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
            if (session != null && session.QuickbarsOnly && session.IsInFlight(DateTime.UtcNow))
            {
                Tell(player, "Your quickbars are still being switched. Try again in a moment.");
                return;
            }
            if (session == null || session.QuickbarsOnly || session.Status == "complete" || session.Status == "aborted" ||
                (session.Status == "prepared" && DateTime.UtcNow > session.Deadline))
            {
                // With bolster quickbars loaded, the swap moves between the bolster bars of each spec.
                session = new LiveSpecSwapSession(SpecSwapService.NormalizeSpecSwapId(player.DBCharacter.SpecSwapId), target,
                    BolsterQuickbarService.GetCurrentSlot(player), BolsterQuickbarService.GetSlotForSpec(player, target), false, DateTime.UtcNow);
                Sessions.Remove(player);
                Sessions.Add(player, session);
            }
            Tell(player, session.Status == "committed"
                ? "Retrying the quickbar reload for your pending spec swap."
                : "Saving quickbars through the launcher. Your spec will change when it is ready. If nothing happens, update and restart the launcher.");
            _ = Notify(player, session);
        }

        /// <summary>
        /// Swaps only the quickbars, between two launcher slots (<see cref="BolsterQuickbarService"/>).
        /// Called on the game loop.
        /// </summary>
        public static void BeginQuickbars(BTPlayer player, int previousSlot, int targetSlot)
        {
            if (HasSwapInFlight(player))
                return;

            if (Sessions.TryGetValue(player, out var previous) && previous.QuickbarsOnly && previous.Status == "committed")
                Log.Warn($"Quickbar swap {previous.Id} for {player.Name} ({previous.PreviousSlot}->{previous.TargetSlot}) never completed; the launcher reload probably failed");

            var session = new LiveSpecSwapSession(previousSlot, targetSlot, previousSlot, targetSlot, true, DateTime.UtcNow);
            if (BolsterQuickbarService.IsBolsterSlot(targetSlot))
                session.SpellRenames = BolsterSkills.GetHybridSpellRenames(player);
            Log.Info($"Quickbar swap {session.Id} for {player.Name}: slot {previousSlot} -> {targetSlot}");
            Sessions.Remove(player);
            Sessions.Add(player, session);
            _ = Notify(player, session);
        }

        public static bool HasSwapInFlight(BTPlayer player)
        {
            return player != null && Sessions.TryGetValue(player, out var session) && session.IsInFlight(DateTime.UtcNow);
        }

        private static async Task Notify(BTPlayer player, LiveSpecSwapSession session)
        {
            try
            {
                bool sent = await LauncherSignalRNotifier.NotifyLiveSpecSwapAsync(
                    BlackthornWebSocket.GetPlayerToken(player), new SpecSwapUpdateMessage
                    {
                        SwapId = session.Id, CharacterName = player.Name,
                        PreviousSpecSwapId = session.PreviousSlot, NewSpecSwapId = session.TargetSlot,
                        SpellRenames = session.SpellRenames
                    });
                if (!sent) throw new InvalidOperationException("No connected launcher.");
            }
            catch (Exception error)
            {
                if (session.QuickbarsOnly)
                {
                    Log.Info($"Quickbar swap {session.Id} for {player.Name} not delivered: {error.Message}");
                    GameLoopService.Instance.Post(_ =>
                    {
                        session.Abort("No connected launcher.");
                        BolsterQuickbarService.OnSwapFailed(player, session, true);
                    }, 0);
                    return;
                }
                Log.Warn("Could not deliver live spec swap request", error);
                GameLoopService.Instance.Post(_ => Tell(player, "The launcher is unavailable. Reconnect it and request the swap again."), 0);
            }
        }

        public static LiveSpecSwapReply Acknowledge(BTPlayer player, string id, string phase)
        {
            if (!Sessions.TryGetValue(player, out var session) || session.Id != id)
                return new LiveSpecSwapReply { Status = "obsolete", Error = "This spec swap is no longer pending." };
            if (session.QuickbarsOnly)
                Log.Info($"Quickbar swap {session.Id} for {player.Name}: launcher {phase} after {(DateTime.UtcNow - session.Created).TotalMilliseconds:F0} ms (status {session.Status}, client {player.Client?.ClientState})");
            if (phase == "abort")
                session.Abort(session.QuickbarsOnly
                    ? "The launcher could not save your quickbars."
                    : "The launcher could not save your quickbars. Update the launcher and try again.");
            else if (phase == "commit")
            {
                if (session.QuickbarsOnly)
                {
                    session.Commit(DateTime.UtcNow, BolsterQuickbarService.GetCurrentSlot(player), () =>
                    {
                        BolsterQuickbarService.SetLoadedSlot(player, session.TargetSlot);
                        return null;
                    });
                }
                else
                {
                    session.Commit(DateTime.UtcNow, SpecSwapService.NormalizeSpecSwapId(player.DBCharacter.SpecSwapId), () =>
                    {
                        if (!SpecSwapService.TryValidateSwap(player, session.Target, out string error)) return error;
                        try
                        {
                            if (!player.TryActivateSpecWithoutLogout(session.Target, out error))
                                return error;
                            BolsterQuickbarService.SetLoadedSlot(player, session.TargetSlot);
                            return null;
                        }
                        catch (Exception exception)
                        {
                            Log.Error("Live spec swap activation failed", exception);
                            return "The spec could not be activated.";
                        }
                    });
                }
                if ((session.Status == "committed" || session.Status == "aborted") && player.Client?.ClientState == GameClient.eClientState.Playing)
                {
                    if (!session.SkillsSent)
                    {
                        if (session.QuickbarsOnly)
                        {
                            // Swapping back to the normal bars releases the styles kept for the bolster bars.
                            BolsterSkills.Refresh(player);
                            player.Out.SendUpdatePlayerSkills(true);
                        }
                        else
                            player.RefreshAfterSpecSwap();
                        session.SkillsSent = true;
                    }
                    // This travels behind the new skill lists on the game TCP
                    // stream. SignalR delivery alone cannot establish ordering.
                    player.Out.SendRawMessage(ReadyMarker + session.Id + "]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else if (session.QuickbarsOnly)
                    Log.Warn($"Quickbar swap {session.Id} for {player.Name}: no ready marker sent (status {session.Status}, client {player.Client?.ClientState})");
            }
            else if (phase == "complete" && session.Status == "committed")
            {
                session.Complete();
                if (session.QuickbarsOnly)
                {
                    Tell(player, BolsterQuickbarService.IsBolsterSlot(session.TargetSlot)
                        ? $"Your {BolsterQuickbarService.DescribeSlot(session.TargetSlot)} quickbars are loaded. They hold the styles and spells your bolster grants."
                        : "Your normal quickbars are restored.");
                    // The player may have moved on while the launcher worked.
                    BolsterQuickbarService.Reconcile(player);
                }
                else
                {
                    player.WebSocket?.SendPlayerInfo();
                    Tell(player, $"You switched to spec swap #{session.Target}.");
                }
            }
            if (session.Status == "aborted")
            {
                if (session.QuickbarsOnly)
                    BolsterQuickbarService.OnSwapFailed(player, session, false);
                else
                    Tell(player, session.Error);
            }
            return new LiveSpecSwapReply { Status = session.Status, Error = session.Error };
        }

        public static bool RetryPending(BTPlayer player)
        {
            if (!Sessions.TryGetValue(player, out var session) || session.Status != "committed") return false;
            if (session.QuickbarsOnly)
            {
                Tell(player, "Retrying the quickbar reload for your bolster quickbars.");
                _ = Notify(player, session);
                return true;
            }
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
