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

namespace DOL.GS.GameEvents
{
    public static class DowngradeItems
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void DowngradeItemss() {

            return;

            double downgradeMult = 0.75;
            double downgradeMultLower = 0.65; //dont go below this util

            int done = 0;
            List<DbItemTemplate> items = GameServer.Database.SelectAllObjects<DbItemTemplate>().ToList();
            foreach (DbItemTemplate item in items)
            {
                double startUtil = ItemUtilityCalculator.GetTotalUtility(item);
                if (startUtil == 0) continue;

           
                for (int bonusAttempt = 1; bonusAttempt <= 1000; bonusAttempt++)
                {
                    DbItemTemplate edited = item;
                    int randomBonusType = Util.Random(0, 9);
                    int bonusNow = edited.GetBonusAmount(randomBonusType);
                    if (bonusNow <= 1) continue;
                    int toRemove = Util.Random(1, bonusNow / 2);

                    edited.SetBonusAmount2(randomBonusType, bonusNow - toRemove);

                    double endUtil = ItemUtilityCalculator.GetTotalUtility(edited);

                    if (endUtil >= startUtil * downgradeMultLower && endUtil <= startUtil * downgradeMult)
                    {
                        GameServer.Database.ExecuteNonQuery($"update DbItemTemplate set Bonus1 = {edited.Bonus1}, Bonus2 = {edited.Bonus2}, Bonus3 = {edited.Bonus3}, Bonus4 = {edited.Bonus4}, Bonus5 = {edited.Bonus5}, Bonus6 = {edited.Bonus6}, Bonus7 = {edited.Bonus7}, Bonus8 = {edited.Bonus8}, Bonus9 = {edited.Bonus9}, Bonus10 = {edited.Bonus10} where Id_nb = '{GameServer.Database.Escape(edited.Id_nb)}'");

                        System.Diagnostics.Debug.WriteLine($"Downgraded {item.Name} from {startUtil} to {endUtil} :) on attempt {bonusAttempt}");
                        break;
                    } else if (bonusAttempt == 1000)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed :( {item.Name} at max attempt");
                    }
                }
                
            }
        }
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            //log.Info("Generating static data");
            //DowngradeItemss();
        }
    }


}