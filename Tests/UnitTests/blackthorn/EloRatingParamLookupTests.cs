using DOL.Database;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

// The login load reads the ELO rows from the character's freshly loaded custom params instead of
// querying each key. The lookup must pick the same row the keyed database query did.
public sealed class EloRatingParamLookupTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void FindParam_MatchesKeyIgnoringCase_LikeTheDatabaseLookup()
    {
        DbCoreCharacterXCustomParam rating = new("char", "pvp_elo_rating", "1234");
        DbCoreCharacterXCustomParam[] characterParams = [new("char", "PvP_ELO_Matches", "7"), rating];

        Assert.Same(rating, EloRatingService.FindParam(characterParams, "PvP_ELO_Rating"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FindParam_ReturnsFirstMatch()
    {
        DbCoreCharacterXCustomParam first = new("char", "PvP_ELO_Rating", "1500");
        DbCoreCharacterXCustomParam[] characterParams = [first, new("char", "PvP_ELO_Rating", "900")];

        Assert.Same(first, EloRatingService.FindParam(characterParams, "PvP_ELO_Rating"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FindParam_ReturnsNull_WhenMissingOrNoParams()
    {
        DbCoreCharacterXCustomParam[] characterParams = [null!, new("char", "PvP_ELO_Matches", "7")];

        Assert.Null(EloRatingService.FindParam(characterParams, "PvP_ELO_PeakRating"));
        Assert.Null(EloRatingService.FindParam(null!, "PvP_ELO_Rating"));
    }
}
