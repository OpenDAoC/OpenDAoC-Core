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
    /// Holds the reward item templates for reward quests
    /// </summary>
    [DataTable(TableName = "rewardquestreward", PreCache =true)]
    public class DBRewardQuestReward : DataObject
    {
        private int m_questID;
        private string m_dataQuestCode;
        private string m_itemTemplateID;
        private bool m_isOptional;
        private string m_classRequirement;
        private int m_count;

        /// <summary>
        /// The ID of the quest this reward belongs to
        /// </summary>
        [DataElement(AllowDbNull = false, Index = true)]
        public int QuestID
        {
            get { return m_questID; }
            set { m_questID = value; Dirty = true; }
        }

        /// <summary>
        /// Stable quest code. When present, this takes priority over QuestID.
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 255, Index = true)]
        public string DataQuestCode
        {
            get { return m_dataQuestCode; }
            set { m_dataQuestCode = value; Dirty = true; }
        }

        /// <summary>
        /// The ID of the item template for this reward
        /// </summary>
        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string ItemTemplateID
        {
            get { return m_itemTemplateID; }
            set { m_itemTemplateID = value; Dirty = true; }
        }

        /// <summary>
        /// Whether this reward is optional (player can choose) or not
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public bool IsOptional
        {
            get { return m_isOptional; }
            set { m_isOptional = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true, Varchar = 100)]
        public string ClassRequirement
        {
            get { return m_classRequirement; }
            set { m_classRequirement = value; Dirty = true; }
        }

        /// <summary>
        /// How many of the item to hand over. 0 or 1 both mean a single item, in which case the
        /// template's own PackSize applies. Anything higher overrides the pack size for this reward
        /// only, so a stack can be granted without cloning the item template.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int Count
        {
            get { return m_count; }
            set { m_count = value; Dirty = true; }
        }
    }
}
