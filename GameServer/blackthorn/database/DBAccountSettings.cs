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
    /// Account settings table
    /// </summary>
    [DataTable(TableName = "account_settings")]
    public class DBAccountSettings : DataObject
    {
        private string m_accountName;
        private string m_discordID;
        private string m_discordUsername;
        private DateTime m_creationDate;

        [DataElement(AllowDbNull = false, Index = true)]
        [PrimaryKey]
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

        [DataElement(AllowDbNull = true, Index = true)]
        public string DiscordID
        {
            get
            {
                return m_discordID;
            }
            set
            {
                m_discordID = value;
            }
        }

        [DataElement(AllowDbNull = true)]
        public string DiscordUsername
        {
            get
            {
                return m_discordUsername;
            }
            set
            {
                m_discordUsername = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public bool QuestRumorsDisabled { get; set; }

        private int m_killSpamMode;

        // Zero is Global, including accounts created before this column existed.
        [DataElement(AllowDbNull = false)]
        public int KillSpamMode
        {
            get => m_killSpamMode;
            set { m_killSpamMode = value; Dirty = true; }
        }

        /// <summary>
        /// The character this account shares realm points with, as a character id, or null when
        /// nothing is set. Held per account rather than per character because the Realm Point
        /// Sharing bonus applies to whichever character of the realm is being played.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string RealmPointShareTarget { get; set; }

        /// <summary>
        /// When any character of the account last earned realm points fighting for each realm, to
        /// keep an account from helping one realm's RvR objective straight after fighting for
        /// another. See <see cref="RvrObjectiveRealmLockout"/>.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public DateTime LastRealmPointsAlbion { get; set; }

        [DataElement(AllowDbNull = true)]
        public DateTime LastRealmPointsMidgard { get; set; }

        [DataElement(AllowDbNull = true)]
        public DateTime LastRealmPointsHibernia { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime CreatedAt
        {
            get { return m_creationDate; }
            set
            {
                Dirty = true;
                m_creationDate = value;
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBAccountSettings));

        }
    }
}
