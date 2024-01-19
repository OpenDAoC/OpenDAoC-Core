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
    [DataTable(TableName = "macrotemplate")]
    public class DBMacroTemplate : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string CreatorID
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public string CreatorName
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false, Index = true)]
        public string Name
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public string Command
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int IconType
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public int Icon
        {
            get;
            set;
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBMacroTemplate));

            Console.WriteLine("DBMacroTemplate DB registered!");
        }

    }
}
