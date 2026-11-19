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
using System.Runtime.ExceptionServices;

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
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("Generating MerchantData");

            merchantItemIdnbs = LoadMerchantItemIds(GameServer.Database);
        }

        internal static HashSet<string> LoadMerchantItemIds(IObjectDatabase database)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ExceptionDispatchInfo failure = null;
            // Only IDs are needed here. Avoid hydrating and snapshotting the full
            // MerchantItem table just to discard every other column.
            database.ExecuteReader("SELECT `ItemTemplateID` FROM `MerchantItem`", Array.Empty<QueryParameter>(), reader =>
            {
                try
                {
                    while (reader.Read())
                    {
                        if (reader.IsDBNull(0)) continue;
                        string id = reader.GetString(0);
                        if (!string.IsNullOrEmpty(id)) ids.Add(id);
                    }
                }
                catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            });
            failure?.Throw();
            return ids;
        }
    }


}
