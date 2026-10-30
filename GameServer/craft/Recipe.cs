using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    public class Recipe
    {
        protected static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public readonly Lock Lock = new();

        private Ingredient[] ingredients;

        public DbItemTemplate Product { get; }
        public eCraftingSkill RequiredCraftingSkill { get; }
        public int Level { get; }
        public List<Ingredient> Ingredients => new List<Ingredient>(ingredients);
        internal ReadOnlySpan<Ingredient> IngredientSpan => ingredients;
        public bool IsForUniqueProduct { get; } = false;

        public Recipe(DbItemTemplate product, List<Ingredient> ingredients)
        {
            this.ingredients = ingredients.ToArray();
            Product = product;
        }

        public Recipe(DbItemTemplate product, List<Ingredient> ingredients, eCraftingSkill requiredSkill, int level, bool makeTemplated)
            : this(product, ingredients)
        {
            RequiredCraftingSkill = requiredSkill;
            Level = level;
            IsForUniqueProduct = !makeTemplated;
        }

        public long CostToCraft
        {
            get
            {
                long result = 0;
                foreach (var ingredient in ingredients)
                {
                    result += ingredient.Cost;
                }
                return result;
            }
        }

        public void SetRecommendedProductPriceInDB()
        {
            //blackthorn, this is forcibly disabled, we use UpdateItemPrices to update everything instead
            return;

            foreach (var ingredient in ingredients)
            {
                ingredient.Material.PackageID = "Crafting Material";
            }
            var product = Product;
            var totalPrice = CostToCraft;
            bool updatePrice = !(product.Name.EndsWith("metal bars") ||
                                 product.Name.EndsWith("leather square") ||
                                 product.Name.EndsWith("cloth square") ||
                                 product.Name.EndsWith("wooden boards"));

            if (product.PackageID.Contains("NoPriceUpdate"))
                updatePrice = false;

            if (updatePrice)
            {
                long pricetoset;
                var secondaryCraftingSkills = new List<eCraftingSkill>() { 
                    eCraftingSkill.MetalWorking, eCraftingSkill.LeatherCrafting, eCraftingSkill.ClothWorking, eCraftingSkill.WoodWorking
                };

                if (secondaryCraftingSkills.Contains(RequiredCraftingSkill))
                    pricetoset = Math.Abs((long)(totalPrice * 2 * Properties.CRAFTING_SECONDARYCRAFT_SELLBACK_PERCENT) / 100);
                else
                    pricetoset = Math.Abs(totalPrice * 2 * Properties.CRAFTING_SELLBACK_PERCENT / 100);

                if (pricetoset > 0 && product.Price != pricetoset)
                {
                    long currentPrice = product.Price;
                    product.Price = pricetoset;
                    product.AllowUpdate = true;
                    product.Dirty = true;
                    product.Id_nb = product.Id_nb.ToLower();
                    if (GameServer.Database.SaveObject(product))
                        log.Warn("Craft Price Correction: " + product.Id_nb + " rawmaterials price= " + totalPrice + " Current Price= " + currentPrice + ". Corrected price to= " + pricetoset);
                    else
                        log.Warn("Craft Price Correction Not SAVED: " + product.Id_nb + " rawmaterials price= " + totalPrice + " Current Price= " + currentPrice + ". Corrected price to= " + pricetoset);
                    GameServer.Database.UpdateInCache<DbItemTemplate>(product.Id_nb);
                    product.Dirty = false;
                    product.AllowUpdate = false;
                }
            }
        }
    }

    public class Ingredient
    {
        public int Count { get; }
        public DbItemTemplate Material { get; }

        public Ingredient(int count, DbItemTemplate ingredient)
        {
            Count = count;
            Material = ingredient;
        }

        public long Cost => Count * Material.Price;
    }

    public class RecipeDB
    {
        protected static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static Dictionary<ushort, Recipe> recipeCache = new Dictionary<ushort, Recipe>();
        private static Dictionary<ushort, DbCraftedItem> craftedItemsByDatabaseId = new Dictionary<ushort, DbCraftedItem>();
        private static Dictionary<string, DbCraftedItem> craftedItemsByIdNb = new Dictionary<string, DbCraftedItem>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, Dictionary<int, DbCraftedItem>> craftedItemsByIdNbAndSkill = new Dictionary<string, Dictionary<int, DbCraftedItem>>(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<DbCraftedItem> ReloadCraftedItemCache()
        {
            List<DbCraftedItem> craftedItems = GameServer.Database.SelectAllObjects<DbCraftedItem>().ToList();
            SetCraftedItemCache(craftedItems);
            return craftedItems;
        }

        private static void SetCraftedItemCache(IReadOnlyList<DbCraftedItem> craftedItems)
        {
            Dictionary<ushort, DbCraftedItem> byDatabaseId = new Dictionary<ushort, DbCraftedItem>();
            Dictionary<string, DbCraftedItem> byIdNb = new Dictionary<string, DbCraftedItem>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Dictionary<int, DbCraftedItem>> byIdNbAndSkill = new Dictionary<string, Dictionary<int, DbCraftedItem>>(StringComparer.OrdinalIgnoreCase);

            foreach (DbCraftedItem craftedItem in craftedItems)
            {
                if (ushort.TryParse(craftedItem.CraftedItemID, out ushort databaseId))
                    byDatabaseId.TryAdd(databaseId, craftedItem);

                if (string.IsNullOrWhiteSpace(craftedItem.Id_nb))
                    continue;

                byIdNb.TryAdd(craftedItem.Id_nb, craftedItem);

                if (!byIdNbAndSkill.TryGetValue(craftedItem.Id_nb, out Dictionary<int, DbCraftedItem> recipesBySkill))
                {
                    recipesBySkill = new Dictionary<int, DbCraftedItem>();
                    byIdNbAndSkill.Add(craftedItem.Id_nb, recipesBySkill);
                }

                recipesBySkill.TryAdd(craftedItem.CraftingSkillType, craftedItem);
            }

            Volatile.Write(ref craftedItemsByDatabaseId, byDatabaseId);
            Volatile.Write(ref craftedItemsByIdNb, byIdNb);
            Volatile.Write(ref craftedItemsByIdNbAndSkill, byIdNbAndSkill);
        }

        public static DbCraftedItem FindCraftedItem(string idNb, int craftingSkillType = 0)
        {
            if (string.IsNullOrWhiteSpace(idNb))
                return null;

            if (craftingSkillType == 0)
            {
                Volatile.Read(ref craftedItemsByIdNb).TryGetValue(idNb, out DbCraftedItem craftedItem);
                return craftedItem;
            }

            Dictionary<string, Dictionary<int, DbCraftedItem>> recipesByIdNbAndSkill = Volatile.Read(ref craftedItemsByIdNbAndSkill);
            if (!recipesByIdNbAndSkill.TryGetValue(idNb, out Dictionary<int, DbCraftedItem> recipesBySkill))
                return null;

            recipesBySkill.TryGetValue(craftingSkillType, out DbCraftedItem recipe);
            return recipe;
        }

        public static DbCraftedItem FindCraftedItem(ushort recipeDatabaseID)
        {
            Volatile.Read(ref craftedItemsByDatabaseId).TryGetValue(recipeDatabaseID, out DbCraftedItem recipe);
            return recipe;
        }

        public static Recipe FindBy(ushort recipeDatabaseID)
        {
            Recipe recipe;
            recipeCache.TryGetValue(recipeDatabaseID, out recipe);
            if (recipe != null)
            {
                //avoid repeated DB access for invalid recipes
                if (recipe.Product != null) return recipeCache[recipeDatabaseID];
                else throw new KeyNotFoundException("Recipe is marked as invalid. Check your logs for Recipe with ID " + recipeDatabaseID + ".");
            }

            try
            {
                recipe = LoadFromDB(recipeDatabaseID);
                return recipe;
            }
            catch (Exception e)
            {
                log.Error(e);
                recipe = NullRecipe;
                return recipe;
            }
            finally
            {
                if (Properties.CRAFTING_ADJUST_PRODUCT_PRICE && recipe != null)
                    recipe.SetRecommendedProductPriceInDB();
                recipeCache[recipeDatabaseID] = recipe;
            }

        }

        private static Recipe NullRecipe => new Recipe(null, null);

        private static Recipe LoadFromDB(ushort recipeDatabaseID)
        {

            string craftingDebug = string.Empty;
            
            DbCraftedItem dbRecipe = FindCraftedItem(recipeDatabaseID);
            if (dbRecipe == null)
            {
                craftingDebug = "[CRAFTING] No DBCraftedItem with ID " + recipeDatabaseID + " exists.";
                log.Warn(craftingDebug);
                return null;
                //throw new ArgumentException(craftingDebug);
            }
                
            

            DbItemTemplate product = GameServer.Database.FindObjectByKey<DbItemTemplate>(dbRecipe.Id_nb);
            if (product == null)
            {
                craftingDebug = "[CRAFTING] DbItemTemplate " + dbRecipe.Id_nb + " for Recipe with ID " + dbRecipe.CraftedItemID + " does not exist.";
                log.Warn(craftingDebug);
                return null;
                //throw new ArgumentException(craftingDebug);
            }

            var rawMaterials = DOLDB<DbCraftedXItem>.SelectObjects(DB.Column("CraftedItemId_nb").IsEqualTo(dbRecipe.Id_nb));
            if (rawMaterials.Count == 0)
            {
                craftingDebug = "[CRAFTING] Recipe with ID " + dbRecipe.CraftedItemID + " has no ingredients.";
                log.Warn(craftingDebug);
                return null;
                //throw new ArgumentException(craftingDebug);
            }

            bool isRecipeValid = true;

            var ingredients = new List<Ingredient>();
            foreach (DbCraftedXItem material in rawMaterials)
            {
                DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(material.IngredientId_nb);

                if (template == null)
                {
                    craftingDebug = "[CRAFTING] Cannot find raw material DbItemTemplate: " + material.IngredientId_nb + ") needed for recipe: " + dbRecipe.CraftedItemID + "\n";
                    isRecipeValid = false;
                }
                ingredients.Add(new Ingredient(material.Count, template));
            }

            if (!isRecipeValid)
            {
                log.Warn(craftingDebug);
                return null;
                //throw new ArgumentException(errorText);
            }

            bool makeTemplated = dbRecipe.MakeTemplated;

            if (!makeTemplated && product.IsStackable)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Recipe '{dbRecipe.Id_nb}' produces stackable product '{product.Name}' but MakeTemplated is false. Forcing to true to prevent inventory issues.");

                makeTemplated = true;
            }

            var recipe = new Recipe(product, ingredients, (eCraftingSkill)dbRecipe.CraftingSkillType, dbRecipe.CraftingLevel, makeTemplated);
            return recipe;
        }

        /// <summary>
        /// Returns a random recipe with the given parameters
        /// </summary>
        /// <param name="realm">Realm of the recipe</param>
        /// <param name="skill">The skill this recipe is part of</param>
        /// <param name="minLevel">Minimum level inclusive</param>
        /// <param name="maxLevel">Maximum level inclusive</param>
        /// <returns>A random recipe among all the possibilities or null if none is available</returns>
        public static Recipe FindRandomRecipeForLevel( eRealm realm, eCraftingSkill skill, int minLevel, int maxLevel )
        {
            var recipes = recipeCache.Values.Where( r => r.RequiredCraftingSkill == skill && r.Level >= minLevel && r.Level <= maxLevel && r.Product.Realm == (int) realm ).ToArray();
            if( recipes.Length <= 0 )
                return null;

            return recipes[Util.Random( recipes.Length - 1 )];
        }
    }
}
