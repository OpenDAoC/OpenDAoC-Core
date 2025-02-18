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
    public static class MerchantData
    {

        static List<string> merchantItemIdnbs = new List<string>();
        public static bool IsSoldOnMerchant(GameInventoryItem item)
        {
            //this might be weirdly slow? hmm
            return merchantItemIdnbs.Contains(item.Id_nb) || merchantItemIdnbs.Contains(item.ITemplate_Id);
        }
        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);


        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("Generating MerchantData");

            merchantItemIdnbs = GameServer.Database.SelectAllObjects<DbMerchantItem>().Select(a => a.ItemTemplateID).ToList();

        }
    }


}