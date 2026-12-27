using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS.Quests
{
    public static class DataQuestCache
    {
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private static volatile Snapshot _current = new([], []);
        private static readonly Lock _fillLock = new();

        // If you need both collections, or read the cache more than once in the same operation,
        // store this in a local variable so that a concurrent Fill() can't give you data from two different loads.
        public static Snapshot Current => _current;
        public static FrozenDictionary<ushort, ImmutableArray<DbDataQuest>> ByRegion => _current.ByRegion;
        public static ImmutableArray<DbDataQuest> AllQuests => _current.AllQuests;

        public static void Fill()
        {
            lock (_fillLock)
            {
                Dictionary<ushort, List<DbDataQuest>> byRegion = [];
                List<DbDataQuest> allQuests = [];

                foreach (DbDataQuest quest in GameServer.Database.SelectAllObjects<DbDataQuest>())
                {
                    if (!byRegion.TryGetValue(quest.StartRegionID, out List<DbDataQuest> list))
                    {
                        list = [];
                        byRegion[quest.StartRegionID] = list;
                    }

                    list.Add(quest);
                    allQuests.Add(quest);
                }

                _current = new(
                    byRegion.ToFrozenDictionary(static pair => pair.Key, static pair => pair.Value.ToImmutableArray()),
                    [.. allQuests]);

                if (Log.IsInfoEnabled)
                    Log.Info($"Data quest cache initialized with {allQuests.Count} quests for {byRegion.Count} regions");
            }
        }

        public sealed record Snapshot(
            FrozenDictionary<ushort, ImmutableArray<DbDataQuest>> ByRegion,
            ImmutableArray<DbDataQuest> AllQuests);
    }
}
