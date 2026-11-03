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

namespace DOL.GS.GameEvents
{
    public static class CraftingDetector
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static async Task Detect()
        {
            return;
            log.Info($"[CraftingDetector] loading..");
            List<DbCraftedItem> craftedItems = GameServer.Database.SelectAllObjects<DbCraftedItem>().ToList();
            List<DbCraftedXItem> craftedItemIngredients = GameServer.Database.SelectAllObjects<DbCraftedXItem>().ToList();
            List<DbItemTemplate> items = GameServer.Database.SelectAllObjects<DbItemTemplate>().ToList();
            List<DbMerchantItem> merchantItems = GameServer.Database.SelectAllObjects<DbMerchantItem>().ToList();
            List<DbLootTemplate> lootTemplates = GameServer.Database.SelectAllObjects<DbLootTemplate>().ToList();
            List<DbMob> mobs = GameServer.Database.SelectAllObjects<DbMob>().ToList();

            log.Info($"[CraftingDetector] got {craftedItems.Count} craftedItems");
            List<string> itemIdnbs = items.Select(A => A.Id_nb.ToLower()).ToList();

            foreach (var ingredient in craftedItemIngredients)
            {
                //log.Info($"[CraftingDetector] ingredient {ingredient.IngredientId_nb}");
                if (!itemIdnbs.Contains(ingredient.IngredientId_nb.ToLower()))
                {
                    //temTemplate item = items.Where(a => a.Id_nb.ToLower() == ingredient.IngredientId_nb.ToLower()).FirstOrDefault();
                    log.Error($"[CraftingDetector] Could not find ingredient item {ingredient.IngredientId_nb} in database for craftedItem!");
                    continue;
                }
                DbMerchantItem merchantItem = merchantItems.Where(a => a.ItemTemplateID.ToLower() == ingredient.IngredientId_nb.ToLower()).FirstOrDefault();
                DbLootTemplate loottemplate = lootTemplates.Where(a => a.ItemTemplateID.ToLower() == ingredient.IngredientId_nb.ToLower()).FirstOrDefault();
                if (merchantItem == null && loottemplate == null)
                {
                    log.Error($"[CraftingDetector] Ingredient {ingredient.IngredientId_nb} does not drop anywhere and is not sold anywhere!");
                    continue;
                }
                /*
                if (loottemplate == null && merchantItem != null)// && item.Price == 0)
                {
                    log.Warn($"[CraftingDetector] Ingredient {ingredient.IngredientId_nb} for craftedItem {craftedItem.Id_nb} is buyable on a merchant and is free!");
                }*/
                //log.Info($"Yay {ingredient.IngredientId_nb} is all good");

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
            log.Info("CraftDetectoooooor");
            await Detect();


        }
    }
}