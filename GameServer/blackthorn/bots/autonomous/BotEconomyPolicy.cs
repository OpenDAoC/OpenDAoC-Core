using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.GameEvents;
using DOL.GS.Scripts;
using CraftRecipeDto = DOL.GS.Bots.BotCraftRecipe;

namespace DOL.GS.Bots
{
    public enum BotEconomyRole { Adventurer, Crafter, Off }

    // Keep the small subset needed for decisions, rather than retaining every recipe's full
    // launcher item DTO on each of thousands of players.
    internal sealed class BotCraftRecipe
    {
        public string id_nb { get; set; }
        public string name { get; set; }
        public int skill { get; set; }
        public List<CraftItemIngredient> ingredients { get; set; }
        public BotCraftRecipeItem item { get; set; }
        private Recipe _native;
        internal Recipe NativeRecipe(eCraftingSkill craft)
        {
            if (_native?.RequiredCraftingSkill == craft) return _native;
            DbItemTemplate product = StartDbCache.GetItemTemplate(id_nb);
            if (product == null || ingredients == null) return null;
            List<Ingredient> materials = new(ingredients.Count);
            foreach (CraftItemIngredient ingredient in ingredients)
            {
                DbItemTemplate material = StartDbCache.GetItemTemplate(ingredient.id_nb);
                if (material == null || ingredient.count <= 0) return null;
                materials.Add(new Ingredient(ingredient.count, material));
            }
            return _native = new Recipe(product, materials, craft, skill, makeTemplated: true);
        }
    }

    internal sealed class BotCraftRecipeItem { public int? level { get; set; } }

    internal static class BotEconomyPolicy
    {
        internal const long VisitInterval = 15 * 60_000;
        internal const long VisitDuration = 3 * 60_000;
        internal const int MaximumListings = 5;
        internal const int RecipeSkillLead = 30;
        internal const int MaximumCombines = 30;
        internal const int MaterialBatchSize = 5;
        internal const int DedicatedMaximumCombines = 100;
        internal const long DedicatedCycleDuration = 15 * 60_000;
        internal const long DedicatedRetryDelay = 5_000;

        internal static void ReadRecipes(IReadOnlyList<BotCraftRecipe> recipes, BotEconomyRole role, int skill, int playerLevel,
            HashSet<string> reservedIds, List<BotCraftRecipe> selected, HashSet<string> ingredientIds)
        {
            selected.Clear();
            ingredientIds.Clear();
            if (recipes == null) return;
            foreach (BotCraftRecipe recipe in recipes)
            {
                int level = recipe.skill;
                if (role == BotEconomyRole.Crafter && (level > skill + RecipeSkillLead
                    || (level < Math.Max(0, skill - 30) && !reservedIds.Contains(recipe.id_nb)))) continue;
                if (role == BotEconomyRole.Adventurer && recipe.item?.level > playerLevel + 5) continue;
                selected.Add(recipe);
                if (recipe.ingredients != null)
                    foreach (CraftItemIngredient ingredient in recipe.ingredients) ingredientIds.Add(ingredient.id_nb);
                if (selected.Count >= 512) break;
            }
        }
        private static readonly eCraftingSkill[] Professions = { eCraftingSkill.WeaponCrafting,
            eCraftingSkill.ArmorCrafting, eCraftingSkill.Tailoring, eCraftingSkill.Fletching,
            eCraftingSkill.Alchemy, eCraftingSkill.SpellCrafting };

        // String.GetHashCode changes between processes. This keeps roles and professions stable
        // for a persisted character without inventing another source of crafting progression.
        internal static uint Identity(string id)
        {
            uint hash = 2166136261;
            foreach (char c in id ?? string.Empty) hash = unchecked((hash ^ c) * 16777619);
            return hash;
        }
        internal static BotEconomyRole RoleFor(string id) => Identity(id) % 5 == 0 ? BotEconomyRole.Crafter : BotEconomyRole.Adventurer;
        internal static long FirstVisitDelay(string id) => 10_000 + Identity(id) % 50_001;
        internal static eCraftingSkill ProfessionFor(string id) => Professions[(Identity(id) / 5) % (uint)Professions.Length];
        internal static bool IsProfession(eCraftingSkill skill)
        {
            foreach (eCraftingSkill profession in Professions) if (profession == skill) return true;
            return false;
        }
        // Keep half the purse, including a small level-dependent reserve. A visit cannot consume
        // an entire account's money even when it performs several different kinds of transaction.
        internal static long Budget(long money, int level) => Math.Max(0, Math.Min(money / 2, money - Math.Max(100, level * 20L)));
        internal static long PriceWithFee(long price, int feePercent)
            => price <= 0 || feePercent < 0 || price > int.MaxValue ? long.MaxValue : price + price * feePercent / 100;

        internal static bool MatchesId(string actual, string template)
            => actual != null && template != null && (string.Equals(actual, template, StringComparison.OrdinalIgnoreCase)
                || (actual.Length > template.Length && actual[template.Length] == '#'
                    && actual.StartsWith(template, StringComparison.OrdinalIgnoreCase)));

        internal static int Count(GamePlayer player, string template)
        {
            if (player.Inventory is GameLivingInventory inventory)
                return inventory.CountItems(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack, template,
                    static (item, id) => MatchesId(item.Id_nb, id));

            // Preserve custom IGameInventory implementations without extending their interface.
            int count = 0;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                if (MatchesId(item.Id_nb, template)) count += item.Count;
            return count;
        }

        internal static bool TryIngredients(GamePlayer player, CraftRecipeDto recipe, long budget,
            out List<BuyCraftIngredientsDtoIngredient> missing, out long cost, int combines = 1)
        {
            missing = new();
            cost = 0;
            if (recipe?.ingredients == null || recipe.ingredients.Count == 0 || combines <= 0) return false;
            foreach (CraftItemIngredient ingredient in recipe.ingredients)
            {
                if (ingredient.count <= 0 || string.IsNullOrEmpty(ingredient.id_nb)) return false;
                long required = (long)ingredient.count * combines;
                if (required > int.MaxValue) return false;
                int count = Math.Max(0, (int)required - Count(player, ingredient.id_nb));
                if (count == 0) continue;
                DbItemTemplate material = StartDbCache.GetItemTemplate(ingredient.id_nb);
                if (material == null || material.UnitPrice <= 0 || material.UnitPrice > int.MaxValue) return false;
                if (material.UnitPrice > (budget - cost) / count) return false;
                cost += material.UnitPrice * (long)count;
                missing.Add(new() { id_nb = ingredient.id_nb, count = count });
            }
            return true;
        }

        internal static int PlanBatch(GamePlayer player, CraftRecipeDto recipe, long budget, int remaining, bool keepMobile = false)
        {
            // Reserve space for bought ingredients and one spare slot; even non-stackable
            // products must fit without relying on materials disappearing during crafting.
            int space = player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            int count = Math.Min(MaterialBatchSize, Math.Min(remaining, space - 1));
            for (; count > 0; count--)
                if (TryIngredients(player, recipe, budget, out var missing, out _, count)
                    && count + missing.Count + 1 <= space
                    && (!keepMobile || CanCarryBatch(player, recipe, missing, count))) return count;
            return 0;
        }

        internal static bool CanCarryBatch(GamePlayer player, CraftRecipeDto recipe, List<BuyCraftIngredientsDtoIngredient> missing, int count)
        {
            DbItemTemplate product = StartDbCache.GetItemTemplate(recipe.id_nb);
            if (product == null) return false;
            // Weight is stored in tenths, while InventoryWeight rounds down to pounds.
            // Reserve for purchased ingredients and the complete output batch rather
            // than banking on consumed materials to make room for the products.
            long weight = player.Inventory.InventoryWeight * 10L + 9;
            weight += ItemWeight(product, (long)Math.Max(1, product.PackSize) * count);
            foreach (BuyCraftIngredientsDtoIngredient ingredient in missing)
            {
                DbItemTemplate material = StartDbCache.GetItemTemplate(ingredient.id_nb);
                if (material == null) return false;
                weight += ItemWeight(material, ingredient.count);
            }
            return weight <= player.MaxCarryingCapacity * 10L;
        }

        private static long ItemWeight(DbItemTemplate item, long count)
        {
            long weight = Math.Max(0, item.Weight) * count;
            if (item.Object_Type is 43 or 44 or 46) return weight / 2;
            return item.PackageID == "CRAFTING_MATERIAL" ? weight / 10 : weight;
        }
    }
}

