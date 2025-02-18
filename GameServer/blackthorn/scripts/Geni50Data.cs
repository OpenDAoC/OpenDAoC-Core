/*
 * 
 * ATLAS Events
 *
 */
using System;
using System.Reflection;
using log4net;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.RealmAbilities;
using System.Dynamic;
using DOL.GS.SalvageCalc;
using DOL.GS.PacketHandler;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Primitives;
using System.IO;

namespace DOL.GS.GameEvents
{
    /// <summary>
    /// This class hold the Character Creation Custom Settings
    /// This is the best example on how to change Characters parameters on Creation.
    /// </summary>
    ///
    public static class Geni50Data
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
 
         
        /// <summary>
        /// Register Character Creation Events
        /// </summary>
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("Generating  i50 data");

            DbMerchantItem list = GameServer.Database.FindObjectByKey<DbMerchantItem>("safsdf");
            if (list == null)
            {

            }
            List<eRealm> realms = new List<eRealm>() { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };

        }
    }
}