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
    /// Database table for flattened quest data storage
    /// Contains serialized quest information with associated triggers and trigger results
    /// </summary>
    [DataTable(TableName = "QuestFlat")]
    public class DbQuestFlat : DataObject
    {
        private int m_id;
        private string m_data;

        /// <summary>
        /// Create a new DbQuestFlat instance
        /// </summary>
        public DbQuestFlat()
        {
            m_id = 0;
            m_data = string.Empty;
        }

        /// <summary>
        /// The unique identifier for this quest flat record
        /// </summary>
        [PrimaryKey(AutoIncrement = true)]
        public int ID
        {
            get { return m_id; }
            set 
            { 
                Dirty = true;
                m_id = value; 
            }
        }

        /// <summary>
        /// JSON data containing flattened quest information
        /// Expected format:
        /// {
        ///   "quest": DBRewardQuest schema,
        ///   "triggers": DBTrigger[] schema,
        ///   "triggerResults": DBTriggerResult[] schema
        /// }
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public string Data
        {
            get { return m_data; }
            set 
            { 
                Dirty = true;
                m_data = value; 
            }
        }
    }
} 