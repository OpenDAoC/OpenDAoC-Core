using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Commands;
using log4net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.Tests
{
    public class TestManager
    {
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Console.WriteLine($"Running Blackthorn Tests");

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>("geshi");
            if (account == null)
            {
                Error($"Account missing");
                return;
            }
            Console.WriteLine(account.Name);
            DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>("bc551aef-5c8b-4cd1-8400-5d2a79724271");
            if (character == null)
            {
                Error($"character missing");
                return;
            }


        }

        public static void Error(string msg)
        {
            Console.WriteLine($"Error - {msg}");
        }
    }
}
