using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// What we're building here is a way to add quests to the player's journal without having the quest defined in the database
    /// 
    /// DataQuestREwardQuestTemplate
    /// DataQuestPlayer
    /// 
    /// 
    /// BTQuest
    /// BTQuest_PlayerProgress
    /// </summary>
    /// /
    /// 

    
    public class DynamicQuest: DQRewardQ
    {
        static List<int> AVAILABLE_IDS = new List<int>();
        static Lock idLock = new Lock();
        static DynamicQuest()
        {
            int startID = 1000000;
            for (int i = 0; i < 100000000; i++)
            {
                AVAILABLE_IDS.Add(startID + i);
            }
        }

        public DynamicQuest(GamePlayer questingPlayer, List<DBRewardQuestStep> steps, GameObject sourceObject, DbCharacterXRewardQuest charQuest)
        {
            int id = 0;
            lock (idLock)
            {
                id = AVAILABLE_IDS.FirstOrDefault();
                AVAILABLE_IDS.Remove(0);
            }

            DBRewardQuest fakeQuest = new DBRewardQuest()
            {
                Name = $"Dynamic Quest",
                ID = id,
                Summary = $"Dynamic quest",
            };


            m_questPlayer = questingPlayer;
            m_step = 1;
            m_dataQuest = fakeQuest;
            m_charQuest = charQuest;

            /*
            if (sourceObject != null)
            {
                if (sourceObject is GameNPC)
                {
                    m_startNPC = sourceObject as GameNPC;
                }

                m_startObject = sourceObject;
            }8/*/

            ParseDQCustomProperties();
            ParseQuestData(questingPlayer, steps);


            var firstUncompleteStep = Goals.OrderBy(A => A.GoalIndex).Where(A => A.Current < A.Target).FirstOrDefault();
            if (firstUncompleteStep != null)
            {
                CurrentGoal = firstUncompleteStep;
                CurrentGoal.Load();
            }

            if (fakeQuest.Metadata != null)
            {
                QuestMetadata metadata = JsonConvert.DeserializeObject<QuestMetadata>(fakeQuest.Metadata.ToString());
                Zone = WorldMgr.GetZone((ushort)metadata.ZoneID);
            }

        }
        /*
        public DynamicQuest(GamePlayer questingPlayer, List<DBRewardQuestStep> steps, GameObject sourceObject, DBRewardQuest dataQuest, DbCharacterXRewardQuest charQuest)
            :base(questingPlayer, steps, sourceObject, dataQuest, charQuest)
        {

        }*/

        //this is abosdlutely terrible
        public static int GetAvailableID()
        { 
            int id = 0;
            lock (idLock)
            {
                id = AVAILABLE_IDS.FirstOrDefault();
                AVAILABLE_IDS.RemoveAt(0);
            }
            return id;

        }
        //ahhooo

        public DynamicQuest(BTPlayer questingPlayer, DbCharacterXRewardQuest charQuest)
        {
            ID = GetAvailableID();

            m_questPlayer = questingPlayer;
            m_step = 1; 
            m_charQuest = charQuest;  

            
            //josh we need a way to call this after adding the steps!
            var firstUncompleteStep = Goals.OrderBy(A => A.GoalIndex).Where(A => A.Current < A.Target).FirstOrDefault();
            if (firstUncompleteStep != null)
            {
                CurrentGoal = firstUncompleteStep;
                CurrentGoal.Load();
            }
            /*
            if (fakeQuest.Metadata != null)
            {
                QuestMetadata metadata = JsonConvert.DeserializeObject<QuestMetadata>(fakeQuest.Metadata.ToString());
                Zone = WorldMgr.GetZone((ushort)metadata.ZoneID);
            }*/

        }

    }
}
