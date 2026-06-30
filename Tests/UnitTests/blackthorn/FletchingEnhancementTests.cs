using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class FletchingEnhancementTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void EnhanceItem_DoesNotApplyQualityAssessmentRewardsImmediately()
    {
        Fletching fletching = new();
        DbItemUnique unique = new(new DbItemTemplate
        {
            Id_nb = "test_fletching_bow",
            Name = "test fletching bow",
            MaxCount = 1,
            Object_Type = (int)eObjectType.Longbow,
            Level = 10,
            Quality = 94
        });
        EnhancementPreview preview = new()
        {
            LevelIncrease = 3,
            QualityIncrease = 3
        };

        EnhancementResult result = fletching.EnhanceItem(null!, null!, preview, unique, null!);

        Assert.NotNull(result);
        Assert.Equal(10, unique.Level);
        Assert.Equal(94, unique.Quality);
    }
}
