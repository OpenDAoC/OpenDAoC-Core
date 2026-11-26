/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using DOL.Database.Attributes;
using System;

namespace DOL.Database
{
    /// <summary>
    /// Holds all the DQRewardquest types for DataQuests available
    /// </summary>
    [DataTable(TableName = "RewardQuest", PreCache =true)]

    public class DBRewardQuest : DataObject
    {
        private int m_id;
        private string m_name;
        private string m_storyText;
        private string m_summary;
        private string m_acceptText;
        private string m_finishNPC; // maybe dont need		
        private ushort m_maxCount;
        private byte m_minLevel;
        private byte m_maxLevel;
        private byte m_recommendedLevel;
        private long m_rewardMoney;
        private long m_rewardXP;
        private double m_rewardForLevelXP;
        private bool m_usePlayerLevelForXPReward;
        private long m_rewardCLXP;
        private long m_rewardRP;
        private long m_rewardBP;
        // OptionalRewardItemTemplates removed - now using DBRewardQuestReward table
        private string m_finalRewardItemTemplates;
        private string m_finishText;
        private string m_questDependency;
        private string m_allowedClasses;
        private string m_classType;
        private byte m_numberOfOptionalRewards;
        private byte m_realm;

        private int m_rewardType;
        private string m_reward;
        private string m_rewardQuestType = "quest";

        private int m_startQuestIdOnFinish;

        private object m_playerRequirement;
        private string m_playerRequirementText;
        public DBRewardQuest()
        {
        }

        [PrimaryKey(AutoIncrement = true)]
        public int ID
        {
            get { return m_id; }
            set { m_id = value; }
        }

        /// <summary>
        /// The name of this quest
        /// </summary>
        [DataElement(Varchar = 255, AllowDbNull = false)]
        public string Name
        {
            get { return m_name; }
            set { m_name = value; Dirty = true; }
        }

        private object m_startObject;
        /// <summary>
        /// JSON object containing properties to match NPCs that can start this quest
        /// Valid properties: InternalID, RegionID, Name
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public object StartObject
        {
            get { return m_startObject; }
            set { m_startObject = value; Dirty = true; }
        }


        /// <summary>
        /// The quest story shown to player upon being offered the quest
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string StoryText
        {
            get { return m_storyText; }
            set { m_storyText = value; Dirty = true; }
        }

        /// <summary>
        /// Summary of the quest shown in journal
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string Summary
        {
            get { return m_summary; }
            set { m_summary = value; Dirty = true; }
        }

        /// <summary>
        /// Additional text displayed to the player upon accepting the quest
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AcceptText
        {
            get { return m_acceptText; }
            set { m_acceptText = value; Dirty = true; }
        }


        /// <summary>
        /// The NPC name who finishes the quest
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string FinishNPC
        {
            get { return m_finishNPC; }
            set { m_finishNPC = value; Dirty = true; }
        }


        /// <summary>
        /// Max number of times a player can do this quest
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public ushort MaxCount
        {
            get { return m_maxCount; }
            set { m_maxCount = value; Dirty = true; }
        }

        /// <summary>
        /// Minimum level a player has to be to start this quest
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public byte MinLevel
        {
            get { return m_minLevel; }
            set { m_minLevel = value; Dirty = true; }
        }

        /// <summary>
        /// Max level a player can be and still do this quest
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public byte MaxLevel
        {
            get { return m_maxLevel; }
            set { m_maxLevel = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public byte RecommendedLevel
        {
            get { return m_recommendedLevel; }
            set { m_recommendedLevel = value; Dirty = true; }
        }


        /// <summary>
        /// Reward Money to give at quest completion, 0 for none		
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long RewardMoney
        {
            get { return m_rewardMoney; }
            set { m_rewardMoney = value; Dirty = true; }
        }

        /// <summary>
        /// Reward XP to give at quest completion, 0 for none        
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long RewardXP
        {
            get { return m_rewardXP; }
            set { m_rewardXP = value; Dirty = true; }
        }

        /// <summary>
        /// Generated quest XP reward calculated from the quest's target level and step count.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public double RewardForLevelXP
        {
            get { return m_rewardForLevelXP; }
            set { m_rewardForLevelXP = value; Dirty = true; }
        }

        /// <summary>
        /// When true, RewardForLevelXP is multiplied by the yellow-con value at the player's level
        /// instead of the quest's recommended level.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public bool UsePlayerLevelForXPReward
        {
            get { return m_usePlayerLevelForXPReward; }
            set { m_usePlayerLevelForXPReward = value; Dirty = true; }
        }

        /// <summary>
        /// Reward CLXP to give at quest completion, 0 for none
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long RewardCLXP
        {
            get { return m_rewardCLXP; }
            set { m_rewardCLXP = value; Dirty = true; }
        }

        /// <summary>
        /// Reward RP to give at quest completion, 0 for none        
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long RewardRP
        {
            get { return m_rewardRP; }
            set { m_rewardRP = value; Dirty = true; }
        }

        /// <summary>
        /// Reward BP to give at quest completion, 0 for none        
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public long RewardBP
        {
            get { return m_rewardBP; }
            set { m_rewardBP = value; Dirty = true; }
        }
        [DataElement(AllowDbNull = true)]
        public byte NumberOfOptionalRewards
        {
            get { return m_numberOfOptionalRewards; }
            set { m_numberOfOptionalRewards = value; Dirty = true; }
        } 
         

        /// <summary>
        /// Text to show the user once the quest is finished.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string FinishText
        {
            get { return m_finishText; }
            set { m_finishText = value; Dirty = true; }
        }

        /// <summary>
        /// The name or names of other quests that need to be done before this quest can be offered.
        /// Name Quest One|Name Quest Two... Can be null if no dependency
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string QuestDependency
        {
            get { return m_questDependency; }
            set { m_questDependency = value; Dirty = true; }
        }

        /// <summary>
        /// Player classes that can do this quest.  Null for all.
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 200)]
        public string AllowedClasses
        {
            get { return m_allowedClasses; }
            set { m_allowedClasses = value; Dirty = true; }
        }

        /// <summary>
        /// Realm that may start this quest. 0 means all realms.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public byte Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        /// <summary>
        /// Code that can be used for various quest activities		
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string ClassType
        {
            get { return m_classType; }
            set { m_classType = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public int RewardType
        {
            get { return m_rewardType; }
            set { m_rewardType = value; Dirty = true; }
        }
        [DataElement(AllowDbNull = true)]
        public string Reward
        {
            get { return m_reward; }
            set { m_reward = value; Dirty = true; }
        }

        /// <summary>
        /// Whether this reward quest row represents a quest or a task.
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 16)]
        public string RewardQuestType
        {
            get { return string.IsNullOrWhiteSpace(m_rewardQuestType) ? "quest" : m_rewardQuestType; }
            set { m_rewardQuestType = string.IsNullOrWhiteSpace(value) ? "quest" : value; Dirty = true; }
        }
        //m_startQuestIdOnFinish
        [DataElement(AllowDbNull = true)]
        public int StartQuestOnFinish
        {
            get { return m_startQuestIdOnFinish; }
            set { m_startQuestIdOnFinish = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public bool Autocomplete { get; set; }
         

        [DataElement(AllowDbNull = true)]
        public int FinishType
        {
            get;
            set;
        }

        //position in journal,used for prioritsation?
        [DataElement(AllowDbNull = true)]
        public int Position
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public int Type
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = true)]
        public DateTime StartTime
        {
            get;
            set;
        }

        //When is this quest no longer startable? (quests currently expire 1h after first accepted)
        [DataElement(AllowDbNull = true)]
        public DateTime  EndTime
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = true, Json = true)]
        public QuestMetadata Metadata
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true, Unique =true)] 
        public string UUID
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public string Creator
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public string Category
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public string MessageOnReceive
        {
            get;
            set;
        }


        [DataElement(AllowDbNull = true)]
        public string FinishInternalIDs
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public string CustomDesign
        {
            get;
            set;
        }
    }
    public class QuestMetadata
    {
        public int Realm
        {
            get;
            set;
        }
        public int ZoneID
        {
            get;
            set;
        }
        public string GiverName
        {
            get;
            set;
        }
        public string GiverZone
        {
            get;
            set;
        }
        public string MobType
        {
            get;
            set;
        }
        public int Tier
        {
            get;
            set;
        }
        /// <summary>
        /// ZoneTaskGen tasks priced like Quest Director auto quests: the task's work units
        /// (kills plus /travel time) and how many of them are fighting. 0 on older tasks.
        /// </summary>
        public double AutoUnits
        {
            get;
            set;
        }
        public double AutoFightUnits
        {
            get;
            set;
        }
    }
    public enum eQuestFinishType
    {
        None = 0,
        Button = 1,
    }
}
