using System;
using System.Runtime.CompilerServices;
using DOL.GS.PacketHandler;
using DOL.GS.Commands;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// [BT] Separate quickbars while bolstered, built on the launcher's live spec swap. The launcher
    /// keeps one quickbar file per slot: slots 1-3 are the specs, 4-6 the same specs' Thidranki bars
    /// and 7-9 their Old Frontiers bars. Entering a bolster that grants styles
    /// (<see cref="BolsterSkills"/>) saves the normal bars and loads the bolster ones; leaving swaps
    /// back. A first visit starts from a copy of the normal bars, which stay valid because granted
    /// styles are appended to the skill list.
    ///
    /// <see cref="DOL.Database.DBPlayerSettings.BolsterQuickbarSlot"/> records which bars the client
    /// holds, so a logout inside Thidranki never saves its bars over the normal ones. Until the
    /// launcher has swapped back, the granted styles stay listed (unusable) so the bars on screen keep
    /// pointing at them.
    /// </summary>
    public static class BolsterQuickbarService
    {
        public const int ThidrankiSlotBase = SpecSwapPolicy.MaximumSpecSlots;
        public const int OldFrontiersSlotBase = SpecSwapPolicy.MaximumSpecSlots * 2;
        public const int ThidrankiBolsterLevel = 35;
        public const int OldFrontiersBolsterLevel = 50;

        // A launcher connects a few seconds after the character enters the world; don't call it
        // missing before then.
        private static readonly TimeSpan LauncherGrace = TimeSpan.FromSeconds(20);
        private static readonly int[] LoginRetryDelays = [5000, 20000];

        private sealed class PlayerState
        {
            public DateTime EnteredAt = DateTime.UtcNow;
            public bool Warned;
            public bool RetryScheduled;
            // No launcher swapped the bars in: list the granted skills on the normal bars.
            public bool BolsterBarsUnavailable;
            // Swaps a running launcher failed in a row (a native save or reload that did not take).
            public int Failures;
        }

        // How often a reconcile blocked by a swap in flight looks again. A swap whose reload never
        // completes stays in flight for up to 90 s; leaving Thidranki in that window must still swap back.
        private const int InFlightRetryMs = 10000;

        // A launcher that failed a swap (often a native save just after zoning) is asked again this
        // soon, this many times, before the granted skills are listed on the normal bars.
        private const int FailedRetryMs = 2000;
        private const int MaximumFailures = 3;

        private static readonly ConditionalWeakTable<BTPlayer, PlayerState> States = new();

        public static bool IsBolsterSlot(int slot)
        {
            return slot > ThidrankiSlotBase && slot <= OldFrontiersSlotBase + SpecSwapPolicy.MaximumSpecSlots;
        }

        public static int GetBolsterLevelOfSlot(int slot)
        {
            if (!IsBolsterSlot(slot))
                return 0;
            return slot > OldFrontiersSlotBase ? OldFrontiersBolsterLevel : ThidrankiBolsterLevel;
        }

        /// <summary>The bolster slot the client holds, or 0 while it holds the normal bars.</summary>
        public static int GetLoadedBolsterSlot(BTPlayer player)
        {
            int slot = player?.Settings?.BolsterQuickbarSlot ?? 0;
            return IsBolsterSlot(slot) ? slot : 0;
        }

        private static int GetActiveSpec(BTPlayer player)
        {
            return SpecSwapService.NormalizeSpecSwapId(player?.DBCharacter?.SpecSwapId ?? 1);
        }

        /// <summary>The launcher slot of the bars the client holds now.</summary>
        public static int GetCurrentSlot(BTPlayer player)
        {
            int loaded = GetLoadedBolsterSlot(player);
            return loaded != 0 ? loaded : GetActiveSpec(player);
        }

        /// <summary>The slot for another spec's bars of the kind the client holds now.</summary>
        public static int GetSlotForSpec(BTPlayer player, int specId)
        {
            int loaded = GetLoadedBolsterSlot(player);
            if (loaded == 0)
                return specId;
            return (loaded > OldFrontiersSlotBase ? OldFrontiersSlotBase : ThidrankiSlotBase) + specId;
        }

        /// <summary>The slot whose bars the client should hold.</summary>
        public static int GetDesiredSlot(BTPlayer player)
        {
            int spec = GetActiveSpec(player);
            if (!WantsBolsterBars(player))
                return spec;
            return (player.BolsterType == EBolsterType.OldFrontiers ? OldFrontiersSlotBase : ThidrankiSlotBase) + spec;
        }

        private static bool WantsBolsterBars(BTPlayer player)
        {
            return player is not FakePlayer && BolsterSkills.GetLiveGrantLevel(player) > 0;
        }

        /// <summary>
        /// The bolster slot whose automatic backup styles apply, or 0 for the normal ones: the bolster
        /// bars wanted now, else the bolster bars the client still holds.
        /// </summary>
        public static int GetBackupStyleSlot(BTPlayer player)
        {
            if (player is null or FakePlayer || player.DBCharacter == null)
                return 0;

            int desired = GetDesiredSlot(player);
            return IsBolsterSlot(desired) ? desired : GetLoadedBolsterSlot(player);
        }

        /// <summary>
        /// Whether a live bolster's skills wait for the launcher to load the bolster bars. Hotkeys point at
        /// a position in a spell line, and a hybrid's bolstered list holds a stronger spell at the same
        /// position, so the normal bars would be saved holding the bolstered spells. Listing them only once
        /// the launcher has saved the normal bars keeps those intact.
        /// </summary>
        public static bool IsAwaitingBolsterBars(BTPlayer player)
        {
            if (player is null or FakePlayer || GetLoadedBolsterSlot(player) != 0)
                return false;

            return !States.TryGetValue(player, out PlayerState state) || !state.BolsterBarsUnavailable;
        }

        /// <summary>Records which bars the client now holds. Called when a swap commits.</summary>
        public static void SetLoadedSlot(BTPlayer player, int slot)
        {
            if (player?.Settings == null)
                return;

            if (States.TryGetValue(player, out PlayerState loadedState))
            {
                loadedState.Failures = 0;
                if (IsBolsterSlot(slot))
                    loadedState.BolsterBarsUnavailable = false;
            }

            int value = IsBolsterSlot(slot) ? slot : 0;
            if (player.Settings.BolsterQuickbarSlot == value)
                return;

            player.Settings.BolsterQuickbarSlot = value;
            // Auto-properties don't mark the row dirty, and SaveObject skips clean rows.
            player.Settings.Dirty = true;
            GameServer.Database.SaveObject(player.Settings);
        }

        /// <summary>
        /// Starts a quickbar swap when the client holds other bars than it should. Runs on the game
        /// loop; a swap in flight finishes first and reconciles again when it completes.
        /// </summary>
        public static void Reconcile(BTPlayer player)
        {
            if (player is null or FakePlayer || player.DBCharacter == null || player.Settings == null ||
                player.ObjectState != GameObject.eObjectState.Active ||
                player.Client?.ClientState != GameClient.eClientState.Playing)
                return;

            int current = GetCurrentSlot(player);
            int desired = GetDesiredSlot(player);
            if (current == desired)
                return;

            if (LiveSpecSwapService.HasSwapInFlight(player))
            {
                // Nothing else reconciles once that swap expires without completing, so look again.
                ScheduleRetry(player);
                return;
            }

            LiveSpecSwapService.BeginQuickbars(player, current, desired);
        }

        private static void ScheduleRetry(BTPlayer player, int delayMs = InFlightRetryMs)
        {
            PlayerState state = States.GetValue(player, static _ => new PlayerState());
            if (state.RetryScheduled)
                return;

            state.RetryScheduled = true;
            new ECSGameTimer(player, _ =>
            {
                state.RetryScheduled = false;
                Reconcile(player);
                return 0;
            }, delayMs);
        }

        /// <summary>The launcher could not be reached or failed the swap.</summary>
        public static void OnSwapFailed(BTPlayer player, LiveSpecSwapSession session, bool launcherMissing)
        {
            if (player == null || session == null)
                return;

            PlayerState state = States.GetValue(player, static _ => new PlayerState());
            if (launcherMissing && DateTime.UtcNow - state.EnteredAt < LauncherGrace)
                return;

            if (!launcherMissing && ++state.Failures < MaximumFailures)
            {
                // The launcher is there: try again shortly rather than give up on the bolster bars.
                ScheduleRetry(player, FailedRetryMs);
                return;
            }

            if (IsBolsterSlot(session.TargetSlot) && !state.BolsterBarsUnavailable)
            {
                // No bolster bars to wait for: list the granted skills now.
                state.BolsterBarsUnavailable = true;
                BolsterSkills.Refresh(player);
                player.Out.SendUpdatePlayerSkills(true);
            }

            if (state.Warned)
                return;

            state.Warned = true;
            string message = IsBolsterSlot(session.TargetSlot)
                ? "Your bolster grants you extra styles and spells here. Run the Blackthorn launcher to get separate quickbars for them; your normal quickbars come back when you leave."
                : "Your normal quickbars could not be restored yet. They come back once the Blackthorn launcher is running.";
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static string DescribeSlot(int slot)
        {
            if (!IsBolsterSlot(slot))
                return "normal";
            return slot > OldFrontiersSlotBase ? "Old Frontiers" : "Thidranki";
        }

        /// <summary>Retries after login, once the launcher has had time to connect.</summary>
        public static void OnGameEntered(BTPlayer player)
        {
            if (player is null or FakePlayer || !Properties.BOLSTER_GRANTS_SKILLS && GetLoadedBolsterSlot(player) == 0)
                return;

            States.AddOrUpdate(player, new PlayerState());
            foreach (int delay in LoginRetryDelays)
            {
                new ECSGameTimer(player, _ =>
                {
                    Reconcile(player);
                    return 0;
                }, delay);
            }
        }

        /// <summary>
        /// The client has entered the world (game open request): swap the bars now instead of
        /// waiting for <see cref="ReconcileSoon"/>, which stays as the fallback.
        /// </summary>
        public static void OnClientReady(BTPlayer player)
        {
            if (player is null or FakePlayer || !player.EnteredGame ||
                !Properties.BOLSTER_GRANTS_SKILLS && GetLoadedBolsterSlot(player) == 0)
                return;

            new ECSGameTimer(player, _ =>
            {
                Reconcile(player);
                return 0;
            }, 1);
        }

        /// <summary>Reconciles once the player is back in the world, after a region change.</summary>
        public static void ReconcileSoon(BTPlayer player)
        {
            if (player is null or FakePlayer || !Properties.BOLSTER_GRANTS_SKILLS && GetLoadedBolsterSlot(player) == 0)
                return;

            new ECSGameTimer(player, _ =>
            {
                Reconcile(player);
                return 0;
            }, 2000);
        }
    }
}
