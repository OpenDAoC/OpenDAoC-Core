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
        protected static Dictionary<string, List<DBRewardQuest>> m_rewardQuestCache = null;
        protected static List<DBRewardQuestStep> m_rewardQuestStepsCache = null;


        /// <summary>
        /// Get a preloaded list of all data quests
        /// </summary>
        public static IList<DBRewardQuest> DQRewardCache
        {
            get { return m_rewardQuestCache.Values.SelectMany(A => A).ToList(); }
        }
        public static IList<DBRewardQuestStep> DQRewardStepsCache
        {
            get { return m_rewardQuestStepsCache; }
        }
        */


        /*
        public List<PlayerRewardQuestProgress> AllRewardQuests
        {
            get;
            set;
        }

        public static void FillRewardQuestCache()
        { 

            var m_rewardQuestCache = GameServer.Database.SelectAllObjects<DBRewardQuest>().GroupBy(a => a.StartObjectID).ToDictionary(a => a.Key, a => a.ToList());

            var m_rewardQuestStepsCache = GameServer.Database.SelectAllObjects<DBRewardQuestStep>().ToList();
        }*/

        public static ConcurrentDictionary<int, PlayerRewardQuestProgress> Quests
        {
            get;
            set;
        } = new ConcurrentDictionary<int, PlayerRewardQuestProgress>();
    }
}
