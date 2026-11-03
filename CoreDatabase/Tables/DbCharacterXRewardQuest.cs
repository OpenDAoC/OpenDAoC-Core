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
using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Holds all the GenericQuests available
    /// </summary>
    [DataTable(TableName = "CharacterXRewardQuest")]

    public class DbCharacterXRewardQuest : DataObject
    {
        private int m_id;
        private string m_characterID;
        private int m_dataQuestID;
        private string m_dataQuestCode;
        private short m_step;
        private short m_count;
        private string m_customPropertiesString;
        private DateTime m_lastCompletedUtc;
        private DateTime m_dailyWindowStartUtc;
        private short m_dailyWindowCount;

        public DbCharacterXRewardQuest()
        {
        }

        /// <summary>
        /// Create a new entry for this quest
        /// </summary>
        /// <param name="characterID"></param>
        /// <param name="dataQuestID"></param>
        public DbCharacterXRewardQuest(string characterID, int dataQuestID)
        {
            m_characterID = characterID;
            m_dataQuestID = dataQuestID;
            m_step = 1;
            m_count = 0;
        }

        public DbCharacterXRewardQuest(string characterID, int dataQuestID, string dataQuestCode)
            : this(characterID, dataQuestID)
        {
            m_dataQuestCode = dataQuestCode;
        }

        [PrimaryKey(AutoIncrement = true)]
        public int ID
        {
            get { return m_id; }
            set { m_id = value; }
        }

        /// <summary>
        /// DOLCharacters_ID of this player
        /// </summary>
        [DataElement(Varchar = 100, AllowDbNull = false, Index = true)]
        public string Character_ID
        {
            get { return m_characterID; }
            set { m_characterID = value; Dirty = true; }
        }

        /// <summary>
        /// The ID of the DataQuest
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int DataQuestID
        {
            get { return m_dataQuestID; }
            set { m_dataQuestID = value; Dirty = true; }
        }

        /// <summary>
        /// Stable quest code for JSON quests. When present, this takes priority over DataQuestID.
        /// </summary>
        [DataElement(Varchar = 255, AllowDbNull = true, Index = true)]
        public string DataQuestCode
        {
            get { return m_dataQuestCode; }
            set { m_dataQuestCode = value; Dirty = true; }
        }

        /// <summary>
        /// 0 = completed
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public short Step
        {
            get { return m_step; }
            set { m_step = value; Dirty = true; }
        }

        /// <summary>
        /// How many times has this player done this quest?
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public short Count
        {
            get { return m_count; }
            set { m_count = value; Dirty = true; }
        }

        /// <summary>
        /// Custom properties string
        /// </summary>
        [DataElement(AllowDbNull = true, Unique = false)]
        public string CustomPropertiesString
        {
            get
            {
                return m_customPropertiesString;
            }
            set
            {
                Dirty = true;
                m_customPropertiesString = value;
            }
        }

        /// <summary>
        /// UTC instant this player last completed this quest. DateTime.MinValue when never completed.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public DateTime LastCompletedUtc
        {
            get { return m_lastCompletedUtc; }
            set { m_lastCompletedUtc = value; Dirty = true; }
        }

        /// <summary>
        /// UTC start of the daily rotation window <see cref="DailyWindowCount"/> counts completions
        /// in. DateTime.MinValue on a quest outside the daily rotation, and on one that has not been
        /// completed since the column was added.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public DateTime DailyWindowStartUtc
        {
            get { return m_dailyWindowStartUtc; }
            set { m_dailyWindowStartUtc = value; Dirty = true; }
        }

        /// <summary>
        /// How many times this player completed this quest inside the window named by
        /// <see cref="DailyWindowStartUtc"/>. Counted apart from <see cref="Count"/>, the lifetime
        /// total, because the daily allowance is spent per window.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public short DailyWindowCount
        {
            get { return m_dailyWindowCount; }
            set { m_dailyWindowCount = value; Dirty = true; }
        }
    }
}
