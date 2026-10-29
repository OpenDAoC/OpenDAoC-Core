using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class EnhancementRewardAttributionTests
{
    [Theory]
    [InlineData(eCraftingSkill.Alchemy)]
    [InlineData(eCraftingSkill.SpellCrafting)]
    public void SpecialEnhancementDoesNotRewardBaseCrafterWithoutAnEnhancer(eCraftingSkill skill)
    {
        // No database/client services are installed: attempting to resolve the base crafter fails.
        var data = new DbItemData { CraftedBy = "BaseCrafter", ItemLevelPreEnhancement = 10 };
        var item = new GameInventoryItem(new DbInventoryItem { ItemData = data });
        item.ItemData = data;

        Assert.Equal(0, QualityAssessmentService.GetCrafterSkillPointsOnCompletion(null!, item, skill));
        typeof(QualityAssessmentService).GetMethod("AwardSkillPoints", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object?[] { null, item, 3, skill, false });
    }
}
