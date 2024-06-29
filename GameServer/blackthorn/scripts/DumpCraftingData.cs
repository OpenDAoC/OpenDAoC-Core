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
using static DOL.GS.API.ApiHost;
using DOL.GS.API;

namespace DOL.GS.GameEvents
{
    public static class DumpCraftingData
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            return;

            log.Info("Generating static data");
            var allCraftedItems = GameServer.Database.SelectAllObjects<DbCraftedItem>();

            var allCraftedXItems = GameServer.Database.SelectAllObjects<DbCraftedXItem>();
            var allItems = GameServer.Database.SelectAllObjects<DbItemTemplate>();

            List<CraftItem> cookedCraftItems = new List<CraftItem>();

            log.Info($"Getting cooked items");
            foreach (var dbCraftItem in allCraftedItems)
            {
                DbItemTemplate item = allItems.Where(a => a.Id_nb.ToLower() == dbCraftItem.Id_nb.ToLower()).FirstOrDefault();
                if (item == null)
                {
                    log.Error($"Couldn't find {dbCraftItem.Id_nb}!!!");
                    continue;
                }
                DbInventoryItem ta = new DbInventoryItem(item);
                AppInventoryItem craftItemAppItem = new AppInventoryItem(ta);
                craftItemAppItem.id_nb = "";
                CraftItem craftItem = new CraftItem()
                {
                    id = int.Parse(dbCraftItem.CraftedItemID),
                    id_nb = item.Id_nb,
                    name = item.Name,
                    model = item.Model,
                    realm = (int)item.Realm,
                    skill = dbCraftItem.CraftingLevel,
                    skillType = dbCraftItem.CraftingSkillType,
                    ingredients = new List<CraftItemIngredient>(),
                    item = craftItemAppItem
                };
                var ingredientsCraftedXItems = allCraftedXItems.Where(a => a.CraftedItemId_nb.ToLower() == dbCraftItem.Id_nb.ToLower());
                foreach (var ingredient in ingredientsCraftedXItems)
                {
                    DbItemTemplate ingredientItem = allItems.Where(a => a.Id_nb.ToLower() == ingredient.IngredientId_nb.ToLower()).FirstOrDefault();
                    if (ingredientItem == null)
                    {
                        log.Error($"Couldn't find ingredientItem {ingredient.IngredientId_nb}!!!");
                        continue;
                    }/*
                    DbInventoryItem tI = new DbInventoryItem(ingredientItem);
                    AppInventoryItem ingredappItem = new AppInventoryItem(tI);*/
                    craftItem.ingredients.Add(new CraftItemIngredient()
                    {
                        count = ingredient.Count,
                        id_nb  = ingredient.IngredientId_nb,
                        name = ingredientItem.Name,
                        model = ingredientItem.Model,
                        //item = ingredappItem
                    });
                }
                cookedCraftItems.Add(craftItem);


            }
            
            log.Info($"got cooked items");
            foreach (var grp in cookedCraftItems.GroupBy(a => a.skillType))
            {
                string name = "noname" + grp.Key;
                switch (grp.Key)
                {
                    case (int)eCraftingSkill.Alchemy:
                        name = "alchemy";
                        break;
                    case (int)eCraftingSkill.ArmorCrafting:
                        name = "armorcraft";
                        break;
                    case (int)eCraftingSkill.WeaponCrafting:
                        name = "weaponcraft";
                        break;
                    case (int)eCraftingSkill.SpellCrafting:
                        name = "spellcraft";
                        break;
                    case (int)eCraftingSkill.Tailoring:
                        name = "tailoring";
                        break;
                    case (int)eCraftingSkill.Fletching:
                        name = "fletching";
                        break;
                    case (int)eCraftingSkill.HerbalCrafting:
                        name = "herbal";
                        break;
                    case (int)eCraftingSkill.WoodWorking:
                        name = "woodworking";
                        break;
                    default:
                        name = ((eCraftingSkill)grp.Key).ToString().ToLower();
                        break;
                }
                log.Info($"Done {grp.Key}");
                System.IO.File.WriteAllText($"craft_{name}.json", Newtonsoft.Json.JsonConvert.SerializeObject(grp.ToList()));
            }


        }
    }
    public class CraftItem
    {
        public int id { get; set; }
        public string id_nb { get; set; }
        public string name { get; set; }
        public int model { get; set; }
        public int skill { get; set; }
        public int skillType { get; set; }
        public int realm { get; set; }
        public List<CraftItemIngredient> ingredients { get; set; }

        public AppInventoryItem item { get; set; }

    }
    public class CraftItemIngredient
    {
        public string id_nb { get; set; }
        public string name { get; set; }
        public int count { get; set; }
        public int model { get; set; }
        public AppInventoryItem item { get; set; }

    }
}