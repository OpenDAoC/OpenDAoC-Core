using System.Collections.Concurrent;
using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

[Collection("CraftingMgrCache")]
public sealed class CraftingMgrCacheTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void FindCraftedItemsForSkillLevel_CachesFilteredRangeButReturnsMutableCopy()
    {
        using CraftingMgrCacheScope cacheScope = new(
            new[]
            {
                Recipe("cloth_50", eCraftingSkill.Tailoring, 50),
                Recipe("cloth_100", eCraftingSkill.Tailoring, 100),
                Recipe("cloth_150", eCraftingSkill.Tailoring, 150),
                Recipe("cloth_200", eCraftingSkill.Tailoring, 200),
            });

        List<DbCraftedItem> firstResult = CraftingMgr.FindCraftedItemsForSkillLevel(eCraftingSkill.Tailoring, 150, 75);

        Assert.Equal(new[] { 150, 100 }, firstResult.Select(recipe => recipe.CraftingLevel));

        firstResult.Clear();
        List<DbCraftedItem> secondResult = CraftingMgr.FindCraftedItemsForSkillLevel(eCraftingSkill.Tailoring, 150, 75);

        Assert.Equal(new[] { 150, 100 }, secondResult.Select(recipe => recipe.CraftingLevel));
    }

    private static DbCraftedItem Recipe(string idNb, eCraftingSkill skill, int craftingLevel)
    {
        return new DbCraftedItem
        {
            CraftedItemID = $"{idNb}_{craftingLevel}",
            Id_nb = idNb,
            CraftingSkillType = (int)skill,
            CraftingLevel = craftingLevel
        };
    }

    private sealed class CraftingMgrCacheScope : IDisposable
    {
        private static readonly Type CraftingMgrType = typeof(CraftingMgr);
        private readonly Dictionary<string, object?> _originalValues = new();

        public CraftingMgrCacheScope(IEnumerable<DbCraftedItem> recipes)
        {
            Capture("m_craftedItemsByIdNb");
            Capture("m_craftedItemsBySkill");
            Capture("m_craftedItemsBySkillLevelRange");
            Capture("m_craftedItemsCacheLoaded");

            List<DbCraftedItem> recipeList = recipes.ToList();
            Set("m_craftedItemsByIdNb", recipeList.ToDictionary(recipe => recipe.Id_nb, StringComparer.OrdinalIgnoreCase));
            Set("m_craftedItemsBySkill", recipeList
                .GroupBy(recipe => (eCraftingSkill)recipe.CraftingSkillType)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderByDescending(recipe => recipe.CraftingLevel).ToList()));
            Set("m_craftedItemsBySkillLevelRange", new ConcurrentDictionary<(eCraftingSkill Skill, int MaxLevel, int MinLevel), List<DbCraftedItem>>());
            Set("m_craftedItemsCacheLoaded", true);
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
            return CraftingMgrType.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new InvalidOperationException($"Could not find CraftingMgr field {fieldName}.");
        }
    }
}
