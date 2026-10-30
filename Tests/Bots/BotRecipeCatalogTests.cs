using System.Collections.Generic;
using DOL.GS.Bots;
using DOL.GS.GameEvents;

namespace Blackthorn.Bots.Tests;

public sealed class BotRecipeCatalogTests
{
    [Fact]
    public void CrafterCatalogKeepsBoundarySkillsReservedOlderRecipesAndOriginalOrder()
    {
        BotCraftRecipe[] catalog = { Recipe("too_old", 69), Recipe("lower", 70), Recipe("upper", 130),
            Recipe("too_high", 131), Recipe("reserved_old", 10), Recipe("reserved_high", 140) };
        List<BotCraftRecipe> selected = new();
        HashSet<string> ingredients = new(System.StringComparer.OrdinalIgnoreCase);
        BotEconomyPolicy.ReadRecipes(catalog, BotEconomyRole.Crafter, 100, 40,
            new() { "reserved_old", "reserved_high" }, selected, ingredients);
        Assert.Equal(new[] { catalog[1], catalog[2], catalog[4] }, selected);
        Assert.True(ingredients.SetEquals(new[] { "lower", "upper", "reserved_old" }));
        Assert.Same(catalog[1], selected[0]);
    }

    [Fact]
    public void AdventurerCatalogFiltersOnlyKnownExcessiveItemLevels()
    {
        BotCraftRecipe[] catalog = { Recipe("boundary", 2000, 45), Recipe("too_high", 1, 46),
            Recipe("missing_item", 1), Recipe("missing_level", 1) };
        catalog[3].item = new();
        List<BotCraftRecipe> selected = new();
        HashSet<string> ingredients = new();
        BotEconomyPolicy.ReadRecipes(catalog, BotEconomyRole.Adventurer, 0, 40, new(), selected, ingredients);
        Assert.Equal(new[] { catalog[0], catalog[2], catalog[3] }, selected);
    }

    [Fact]
    public void CapCountsEligibleRecipesAndRetainsTheirInstancesAndIngredients()
    {
        List<BotCraftRecipe> catalog = new();
        for (int i = 0; i < 100; i++) catalog.Add(Recipe("excluded" + i, 999));
        for (int i = 0; i < 513; i++) catalog.Add(Recipe("included" + i, 100));
        List<BotCraftRecipe> selected = new();
        HashSet<string> ingredients = new();
        BotEconomyPolicy.ReadRecipes(catalog, BotEconomyRole.Crafter, 100, 40, new(), selected, ingredients);
        Assert.Equal(512, selected.Count);
        Assert.Equal(512, ingredients.Count);
        for (int i = 0; i < selected.Count; i++) Assert.Same(catalog[100 + i], selected[i]);
        Assert.DoesNotContain("included512", ingredients);
        Assert.DoesNotContain("excluded0", ingredients);
    }

    [Fact]
    public void EmptyCatalogClearsThePreviousVisitWithoutInventingRecipes()
    {
        List<BotCraftRecipe> selected = new() { Recipe("old", 1) };
        HashSet<string> ingredients = new() { "old" };
        BotEconomyPolicy.ReadRecipes(null, BotEconomyRole.Crafter, 1, 5, new(), selected, ingredients);
        Assert.Empty(selected);
        Assert.Empty(ingredients);
    }

    private static BotCraftRecipe Recipe(string id, int skill, int? level = null) => new()
    {
        id_nb = id, name = id, skill = skill,
        item = level.HasValue ? new BotCraftRecipeItem { level = level } : null,
        ingredients = new List<CraftItemIngredient> { new() { id_nb = id, count = 2 } }
    };
}
