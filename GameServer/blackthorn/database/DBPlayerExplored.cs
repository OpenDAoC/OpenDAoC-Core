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
    [DataTable(TableName = "player_explored")]
    public class DBPlayerExplored : DataObject
    {
        private string m_playerId;
        private string m_entityId;
        private string m_accountName;
        private DateTime m_date;

        [DataElement(AllowDbNull = false, Index = true)]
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

        [DataElement(AllowDbNull = false, Index = true)]
        public string EntityID
        {
            get
            {
                return m_entityId;
            }
            set
            {
                m_entityId = value;
            }
        }
        [DataElement(AllowDbNull = false)]
        public string Type
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public DateTime Date
        {
            get
            {
                return m_date;
            }
            set
            {
                m_date = value;
            }
        }

        [DataElement(AllowDbNull = true, Index = true)]
        public string AccountName
        {
            get
            {
                return m_accountName;
            }
            set
            {
                m_accountName = value;
            }
        }
        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBPlayerExplored));

            Console.WriteLine("exploredentity DB registered!");
        }

    }
}
