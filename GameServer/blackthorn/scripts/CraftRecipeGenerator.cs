using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS.GameEvents
{
    public static class CraftRecipeGenerator
    {
        private const double GenerationPercent = 0.30d;
        private const int RecipeModel = 498;

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void StartScript(List<DbItemTemplate> allItems)
        {
            DbItemTemplate existingRecipe = GameServer.Database
                .SelectObjects<DbItemTemplate>(DB.Column("ClassType").IsEqualTo(typeof(CraftRecipe).FullName))
                .FirstOrDefault();

            if (existingRecipe != null)
            {
                log.Info("CraftRecipeGenerator skipped because craft recipes already exist in the database.");
                return;
            }

            List<DbItemTemplate> lootItems = LootGeneratorTemplateSets.GetAllItems();

            if (lootItems.Count == 0)
            {
                LootGeneratorTemplateSets.ReloadLootTemplates();
                lootItems = LootGeneratorTemplateSets.GetAllItems();
            }

            List<DbItemTemplate> candidateItems = lootItems
                .Where(IsEligibleRecipeProduct)
                .ToList();

            candidateItems.Shuffle();
            if (candidateItems.Count == 0)
            {
                log.Warn("CraftRecipeGenerator found no eligible loot-set items to generate recipes for.");
                return;
            }

            int recipeCount = Math.Max(1, (int)Math.Ceiling(candidateItems.Count * GenerationPercent));

            foreach (DbItemTemplate product in candidateItems
                         .Take(recipeCount))
            {
                DbItemTemplate recipeTemplate = BuildRecipeTemplate(product);
                GameServer.Database.AddObject(recipeTemplate);
                allItems?.Add(recipeTemplate);
            }

            log.Info($"CraftRecipeGenerator created {recipeCount} recipe templates from {candidateItems.Count} eligible loot items.");
        }

        private static bool IsEligibleRecipeProduct(DbItemTemplate item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id_nb))
                return false;

            if (item.Item_Type < (int)eInventorySlot.MinEquipable || item.Item_Type > (int)eInventorySlot.MaxEquipable)
                return false;

            if (CraftingMgr.GetCraftingSkill(item.Object_Type) == eCraftingSkill.NoCrafting)
                return false;

            return !item.Id_nb.EndsWith("_recipe", StringComparison.OrdinalIgnoreCase);
        }

        private static DbItemTemplate BuildRecipeTemplate(DbItemTemplate product)
        {
            return new DbItemTemplate
            {
                Id_nb = $"{product.Id_nb}_recipe",
                Name = $"Recipe - {product.Name}",
                Description = $"A crafting recipe for {product.Name}. Right-click to materialize it.",
                Level = Math.Max(1, product.Level),
                Object_Type = (int)eObjectType.Magical,
                Item_Type = 0,
                Model = RecipeModel,
                Quality = 100,
                MaxCount = 1,
                PackSize = 1,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                CanDropAsLoot = true,
                ClassType = typeof(CraftRecipe).FullName,
                Realm = product.Realm,
                Weight = 1,
                Price = 0,
                PackageID = "craft_recipes",
                AllowAdd = true
            };
        }
    }
}