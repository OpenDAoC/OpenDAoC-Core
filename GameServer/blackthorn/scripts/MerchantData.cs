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

        private static HashSet<string> merchantItemIdnbs = new(StringComparer.OrdinalIgnoreCase);
        public static bool IsSoldOnMerchant(GameInventoryItem item)
        {
            if (item == null)
            {
                return false;
            }

            return (!string.IsNullOrEmpty(item.Id_nb) && merchantItemIdnbs.Contains(item.Id_nb))
                || (!string.IsNullOrEmpty(item.ITemplate_Id) && merchantItemIdnbs.Contains(item.ITemplate_Id));
        }

        public static bool IsSoldOnMerchant(DbInventoryItem item)
        {
            if (item == null)
            {
                return false;
            }

            return (!string.IsNullOrEmpty(item.Id_nb) && merchantItemIdnbs.Contains(item.Id_nb))
                || (!string.IsNullOrEmpty(item.ITemplate_Id) && merchantItemIdnbs.Contains(item.ITemplate_Id));
        }

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);


        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("Generating MerchantData");

            merchantItemIdnbs = GameServer.Database.SelectAllObjects<DbMerchantItem>()
                .Select(a => a.ItemTemplateID)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        }
    }


}
