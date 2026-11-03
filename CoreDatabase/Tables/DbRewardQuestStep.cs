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

namespace DOL.Database
{
    /// <summary>
    /// Holds all the DQRewardquest steps
    /// </summary>
    [DataTable(TableName = "RewardQuestStep")]

    public class DBRewardQuestStep : DataObject
    {
        private int m_id;
        private int m_questId;
        private string m_dataQuestCode;

        private string m_Description;
        private byte m_stepType;
        private ushort m_repeatNo;
        private string m_targetName;
        private string m_targetText;
        private string m_advanceText;
        private string m_collectItemTemplate;
        private string m_classType;
        private int m_xOffset;
        private int m_yOffset;
        private int m_zoneID;
        private int m_index;
        private int m_goalGroup;
        private ushort m_TargetRegionID;

        private object m_playerRequirement;
        public DBRewardQuestStep()
        {
        }

        [PrimaryKey(AutoIncrement = true)]
        public int ID
        {
            get { return m_id; }
            set { m_id = value; }
        }

        [DataElement(AllowDbNull = false)]
        public int QuestID
        {
            get { return m_questId; }
            set { m_questId = value; }
        }

        /// <summary>
        /// Stable quest code. When present, this takes priority over QuestID.
        /// </summary>
        [DataElement(Varchar = 255, AllowDbNull = true, Index = true)]
        public string DataQuestCode
        {
            get { return m_dataQuestCode; }
            set { m_dataQuestCode = value; Dirty = true; }
        }

        /// <summary>
        /// step description and what step it is given. 
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string Description
        {
            get { return m_Description; }
            set { m_Description = value; Dirty = true; }
        }

        /// <summary>
        /// Type of each step (kill, give, collect, etc)		
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public byte StepType
        {
            get { return m_stepType; }
            set { m_stepType = value; Dirty = true; }
        }

        /// <summary>
        /// how many times goal must be repeated to be achieved
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public ushort RepeatNo
        {
            get { return m_repeatNo; }
            set { m_repeatNo = value; Dirty = true; }
        }

        /// <summary>
        /// Name of the target for each step		
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string TargetName
        {
            get { return m_targetName; }
            set { m_targetName = value; Dirty = true; }
        } 

        [DataElement(AllowDbNull = false)]
        public ushort TargetRegionID
        {
            get { return m_TargetRegionID; }
            set { m_TargetRegionID = value; Dirty = true; }
        }

        /// <summary>
        /// Text a target will say to player 		
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string TargetText
        {
            get { return m_targetText; }
            set { m_targetText = value; Dirty = true; }
        }

        /// <summary>
        /// Text required to advance to the next step
        /// Format: Step 1 Text|Step 2 Text
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string AdvanceText
        {
            get { return m_advanceText; }
            set { m_advanceText = value; Dirty = true; }
        }

        /// <summary>
        /// ItemTemplate id_nb to be collected to finish the current step
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string CollectItemTemplate
        {
            get { return m_collectItemTemplate; }
            set { m_collectItemTemplate = value; Dirty = true; }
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

        //the following is used for adding the quest marker on the map // patch 0026
        /// <summary>
        /// Xloc of a goal target. Used to display red dot on map
        /// Value is from the /loc command
        /// Format: value1|value2|value3
        /// can be 0 for the interactFinish goal
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int XOffset
        {
            get { return m_xOffset; }
            set { m_xOffset = value; Dirty = true; }
        }
        /// <summary>
        /// Yloc of a goal target. Used to display red dot on map
        /// Value is from the /loc command
        /// Format: value1|value2|value3
        /// can be 0 for the interactFinish goal
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int YOffset
        {
            get { return m_yOffset; }
            set { m_yOffset = value; Dirty = true; }
        }
        /// <summary>
        /// ZoneID (not RegionID!) of a goal target. Used to display red dot on map        
        /// Format: value1|value2|value3
        /// can be 0 for the interactFinish goal
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int ZoneID
        {
            get { return m_zoneID; }
            set { m_zoneID = value; Dirty = true; }
        }


        /// <summary>
        /// Used for sorting
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int Index
        {
            get { return m_index; }
            set { m_index = value; Dirty = true; }
        }

        /// <summary>
        /// Alternative goal group. 0 = this goal is individually required.
        /// Goals sharing a non-zero group are satisfied as a set when any one of them reaches its target.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public int GoalGroup
        {
            get { return m_goalGroup; }
            set { m_goalGroup = value; Dirty = true; }
        }



        [DataElement(AllowDbNull = true)]
        public string MessageOnAdvance
        {
            get;
            set;
        } 
        [DataElement(AllowDbNull = true)]
        public string InteractInternalIDs
        {
            get;
            set;
        }

        /// <summary>
        /// Serialized trigger definitions owned by this quest step.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string TriggersJson
        {
            get;
            set;
        }
    }
}
