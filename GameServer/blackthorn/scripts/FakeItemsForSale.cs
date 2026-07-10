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
using System.Threading.Tasks;
using DOL.GS.Scripts;
using Newtonsoft.Json;

namespace DOL.GS.GameEvents
{

    public static class FakeItemsForSale
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static async Task Detect()
        {
            return;
            log.Info($"[FakeItemsForSale] loading..");
            var items = GameServer.Database.SelectAllObjects<DbItemTemplate>();
            var lootItems = GameServer.Database.SelectAllObjects<DbLootTemplate>();
            int done = 0;
            foreach (DbItemTemplate item in items)
            {
                if (item.Object_Type == 0) continue;
                DbLootTemplate loot = lootItems.Where(a => a.ItemTemplateID == item.Id_nb).FirstOrDefault();
                if (loot == null) continue;

                GameInventoryItem dbItem = new GameInventoryItem(item);
                dbItem.OwnerID = "fake-system-forsale";
                dbItem.OwnerLot = 0;
                dbItem.AllowAdd = true;
                dbItem.SlotPosition = 1500;
                dbItem.ListedTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (item.Utility == 0) item.Utility = ItemUtilityCalculator.GetTotalUtility(item);


                dbItem.SellPrice = (int)((item.Utility * item.Utility * item.Utility * item.Utility) / 3);
                if (GlobalConstants.IsArmor(dbItem.Object_Type) || GlobalConstants.IsWeapon(dbItem.Item_Type))
                {
                    if (dbItem.SellPrice == 0)
                    {
                        dbItem.SellPrice = 10000;
                    }
                }
                if (dbItem.SellPrice <= 0) dbItem.SellPrice = 100000;
                GameServer.Database.AddObject(dbItem);

                done += 1;
              //  if (done >= 500) break;
            }
        }

        /// <summary>
        /// Register Character Creation Events
        /// </summary>
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("FakeItemsForSale");
            await Detect();


        }
    }
}