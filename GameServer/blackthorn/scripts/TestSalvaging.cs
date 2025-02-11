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
using DOL.GS.API;

namespace DOL.GS.GameEvents
{
    /// <summary>
    /// This class hold the Character Creation Custom Settings
    /// This is the best example on how to change Characters parameters on Creation.
    /// </summary>
    ///
    public static class TestSalvaging
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void Test()
        {

            List<DbItemTemplate> items = GameServer.Database.SelectAllObjects<DbItemTemplate>().ToList();

            DbAccount acc = new DbAccount()
            {
                Language = "EN",
                Name = "test",
                Password = "tt",

            };
            GameClient client = new GameClient(null, null);
            client.Out = new DummyPacketLib();
            client.Account = acc;
            client.Account.Characters = new List<DbCoreCharacter>().ToArray();
            GamePlayer player = new GamePlayer(client, new DbCoreCharacter());

            var sCalc = new SalvageCalculator();
            List<DbItemTemplate> wearableItems = items.Where(a => (a.Object_Type >= (int)eObjectType._FirstArmor && a.Object_Type <= (int)eObjectType._LastArmor) || (a.Object_Type >= (int)eObjectType._FirstWeapon && a.Object_Type <= (int)eObjectType._LastWeapon)).ToList();
            foreach (DbItemTemplate item in wearableItems.OrderBy(a => a.Level))
            {
                GameInventoryItem DbInventoryItem = new GameInventoryItem(item);
                var response = sCalc.GetSalvage(player, DbInventoryItem, true);
                if (response.Count <= 0 || string.IsNullOrEmpty(response.Material))
                {
                    log.Error($"[SalvageTest] {item.Id_nb} - lvl:{item.Level} - {item.Name} can't salvage into anything? :(");
                }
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
            log.Info("[SalvageTest] Attempting");
            SalvageCalculator.Init();

            //FixBrokenStaffs();
            Test();
        }
    }
}