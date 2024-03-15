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
    [DataTable(TableName = "mail")]
    public class DBMail : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string OwnerID
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false, Index = true)]
        public string SenderID
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public string Title
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public string Text
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public DateTime SentTime
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public int Money
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public string ItemID
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public string IconType
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = true)]
        public string IconID
        {
            get;
            set;
        }

        /// <summary>
        /// Only true when the money/item has been claimed
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public bool IsClaimed
        {
            get;
            set;
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBMail));

            Console.WriteLine("DBMail DB registered!");
        }

    }
}
