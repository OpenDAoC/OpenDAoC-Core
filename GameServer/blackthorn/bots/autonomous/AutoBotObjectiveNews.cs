using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Bots
{
    /// <summary>
    /// What autobots on realm objectives did lately, kept per objective type for /autobot objective news.
    /// Written from the bot service thread and from party brains running in parallel, so every access locks.
    /// Memory only: a restart starts the news over.
    /// </summary>
    internal static class AutoBotObjectiveNews
    {
        internal const string Siege = "siege";
        internal const string Keep = "keep";
        internal const string Npc = "npc";
        internal const string Warfront = "warfront";
        internal const string Assault = "assault";
        internal static readonly string[] Types = { Siege, Keep, Npc, Warfront, Assault };

        private const int KeptPerType = 200;
        private static readonly Dictionary<string, LinkedList<Entry>> News = new();
        private static readonly object Lock = new();

        internal readonly record struct Entry(DateTime At, string Type, eRealm Realm, string Text);

        internal static string TypeOf(AutoBotObjective objective) => objective == null ? null
            : objective.Warfront ? Warfront
            : objective.Siege ? Siege
            : objective.Assault ? Assault
            : objective.Keep != null ? Keep
            : Npc;

        internal static void Add(AutoBotObjective objective, string text) => Add(TypeOf(objective), objective?.Realm ?? eRealm.None, text);

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        internal static void Add(string type, eRealm realm, string text)
        {
            if (type == null || string.IsNullOrEmpty(text))
                return;
            // Also in the server log, so a run can be read back without a GM in game.
            if (log.IsInfoEnabled)
                log.Info($"[objective news] {type}: {realm} {text}");
            lock (Lock)
            {
                if (!News.TryGetValue(type, out LinkedList<Entry> list))
                    News[type] = list = new LinkedList<Entry>();
                list.AddLast(new Entry(DateTime.UtcNow, type, realm, text));
                while (list.Count > KeptPerType)
                    list.RemoveFirst();
            }
        }

        /// <summary>Accepts the type names plus "dragon" (same as npc) and "all".</summary>
        internal static bool TryParseType(string arg, out string type)
        {
            type = arg?.ToLowerInvariant() switch
            {
                "dragon" or "npc" => Npc,
                "siege" or "supplies" => Siege,
                "keep" => Keep,
                "warfront" or "thid" or "thidranki" => Warfront,
                "assault" => Assault,
                "all" => "all",
                _ => null
            };
            return type != null;
        }

        /// <summary>The newest <paramref name="count"/> entries of a type (or all types), oldest first.</summary>
        internal static List<Entry> Latest(string type, int count)
        {
            lock (Lock)
            {
                IEnumerable<Entry> entries = type == "all"
                    ? News.Values.SelectMany(list => list)
                    : News.TryGetValue(type, out LinkedList<Entry> list) ? list : Enumerable.Empty<Entry>();
                return entries.OrderByDescending(entry => entry.At).Take(count).Reverse().ToList();
            }
        }

        internal static string Format(Entry entry, DateTime now)
        {
            TimeSpan ago = now - entry.At;
            string when = ago.TotalMinutes >= 60 ? $"{(int) ago.TotalHours}h{ago.Minutes:00}m"
                : ago.TotalSeconds >= 60 ? $"{(int) ago.TotalMinutes}m{ago.Seconds:00}s" : $"{(int) ago.TotalSeconds}s";
            string realm = entry.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia ? GlobalConstants.RealmToName(entry.Realm) + " " : string.Empty;
            return $"[{when} ago] {entry.Type}: {realm}{entry.Text}";
        }
    }
}
