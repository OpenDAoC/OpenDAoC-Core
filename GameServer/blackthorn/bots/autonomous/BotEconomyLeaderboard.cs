using System;
using System.Collections.Generic;

namespace DOL.GS.Bots
{
    internal enum BotEconomyBoard { Buyers, Listers, Enhancers, Enhanced, Crafters, Orders, Wealth }

    internal readonly record struct BotEconomyStanding(string Name, string Class, eRealm Realm, int Level, long Score);

    /// <summary>Administrative snapshots of existing counters; no database reads or gameplay work.</summary>
    internal static class BotEconomyLeaderboard
    {
        internal const int MaximumRows = 20;
        internal const string Usage = "/autobot leaderboard km|time|economy|buyers|listers|enhancers|enhanced|crafters|orders|wealth [count]";

        internal static string ActivitySummary(IReadOnlyList<BotParty> parties)
        {
            int bots = 0, crafters = 0, visited = 0;
            long requests = 0, failures = 0;
            foreach (BotParty party in parties)
                foreach (BotPlayer bot in party.Members)
                {
                    if (bot.ObjectState != GameObject.eObjectState.Active) continue;
                    bots++;
                    if (bot.Economy.Role == BotEconomyRole.Crafter) crafters++;
                    if (bot.Economy.VisitsStarted > 0) visited++;
                    requests += bot.Economy.Requests;
                    failures += bot.Economy.Failures;
                }
            return $"Economy: {bots} live bots, {crafters} crafters; {visited} bots started workshop visits; {requests} API requests/{failures} failures.";
        }

        internal static string FacilitySummary(IReadOnlyList<BotParty> parties)
        {
            long finished = 0, interrupted = 0, stations = 0, suppliers = 0, timeouts = 0;
            foreach (BotParty party in parties)
                foreach (BotPlayer bot in party.Members)
                {
                    if (bot.ObjectState != GameObject.eObjectState.Active) continue;
                    finished += bot.Economy.VisitsCompleted; interrupted += bot.Economy.VisitsInterrupted;
                    stations += bot.Economy.MissingStations; suppliers += bot.Economy.MissingSuppliers;
                    timeouts += bot.Economy.FacilityTimeouts;
                }
            return $"Workshop outcomes: {finished} finished, {interrupted} interrupted; {stations} missing stations, {suppliers} missing suppliers, {timeouts} facility timeouts.";
        }

        internal static bool TryParse(string name, out BotEconomyBoard board)
        {
            switch (name?.ToLowerInvariant())
            {
                case "buyers": case "purchases": board = BotEconomyBoard.Buyers; return true;
                case "listers": case "listings": board = BotEconomyBoard.Listers; return true;
                case "enhancers": board = BotEconomyBoard.Enhancers; return true;
                case "enhanced": board = BotEconomyBoard.Enhanced; return true;
                case "crafters": case "crafts": board = BotEconomyBoard.Crafters; return true;
                case "orders": case "fulfillers": board = BotEconomyBoard.Orders; return true;
                case "wealth": case "richest": board = BotEconomyBoard.Wealth; return true;
                default: board = default; return false;
            }
        }

        internal static string Label(BotEconomyBoard board) => board switch
        {
            BotEconomyBoard.Buyers => "market purchases",
            BotEconomyBoard.Listers => "market listings",
            BotEconomyBoard.Enhancers => "enhancements performed",
            BotEconomyBoard.Enhanced => "enhancements received",
            BotEconomyBoard.Crafters => "crafts completed",
            BotEconomyBoard.Orders => "orders fulfilled",
            _ => "current money"
        };

        internal static List<BotEconomyStanding> Snapshot(IReadOnlyList<BotParty> parties, BotEconomyBoard board, int count)
        {
            List<BotEconomyStanding> entries = new();
            foreach (BotParty party in parties)
                foreach (BotPlayer bot in party.Members)
                {
                    if (bot.ObjectState != GameObject.eObjectState.Active) continue;
                    BotEconomy economy = bot.Economy;
                    long score = board switch
                    {
                        BotEconomyBoard.Buyers => economy.Purchases,
                        BotEconomyBoard.Listers => economy.Listed,
                        BotEconomyBoard.Enhancers => economy.Enhancements,
                        BotEconomyBoard.Enhanced => economy.EnhancementsReceived,
                        BotEconomyBoard.Crafters => economy.Crafted,
                        BotEconomyBoard.Orders => economy.OrdersFulfilled,
                        _ => bot.GetCurrentMoney()
                    };
                    if (score > 0) entries.Add(new(bot.Name, bot.CharacterClass?.Name ?? "?", bot.Realm, bot.Level, score));
                }
            return Rank(entries, count);
        }

        internal static List<BotEconomyStanding> Rank(IEnumerable<BotEconomyStanding> entries, int count)
        {
            List<BotEconomyStanding> ranked = new();
            foreach (BotEconomyStanding entry in entries) if (entry.Score > 0) ranked.Add(entry);
            ranked.Sort(static (a, b) =>
            {
                int score = b.Score.CompareTo(a.Score);
                if (score != 0) return score;
                int name = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
                return name != 0 ? name : StringComparer.Ordinal.Compare(a.Name, b.Name);
            });
            int limit = Math.Clamp(count, 1, MaximumRows);
            if (ranked.Count > limit) ranked.RemoveRange(limit, ranked.Count - limit);
            return ranked;
        }

        internal static string Row(BotEconomyStanding entry, BotEconomyBoard board, int rank)
        {
            string value = board == BotEconomyBoard.Wealth ? Money.GetShortString(entry.Score) : $"{entry.Score} {Label(board)}";
            // Every entry is its own bounded chat message, even with unusual display names.
            return $"{rank}. {Clip(entry.Name, 32)} ({GlobalConstants.RealmToName(entry.Realm)}, {Clip(entry.Class, 32)} {entry.Level}) - {value}";
        }

        private static string Clip(string value, int limit) => string.IsNullOrEmpty(value) ? "?"
            : value.Length <= limit ? value : value.Substring(0, limit - 3) + "...";
    }
}
