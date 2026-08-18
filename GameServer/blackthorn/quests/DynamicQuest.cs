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

    
    public class DynamicQuest: PlayerRewardQuestProgress
    {
        private static int s_nextDynamicQuestId = 999999;

        public DynamicQuest(GamePlayer questingPlayer, List<DBRewardQuestStep> steps, GameObject sourceObject, DbCharacterXRewardQuest charQuest)
        {
            int id = GetAvailableID();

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
                Zone = WorldMgr.GetZone((ushort)fakeQuest.Metadata.ZoneID);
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
            return Interlocked.Increment(ref s_nextDynamicQuestId);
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
                Zone = WorldMgr.GetZone((ushort)fakeQuest.Metadata.ZoneID);
            }*/

        }

    }
}
