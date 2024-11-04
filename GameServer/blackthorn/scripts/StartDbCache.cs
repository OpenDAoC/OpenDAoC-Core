using DOL.Events;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DOL.GS;
using log4net;
using System.Reflection;
using DOL.Database;
using DOL.GS.GameEvents;

namespace DOL.GS.Scripts
{
    //caches db items at serverload, so multiple scripts can use them
    public class StartDbCache
    {

        public static List<DbItemTemplate> Items = new List<DbItemTemplate>();

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("Loading db cache");
            Items = GameServer.Database.SelectAllObjects<DbItemTemplate>().ToList();

            DumpCraftingData.StartScript();
        }
    }
}
