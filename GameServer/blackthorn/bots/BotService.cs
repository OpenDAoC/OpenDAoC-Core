using System;
using System.Collections.Generic;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Ticks every summoned bot on the game loop: finishes world entry after summons and region
    /// changes (a job the client does for real players), then runs its <see cref="BotBrain"/>.
    /// </summary>
    public sealed class BotService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static BotService Instance { get; }

        static BotService()
        {
            Instance = new();
        }

        private readonly List<BotPlayer> _bots = new();
        private readonly List<BotParty> _parties = new();
        private readonly HashSet<BotPlayer> _settingUp = new();
        private static readonly Action<BotParty> _tickParty = TickParty;

        public override void Tick()
        {
            ProcessPostedActionsParallel();

            ECS.Debug.Diagnostics.StartPerfCounter("Bots.Manager");
            AutoBotManager.Tick();
            AutoBotObjectives.Tick();
            ECS.Debug.Diagnostics.StopPerfCounter("Bots.Manager");

            // Companions follow a real player and are few: one at a time, as before.
            _bots.Clear();
            _bots.AddRange(BotManager.AllSummoned());
            foreach (BotPlayer bot in _bots)
                Guarded(bot, TickBot);

            // Autonomous bots entering the world or joining their party do that here, on the game loop.
            _settingUp.Clear();
            _parties.Clear();
            _parties.AddRange(AutoBotManager.LiveParties);
            foreach (BotParty party in _parties)
            {
                IReadOnlyList<BotPlayer> members = party.Members;
                for (int i = 0; i < members.Count; i++)
                {
                    BotPlayer bot = members[i];
                    if (bot.ObjectState != GameObject.eObjectState.Active || !bot.JoinedOwner)
                    {
                        _settingUp.Add(bot);
                        Guarded(bot, TickBot);
                    }
                }
            }

            // Then every party thinks on the game loop's workers, as NPC brains do: thousands of bots one
            // after another on the loop thread held the whole server back. A party's members stay on one
            // worker, since they share the party's plans.
            ECS.Debug.Diagnostics.StartPerfCounter("Bots.Brain");
            GameLoop.ExecuteForEach(_parties, _parties.Count, _tickParty);
            ECS.Debug.Diagnostics.StopPerfCounter("Bots.Brain");
        }

        /// <summary>A party think this long is named in the long operations (and the slow tick it was in).</summary>
        internal const double SlowPartyMilliseconds = 10;

        private static void TickParty(BotParty party)
        {
            // Bots.Brain lasts as long as the slowest worker: per party, a slow one is named, and what all
            // of them allocated is counted (Bots.Brain itself only sees the loop thread's).
            long started = ECS.Debug.Diagnostics.BeginPerfCounter();
            party.AccountTime(GameLoop.GameLoopTime);
            IReadOnlyList<BotPlayer> members = party.Members;
            for (int i = 0; i < members.Count; i++)
            {
                BotPlayer bot = members[i];
                if (bot.ObjectState == GameObject.eObjectState.Active && bot.JoinedOwner && !Instance._settingUp.Contains(bot))
                    Guarded(bot, static bot => bot.Brain.Tick());
            }
            if (started == 0)
                return;
            double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            ECS.Debug.Diagnostics.EndPerfCounter("Bots.Party", started);
            if (elapsedMs >= SlowPartyMilliseconds)
                ECS.Debug.Diagnostics.RecordLongOperation("botParty", party.Planner.Activity.ToString(), elapsedMs,
                    $"{party.Leader?.Name ?? "?"} ({members.Count} bots)");
        }

        private static void Guarded(BotPlayer bot, Action<BotPlayer> tick)
        {
            try
            {
                tick(bot);
            }
            catch (Exception e)
            {
                string stackTrace = e.StackTrace;
                int firstLineEnd = stackTrace?.IndexOf('\n') ?? -1;
                string firstFrame = firstLineEnd >= 0 ? stackTrace[..firstLineEnd].Trim() : stackTrace?.Trim();
                string error = $"{e.GetType().Name}: {e.Message} at {firstFrame}";
                bot.Brain.LastError = error;
                if (log.IsErrorEnabled
                    && bot.Brain.ShouldLogTickError(error, Environment.TickCount64, out int suppressed))
                {
                    string suffix = suppressed > 0 ? $" ({suppressed} repeated errors suppressed)" : string.Empty;
                    log.Error($"Bot {bot.Name} tick failed{suffix}", e);
                }
            }
        }

        private static void TickBot(BotPlayer bot)
        {
            if (bot.ObjectState != GameObject.eObjectState.Active)
            {
                // Still waiting for ClientService's first AddToWorld.
                if (!bot.PendingWorldAdd)
                    return;

                bot.PendingWorldAdd = false;
                bool added;
                try
                {
                    added = bot.AddToWorld();
                }
                catch (Exception e)
                {
                    added = false;
                    log.Error($"Bot {bot.Name} failed while entering region {bot.CurrentRegionID}", e);
                }

                if (!added)
                {
                    log.Warn($"Bot {bot.Name} could not enter region {bot.CurrentRegionID}; taking it out of the world.");
                    if (bot.IsAutonomous)
                        AutoBotManager.OnEntryFailed(bot);
                    else
                        BotManager.Dismiss(bot, keepActive: true);
                    return;
                }
                bot.LastPositionUpdateZone = bot.CurrentZone;
                return;
            }

            if (!bot.JoinedOwner)
            {
                bot.JoinedOwner = true;
                if (bot.IsAutonomous)
                    bot.Party.OnMemberEntered(bot);
                else
                    BotManager.OnAddedToWorld(bot);
                return;
            }

            if (!bot.IsAutonomous)
                bot.Brain.Tick();
        }
    }
}
