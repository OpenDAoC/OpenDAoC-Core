using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class DownLevelConColorPolicyTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void TryParseColor_KnownName_ReturnsColor()
    {
        Assert.True(DownLevelConColorPolicy.TryParseColor("orange", out ConColor color));

        Assert.Equal(ConColor.Orange, color);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryParseColor_MixedCase_ReturnsColor()
    {
        Assert.True(DownLevelConColorPolicy.TryParseColor("PuRpLe", out ConColor color));

        Assert.Equal(ConColor.Purple, color);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryParseColor_GreyAndGray_ReturnSameColor()
    {
        Assert.True(DownLevelConColorPolicy.TryParseColor("grey", out ConColor grey));
        Assert.True(DownLevelConColorPolicy.TryParseColor("GRAY", out ConColor gray));

        Assert.Equal(ConColor.Grey, grey);
        Assert.Equal(ConColor.Grey, gray);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryParseColor_EveryConColorName_IsParsed()
    {
        Assert.True(DownLevelConColorPolicy.TryParseColor("green", out ConColor green));
        Assert.True(DownLevelConColorPolicy.TryParseColor("blue", out ConColor blue));
        Assert.True(DownLevelConColorPolicy.TryParseColor("yellow", out ConColor yellow));
        Assert.True(DownLevelConColorPolicy.TryParseColor("red", out ConColor red));

        Assert.Equal(ConColor.Green, green);
        Assert.Equal(ConColor.Blue, blue);
        Assert.Equal(ConColor.Yellow, yellow);
        Assert.Equal(ConColor.Red, red);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryParseColor_UnknownName_ReturnsFalse()
    {
        Assert.False(DownLevelConColorPolicy.TryParseColor("chartreuse", out ConColor color));

        Assert.Equal(ConColor.Unknown, color);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryParseColor_LevelNumber_ReturnsFalse()
    {
        Assert.False(DownLevelConColorPolicy.TryParseColor("35", out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_EvenConMobAskedForOrange_ReturnsHighestQualifyingLevel()
    {
        byte level = DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Orange);

        Assert.Equal((byte) 49, level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_EvenConMobAskedForRed_ReturnsHighestQualifyingLevel()
    {
        byte level = DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Red);

        Assert.Equal((byte) 44, level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_EvenConMobAskedForPurple_ReturnsHighestQualifyingLevel()
    {
        byte level = DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Purple);

        Assert.Equal((byte) 39, level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_BlueConMob_ReturnsHighestQualifyingLevelPerColor()
    {
        Assert.Equal((byte) 49, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 45, ConColor.Yellow));
        Assert.Equal((byte) 44, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 45, ConColor.Orange));
        Assert.Equal((byte) 39, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 45, ConColor.Red));
        Assert.Equal((byte) 35, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 45, ConColor.Purple));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_MidLevelEvenConMob_ReturnsHighestQualifyingLevelPerColor()
    {
        Assert.Equal((byte) 29, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 30, mobLevel: 30, ConColor.Orange));
        Assert.Equal((byte) 26, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 30, mobLevel: 30, ConColor.Red));
        Assert.Equal((byte) 23, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 30, mobLevel: 30, ConColor.Purple));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_ColorAlreadyConned_ReturnsZero()
    {
        byte level = DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Yellow);

        Assert.Equal((byte) 0, level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_EasierColorThanCurrent_ReturnsZero()
    {
        Assert.Equal((byte) 0, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Blue));
        Assert.Equal((byte) 0, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Green));
        Assert.Equal((byte) 0, DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Grey));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_PlayerAtMinimumDownLevel_ReturnsZero()
    {
        byte level = DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 10, mobLevel: 10, ConColor.Orange);

        Assert.Equal((byte) 0, level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_JustAboveMinimumDownLevel_ReturnsMinimumDownLevel()
    {
        byte level = DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 11, mobLevel: 11, ConColor.Orange);

        Assert.Equal(DownLevelConColorPolicy.MinimumDownLevel, level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetLevelForConColor_ResolvedLevel_ActuallyConsTheRequestedColor()
    {
        byte level = DownLevelConColorPolicy.GetLevelForConColor(playerRealLevel: 50, mobLevel: 50, ConColor.Red);

        Assert.Equal(ConColor.Red, CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(level, 50)));
        Assert.NotEqual(ConColor.Red, CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(level + 1, 50)));
    }
}
