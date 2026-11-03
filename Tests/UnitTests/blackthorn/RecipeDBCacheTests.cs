using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

[Collection("RecipeDBCache")]
public sealed class RecipeDBCacheTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void FindCraftedItem_DisambiguatesDuplicateIdNbByCraftingSkill()
    {
        DbCraftedItem tailoringRecipe = Recipe("shared_item", eCraftingSkill.Tailoring, 100, 101);
        DbCraftedItem armorRecipe = Recipe("shared_item", eCraftingSkill.ArmorCrafting, 200, 202);

        using RecipeDBCacheScope cacheScope = new([tailoringRecipe, armorRecipe]);

        Assert.Same(tailoringRecipe, RecipeDB.FindCraftedItem("SHARED_ITEM"));
        Assert.Same(tailoringRecipe, RecipeDB.FindCraftedItem("shared_item", (int)eCraftingSkill.Tailoring));
        Assert.Same(armorRecipe, RecipeDB.FindCraftedItem("shared_item", (int)eCraftingSkill.ArmorCrafting));
        Assert.Null(RecipeDB.FindCraftedItem("shared_item", (int)eCraftingSkill.Fletching));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FindCraftedItem_FindsPreloadedRecipeByDatabaseId()
    {
        DbCraftedItem recipe = Recipe("cached_product", eCraftingSkill.Tailoring, 100, 303);

        using RecipeDBCacheScope cacheScope = new([recipe]);

        Assert.Same(recipe, RecipeDB.FindCraftedItem(303));
        Assert.Null(RecipeDB.FindCraftedItem(304));
    }

    private static DbCraftedItem Recipe(string idNb, eCraftingSkill skill, int craftingLevel, ushort databaseId)
    {
        return new DbCraftedItem
        {
            CraftedItemID = databaseId.ToString(),
            Id_nb = idNb,
            CraftingSkillType = (int)skill,
            CraftingLevel = craftingLevel
        };
    }

    private sealed class RecipeDBCacheScope : IDisposable
    {
        private static readonly Type RecipeDBType = typeof(RecipeDB);
        private readonly Dictionary<string, object?> _originalValues = new();

        public RecipeDBCacheScope(IReadOnlyList<DbCraftedItem> recipes)
        {
            Capture("recipeCache");
            Capture("craftedItemsByDatabaseId");
            Capture("craftedItemsByIdNb");
            Capture("craftedItemsByIdNbAndSkill");

            Set("recipeCache", new Dictionary<ushort, Recipe>());
            GetMethod("SetCraftedItemCache").Invoke(null, [recipes]);
        }

        public void Dispose()
        {
            foreach ((string fieldName, object? value) in _originalValues)
                Set(fieldName, value);
        }

        private void Capture(string fieldName)
        {
            _originalValues[fieldName] = GetField(fieldName).GetValue(null);
        }

        private static void Set(string fieldName, object? value)
        {
            GetField(fieldName).SetValue(null, value);
        }

        private static FieldInfo GetField(string fieldName)
        {
            return RecipeDBType.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new InvalidOperationException($"Could not find RecipeDB field {fieldName}.");
        }

        private static MethodInfo GetMethod(string methodName)
        {
            return RecipeDBType.GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new InvalidOperationException($"Could not find RecipeDB method {methodName}.");
        }
    }
}
