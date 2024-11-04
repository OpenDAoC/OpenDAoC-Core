using DOL.Database;
using DOL.Events; 
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS.Blackhtorn
{
    public class TriggerManager
    {
        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            Load();
        }

        public static List<Trigger> Triggers
        {
            get;
            set;
        }

        public static void Load()
        {
            Triggers = new List<Trigger>();
            var dbTriggers = GameServer.Database.SelectAllObjects<DBTrigger>();
            foreach (DBTrigger dbTrigger in dbTriggers)
            {
                Trigger trigger = new Trigger(dbTrigger);
                trigger.Load();
                Triggers.Add(trigger);
            }




        }
    }
}
