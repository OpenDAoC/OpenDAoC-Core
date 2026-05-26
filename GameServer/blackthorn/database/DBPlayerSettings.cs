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
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Bans table
    /// </summary>
    [DataTable(TableName = "player_settings")]
    public class DBPlayerSettings : DataObject
    {
        private string m_playerId;
        private long m_worldCmMoney;
        private long m_ExplorationExpThisLevel;

        private int m_frontierMonsterSlayingPoints;

        [DataElement(AllowDbNull = false, Index = true)]
        [PrimaryKey]
        public string PlayerID
        {
            get
            {
                return m_playerId;
            }
            set
            {
                m_playerId = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public long WorldCMMoney
        {
            get
            {
                return m_worldCmMoney;
            }
            set
            {
                m_worldCmMoney = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public long CraftExpThisLevel
        { 
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public long EnhanceExpThisLevel
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public long ExplorationExpThisLevel
        {
            get
            {
                return m_ExplorationExpThisLevel;
            }
            set
            {
                m_ExplorationExpThisLevel = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public string ExperienceSourceDataThisLevel
        {
            get;
            set;
        } = "{}";

        [DataElement(AllowDbNull = false)]
        public long RealmHonorPoints
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public long SpentRealmHonorPoints
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ExplorationItemsUsedThisLevel
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public long PersonalBountyPool
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public long StealableBountyPool
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int TotalEffort
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastBountyUpdate
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidTotalEffort
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidPlayerKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidLordKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidGuardKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidMobKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastThidUpdate
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public bool ReceivedXPCurveFreeLevel { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool OFBolsterEnabled { get; set; }

        [DataElement(AllowDbNull = false)]
        public int FrontierMonsterSlayingPoints
        {
            get { return m_frontierMonsterSlayingPoints; }
            set
            {
                if (m_frontierMonsterSlayingPoints != value)
                {
                    m_frontierMonsterSlayingPoints = value;
                    Dirty = true;
                }
            }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastFSMReset
        {
            get;
            set;
        }
        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBPlayerExplored));

            Console.WriteLine("DBPlayerSettings DB registered!");
        }

    }
}
