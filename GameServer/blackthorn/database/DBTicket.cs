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
using Newtonsoft.Json;

namespace DOL.Database
{
    [DataTable(TableName = "ticket")]
    public class DBTicket : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string OwnerID { get; set; }

        [DataElement(AllowDbNull = true)]
        public string OwnerName { get; set; }

        [DataElement(AllowDbNull = true)]
        public string OwnerType { get; set; }

        [DataElement(AllowDbNull = true, Index = true)]
        public string AssignedTo { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public string ID { get; set; }


        [DataElement(AllowDbNull = false)]
        public string Title { get; set; }

        [DataElement(AllowDbNull = false)]
        public string Description { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Type { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Category { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Priority { get; set; }

        [DataElement(AllowDbNull = true)]
        public string Metadata { get; set; }
        [DataElement(AllowDbNull = true)]
        public string Status { get; set; }

        // Staff-only investigation notes. Never include this field in community/player responses.
        [DataElement(AllowDbNull = true)]
        public string DevNotes { get; set; }

        [DataElement(AllowDbNull = true)]
        public string DiscordThreadID { get; set; }

        [DataElement(AllowDbNull = true)]
        public string ForumPostUrl { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Votes { get; set; } = 0;

        [DataElement(AllowDbNull = false)]
        public int Views { get; set; } = 0;

        private DateTime m_creationDate;

        // Community ticket list queries filter by Type and order by CreatedAt.
        // Keep that hot path indexed in the database.
        [DataElement(AllowDbNull = false, IndexColumns = "Type")]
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
            GameServer.Database.RegisterDataObject(typeof(DBTicket));

        }
    }
}
