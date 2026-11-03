
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;
using DOL.GS.ServerProperties;
using log4net;
using Microsoft.Extensions.Primitives;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using static DOL.GS.API.ApiHost;

namespace DOL.GS.GameEvents
{
    public class StoredCraftingData
    {
        public int realm
        {
            get;
            set;
        }
        public Response response
        {
            get;
            set;
        }
        public int type
        {
            get;
            set;
        }

    }
    public static class DumpCraftingData
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);



        public static List<StoredCraftingData> SkillData = new List<StoredCraftingData>();

        public static ConcurrentDictionary<string, List<(DbItemTemplate item, int count)>> IngredientIdXIngredients = new ConcurrentDictionary<string, List<(DbItemTemplate item, int count)>>();

        public static ConcurrentDictionary<string, DbCraftedItem> CraftedItemsCache = new ConcurrentDictionary<string, DbCraftedItem>();

        static Lock scriptLock = new Lock();
        public static void StartScript(List<DbItemTemplate> allItemssfdsd)
        {
            log.Info("Generating static data");
            SkillData.Clear();
            CraftedItemsCache.Clear();
            IngredientIdXIngredients = new ConcurrentDictionary<string, List<(DbItemTemplate item, int count)>>();
            var allCraftedItems = GameServer.Database.SelectAllObjects<DbCraftedItem>().ToList();
            foreach (var craftedItem in allCraftedItems)
            {
                string key = $"{craftedItem.Id_nb}_{craftedItem.CraftingSkillType}";
                CraftedItemsCache.AddOrUpdate(key, _ => craftedItem, (e, t) => craftedItem);
            }

            var allCraftedXItems = GameServer.Database.SelectAllObjects<DbCraftedXItem>().ToList();

            List<DbItemTemplate> ingredientItems = GameServer.Database.SelectObjectsRaw<DbItemTemplate>($"Id_nb in (SELECT IngredientId_nb AS id_nb FROM craftedxitem)");
            List<DbItemTemplate> craftedItems = GameServer.Database.SelectObjectsRaw<DbItemTemplate>($"Id_nb in (SELECT Id_nb AS id_nb FROM crafteditem)");
            List<DbItemTemplate> allItems = new List<DbItemTemplate>();
      
            allItems.AddRange(ingredientItems);
            allItems.AddRange(craftedItems);
            var recipeIds = new HashSet<string>(allCraftedItems.Select(a => a.Id_nb), StringComparer.OrdinalIgnoreCase);
            var ingredientIds = new HashSet<string>(allCraftedXItems.Select(a => a.IngredientId_nb), StringComparer.OrdinalIgnoreCase);
            foreach (var item in allItems)
            {
                bool recipeExists = recipeIds.Contains(item.Id_nb);
                bool ingredientExists = ingredientIds.Contains(item.Id_nb);

                if (!recipeExists && !ingredientExists) {
                   // allItems.Remove(item);
                    continue;
                }
                item.Id_nb = item.Id_nb.ToLower();
            }
            foreach (var ci in allCraftedXItems)
            {
                ci.IngredientId_nb = ci.IngredientId_nb.ToLower();
                ci.CraftedItemId_nb = ci.CraftedItemId_nb.ToLower();
            }
            foreach (var ci in allCraftedItems)
            {
                ci.Id_nb = ci.Id_nb.ToLower(); 
            }

            // First entry wins, matching the List.Find/FirstOrDefault scans these replace.
            var itemsById = new Dictionary<string, DbItemTemplate>(allItems.Count);
            foreach (var item in allItems)
            {
                if (item.Id_nb != null)
                    itemsById.TryAdd(item.Id_nb, item);
            }
            var ingredientsByCraftedId = allCraftedXItems.ToLookup(a => a.CraftedItemId_nb);

            log.Info($"Getting cooked items");
            foreach (var craftTypeGroup in allCraftedItems.GroupBy(a => a.CraftingSkillType))
            {
                List<CraftItem> cookedCraftItems = new List<CraftItem>();
                List<CraftIngredient> typeIngredients = new List<CraftIngredient>();
                var typeIngredientsById = new Dictionary<string, CraftIngredient>();
                foreach (var dbCraftItem in craftTypeGroup.ToList())
                {
                    //   if (dbCraftItem.CraftedItemID != "6775") continue;
                    itemsById.TryGetValue(dbCraftItem.Id_nb, out DbItemTemplate item);
                    if (item == null)
                    {
                        // log.Error($"Couldn't find {dbCraftItem.Id_nb}!!!");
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
                        ingredients = new List<CraftItemIngredient>(),
                        item = craftItemAppItem,

                    };
                    var ingredientsCraftedXItems = ingredientsByCraftedId[dbCraftItem.Id_nb];
                    List<(DbItemTemplate item, int count)> loopIngredientItems = new List<(DbItemTemplate item, int count)>();
                    foreach (var ingredient in ingredientsCraftedXItems)
                    {
                        itemsById.TryGetValue(ingredient.IngredientId_nb, out DbItemTemplate ingredientItem);
                        if (ingredientItem == null)
                        {
                            //log.Error($"Couldn't find ingredientItem {ingredient.IngredientId_nb}!!!");
                            continue;
                        }/*
                    DbInventoryItem tI = new DbInventoryItem(ingredientItem);
                    AppInventoryItem ingredappItem = new AppInventoryItem(tI);*/

                        if (!typeIngredientsById.ContainsKey(ingredient.IngredientId_nb))
                        {
                            var newIngredient = new CraftIngredient()
                            {
                                id_nb = ingredient.IngredientId_nb.ToLower(),
                                model = ingredientItem.Model,
                                name = ingredientItem.Name,
                                price = ingredientItem.UnitPrice
                            };
                            typeIngredients.Add(newIngredient);
                            typeIngredientsById.TryAdd(newIngredient.id_nb, newIngredient);
                        }
                        if (craftItem.ingredients.Exists(A => A.id_nb == ingredient.IngredientId_nb)) continue;

                        craftItem.ingredients.Add(new CraftItemIngredient()
                        {
                            count = ingredient.Count,
                            id_nb = ingredient.IngredientId_nb,
                        });
                        loopIngredientItems.Add((ingredientItem, ingredient.Count));
                    }
                    if (!IngredientIdXIngredients.ContainsKey(dbCraftItem.Id_nb))
                    {

                        IngredientIdXIngredients.TryAdd(dbCraftItem.Id_nb, loopIngredientItems);
                    } 

                    cookedCraftItems.Add(craftItem);
                }
                string name = "noname" + craftTypeGroup.Key;
                switch (craftTypeGroup.Key)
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
                        name = ((eCraftingSkill)craftTypeGroup.Key).ToString().ToLower();
                        break;
                }
                log.Info($"Done {craftTypeGroup.Key}");
                Response response = new Response()
                {
                    recipes = cookedCraftItems.ToList(),
                    ingredients = typeIngredients
                };
                System.IO.File.WriteAllText($"craft_{name}.json", System.Text.Json.JsonSerializer.Serialize(response));

                foreach (var realmGrp in cookedCraftItems.GroupBy(a => a.realm))
                {
                    Response response2 = new Response()
                    {
                        recipes = realmGrp.ToList(),
                        ingredients = typeIngredients
                    };
                    System.IO.File.WriteAllText($"craft_{name}_{realmGrp.Key}.json", System.Text.Json.JsonSerializer.Serialize(response2));
                    SkillData.Add(new StoredCraftingData()
                    {
                        realm = realmGrp.Key,
                        type = craftTypeGroup.Key,
                        response = response2
                    });


                }

            }
            


        }
    }
    public class Response
    {
        public List<CraftItem> recipes
        {
            get;
            set;
        }
        public List<CraftIngredient> ingredients
        {
            get;
            set;
        }
    }
    public class CraftIngredient
    {

        public string id_nb { get; set; }
        public string name { get; set; }
        public int model { get; set; }
        public long price { get; set; }
    }
    public class CraftItem
    {
        public int id { get; set; }
        public string id_nb { get; set; }
        public string name { get; set; }
        public int model { get; set; }
        public int skill { get; set; }
        public int realm { get; set; }
        public List<CraftItemIngredient> ingredients { get; set; }

        public AppInventoryItem item { get; set; }

    }
    public class CraftItemIngredient
    {
        public string id_nb { get; set; }
        public int count { get; set; }

    }
}
