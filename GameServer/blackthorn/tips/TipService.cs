using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Commands;

namespace DOL.GS.Tips
{
    /// <summary>How the Tips window opens.</summary>
    public enum TipWindowMode
    {
        /// <summary>One tip, picked by what the player just did.</summary>
        Single,
        /// <summary>The shuffled list of every eligible tip (horse routes, /tips).</summary>
        Browse,
    }

    /// <summary>
    /// Shows a tip when the player does something it is about (<see cref="TipTriggers"/> decides when).
    /// Each tip is shown once per account: seen tips are kept in the account's "TipsSeen" custom param,
    /// so alts never see a tip their account has already seen. Nothing is shown while tips are off
    /// (/tips off, or the window's Show tips box), and turning tips off drops any queued tip.
    /// Tips queue so at most one appears every <see cref="MinSecondsBetweenTips"/> seconds, and never
    /// mid-fight. The newest action's tips go to the front of the queue, so the next tip is about what
    /// the player did last rather than something from minutes ago.
    /// </summary>
    public static class TipService
    {
        public const string SeenParamKey = "TipsSeen";
        public const int MinSecondsBetweenTips = 90;
        private const int FirstShowDelayMs = 1500;
        private const int RetryMs = 5000;

        private sealed class State
        {
            public HashSet<int> Seen;
            public readonly List<int> Pending = new();
            public long LastShownTime;
            public ECSGameTimer Timer;
            // Tips triggered on the same game loop tick come from one action: they keep their order
            // as a group at the front of the queue.
            public long BatchTime = -1;
            public int BatchInsertAt;
        }

        // Keyed on the loaded account, so a character switch on the same client keeps the queue and
        // seen set, and a new login starts from what the database holds.
        private static readonly ConditionalWeakTable<DbAccount, State> States = new();

        /// <summary>
        /// Queues a tip for the player unless tips are off, the account has seen it, or it does not
        /// apply to them (level, realm rank, class, or a newbie tip on a veteran account).
        /// Cheap when the tip has been seen, so hooks on frequent events can call it freely.
        /// </summary>
        public static void Trigger(GamePlayer player, int tipId)
        {
            if (!CanReceiveTips(player, out DbAccount account))
                return;

            State state = GetState(account);
            lock (state)
            {
                if (state.Seen.Contains(tipId) || state.Pending.Contains(tipId))
                    return;
            }

            if (!TipCatalog.TryGet(tipId, out TipCatalog.Entry entry))
                return;

            if (entry.IsNewbieTip && account.TipsVeteran)
                return;

            if (!entry.AppliesTo(player))
                return;

            lock (state)
            {
                if (state.Seen.Contains(tipId) || state.Pending.Contains(tipId))
                    return;

                long now = GameLoop.GameLoopTime;
                if (now != state.BatchTime)
                {
                    state.BatchTime = now;
                    state.BatchInsertAt = 0;
                }

                state.Pending.Insert(Math.Min(state.BatchInsertAt, state.Pending.Count), tipId);
                state.BatchInsertAt++;

                if (state.Timer == null || !state.Timer.IsAlive)
                {
                    BTPlayer btPlayer = (BTPlayer) player;
                    state.Timer = new ECSGameTimer(player, timer => Tick(btPlayer, state));
                    state.Timer.Start(FirstShowDelayMs);
                }
            }
        }

        /// <summary>Whether the account has already been shown this tip.</summary>
        public static bool HasSeen(DbAccount account, int tipId)
        {
            if (account == null)
                return false;

            State state = GetState(account);
            lock (state)
                return state.Seen.Contains(tipId);
        }

        /// <summary>Tip ids waiting to be shown (tests and GM inspection).</summary>
        public static int[] GetPending(DbAccount account)
        {
            if (account == null)
                return [];

            State state = GetState(account);
            lock (state)
                return state.Pending.ToArray();
        }

        public static int[] GetSeen(DbAccount account)
        {
            if (account == null)
                return [];

            State state = GetState(account);
            lock (state)
                return state.Seen.OrderBy(id => id).ToArray();
        }

        /// <summary>Drops queued tips, used when tips are turned off.</summary>
        public static void ClearPending(DbAccount account)
        {
            if (account == null)
                return;

            State state = GetState(account);
            lock (state)
            {
                state.Pending.Clear();
                state.Timer?.Stop();
                state.Timer = null;
            }
        }

        /// <summary>Forgets every seen tip so they can all be shown again (/tips reset).</summary>
        public static void ResetSeen(DbAccount account)
        {
            if (account == null)
                return;

            State state = GetState(account);
            lock (state)
            {
                state.Seen.Clear();
                state.LastShownTime = 0;
                SaveSeen(account, state.Seen);
            }
        }

        private static bool CanReceiveTips(GamePlayer player, out DbAccount account)
        {
            account = player?.Client?.Account;
            return player is BTPlayer && player is not FakePlayer && account != null && !account.HideTips;
        }

        private static State GetState(DbAccount account)
        {
            return States.GetValue(account, static a => new State { Seen = LoadSeen(a) });
        }

        private static int Tick(BTPlayer player, State state)
        {
            DbAccount account = player.Client?.Account;

            lock (state)
            {
                // Logged out, switched character or turned tips off: drop the queue. Nothing in it was
                // marked seen, so the same actions bring those tips back later.
                if (account == null ||
                    player.Client.Player != player ||
                    player.ObjectState != GameObject.eObjectState.Active ||
                    account.HideTips ||
                    state.Pending.Count == 0)
                {
                    state.Pending.Clear();
                    state.Timer = null;
                    return 0;
                }

                // Tips open a BTUI window, so players without the launcher never get one.
                if (string.IsNullOrEmpty(BlackthornWebSocket.GetPlayerToken(player)))
                {
                    state.Pending.Clear();
                    state.Timer = null;
                    return 0;
                }

                long now = GameLoop.GameLoopTime;
                bool tooSoon = state.LastShownTime != 0 && now - state.LastShownTime < MinSecondsBetweenTips * 1000L;

                if (tooSoon || player.InCombat || player.IsCasting)
                    return RetryMs;

                int tipId = state.Pending[0];
                state.Pending.RemoveAt(0);
                state.Seen.Add(tipId);
                state.LastShownTime = now;
                SaveSeen(account, state.Seen);

                TipsCommandHandler.SendTipWindow(player, tipId, TipWindowMode.Single);

                if (state.Pending.Count > 0)
                    return RetryMs;

                state.Timer = null;
                return 0;
            }
        }

        public static HashSet<int> ParseSeen(string value)
        {
            HashSet<int> seen = new();
            if (string.IsNullOrWhiteSpace(value))
                return seen;

            foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, out int id))
                    seen.Add(id);
            }

            return seen;
        }

        public static string FormatSeen(IEnumerable<int> seen) => string.Join(",", seen.OrderBy(id => id));

        private static HashSet<int> LoadSeen(DbAccount account)
        {
            DbAccountXCustomParam param = Array.Find(account.CustomParams ?? [], p => p.KeyName == SeenParamKey);
            return ParseSeen(param?.Value);
        }

        private static void SaveSeen(DbAccount account, HashSet<int> seen)
        {
            string value = FormatSeen(seen);

            // DbAccountXCustomParam is loaded with the account (AutoLoad): update the loaded row, or add
            // one and extend the loaded array so the disconnect save does not insert it again.
            DbAccountXCustomParam existing = Array.Find(account.CustomParams ?? [], p => p.KeyName == SeenParamKey);
            if (existing != null)
            {
                if (existing.Value == value)
                    return;

                existing.Value = value;
                GameServer.Database?.SaveObject(existing);
                return;
            }

            DbAccountXCustomParam param = new(account.Name, SeenParamKey, value);
            GameServer.Database?.AddObject(param);
            DbAccountXCustomParam[] current = account.CustomParams ?? [];
            DbAccountXCustomParam[] extended = new DbAccountXCustomParam[current.Length + 1];
            Array.Copy(current, extended, current.Length);
            extended[current.Length] = param;
            account.CustomParams = extended;
        }
    }
}
