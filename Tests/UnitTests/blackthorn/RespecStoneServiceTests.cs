using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RespecStoneServiceTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(RespecStoneService.RespecFullStoneId)]
    [InlineData(RespecStoneService.RespecFullBpStoneId)]
    [InlineData(RespecStoneService.LuminescentExerpiseStoneId)]
    [InlineData("luminescent_exerpise_stone_Dragon")]
    [InlineData(RespecStoneService.RespecRealmStoneId)]
    [InlineData("Luminescent_Exeregum_Stone")]
    [InlineData("Luminescent_Exeregum_Stone_Dragon")]
    public void IsRespecStone_RecognizesLiveFullAndRealmRespecStoneIds(string itemId)
    {
        var item = new DbInventoryItem { Id_nb = itemId };

        bool actual = RespecStoneService.IsRespecStone(item);

        Assert.True(actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("respec_single")]
    [InlineData("respec_cl")]
    [InlineData("mlrespectoken")]
    [InlineData("master_level_respec_bptoken")]
    public void IsRespecStone_LeavesOtherRespecTokensOnTheirExistingPaths(string itemId)
    {
        var item = new DbInventoryItem { Id_nb = itemId };

        bool actual = RespecStoneService.IsRespecStone(item);

        Assert.False(actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(RespecStoneService.RespecFullStoneId, "Full")]
    [InlineData(RespecStoneService.RespecFullBpStoneId, "Full")]
    [InlineData(RespecStoneService.LuminescentExerpiseStoneId, "Full")]
    [InlineData("luminescent_exerpise_stone_Dragon", "Full")]
    [InlineData(RespecStoneService.RespecRealmStoneId, "Realm")]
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
