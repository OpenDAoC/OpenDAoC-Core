using DOL.Database;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS.Quests
{
    public class DataQuestManager
    {
        /*
        protected static Dictionary<string, List<DBRewardQuest>> m_dqRewardQCache = null;
        protected static List<DBRewardQuestStep> m_dqRewardQStepsCache = null;


        /// <summary>
        /// Get a preloaded list of all data quests
        /// </summary>
        public static IList<DBRewardQuest> DQRewardCache
        {
            get { return m_dqRewardQCache.Values.SelectMany(A => A).ToList(); }
        }
        public static IList<DBRewardQuestStep> DQRewardStepsCache
        {
            get { return m_dqRewardQStepsCache; }
        }
        */


        /*
        public List<DQRewardQ> AllRewardQuests
        {
            get;
            set;
        }

        public static void FillDQRewardQCache()
        { 

            var m_dqRewardQCache = GameServer.Database.SelectAllObjects<DBRewardQuest>().GroupBy(a => a.StartObjectID).ToDictionary(a => a.Key, a => a.ToList());

            var m_dqRewardQStepsCache = GameServer.Database.SelectAllObjects<DBRewardQuestStep>().ToList();
        }*/

        public static ConcurrentDictionary<int, DQRewardQ> Quests
        {
            get;
            set;
        } = new ConcurrentDictionary<int, DQRewardQ>();
    }
}
