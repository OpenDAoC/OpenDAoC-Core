using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RespecStoneServiceTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(SpecSwapService.RespecFullStoneId)]
    [InlineData(SpecSwapService.RespecFullBpStoneId)]
    [InlineData(SpecSwapService.LuminescentExerpiseStoneId)]
    [InlineData("luminescent_exerpise_stone_Dragon")]
    [InlineData(SpecSwapService.RespecRealmStoneId)]
    [InlineData("Luminescent_Exeregum_Stone")]
    [InlineData("Luminescent_Exeregum_Stone_Dragon")]
    public void IsSpecSwapStone_RecognizesLiveFullAndRealmRespecStoneIds(string itemId)
    {
        var item = new DbInventoryItem { Id_nb = itemId };

        bool actual = SpecSwapService.IsSpecSwapStone(item);

        Assert.True(actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("respec_single")]
    [InlineData("respec_cl")]
    [InlineData("mlrespectoken")]
    [InlineData("master_level_respec_bptoken")]
    public void IsSpecSwapStone_LeavesOtherRespecTokensOnTheirExistingPaths(string itemId)
    {
        var item = new DbInventoryItem { Id_nb = itemId };

        bool actual = SpecSwapService.IsSpecSwapStone(item);

        Assert.False(actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(SpecSwapService.RespecFullStoneId, "Full")]
    [InlineData(SpecSwapService.RespecFullBpStoneId, "Full")]
    [InlineData(SpecSwapService.LuminescentExerpiseStoneId, "Full")]
    [InlineData("luminescent_exerpise_stone_Dragon", "Full")]
    [InlineData(SpecSwapService.RespecRealmStoneId, "Realm")]
    [InlineData("Luminescent_Exeregum_Stone", "Realm")]
    [InlineData("Luminescent_Exeregum_Stone_Dragon", "Realm")]
    public void NormalRespecKind_MatchesLiveStoneMeaning(string itemId, string expected)
    {
        string actual = GetNormalRespecKindName(new DbInventoryItem { Id_nb = itemId });

        Assert.Equal(expected, actual);
    }

    private static string GetNormalRespecKindName(DbInventoryItem item)
    {
        MethodInfo method = typeof(RespecStoneService).GetMethod("GetNormalRespecKind", BindingFlags.NonPublic | BindingFlags.Static)
                            ?? throw new InvalidOperationException("Missing RespecStoneService.GetNormalRespecKind helper.");

        return method.Invoke(null, [item])?.ToString() ?? string.Empty;
    }
}
