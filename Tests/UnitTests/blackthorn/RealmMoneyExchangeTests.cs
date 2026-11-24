using DOL.GS;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class RealmMoneyExchangeTests
{
    [Theory]
    [InlineData(1_000, 2_000, 20_000)]
    [InlineData(2_000, 1_000, 5_000)]
    [InlineData(1_000, 0, 5_000)]
    public void RateFollowsRelativeRealmSupplyAndClamps(decimal source, decimal target, int expected)
    {
        int rate = RealmMoneyExchangePolicy.CalculateRateBps(source, target, 5_000, 20_000);

        Assert.Equal(expected, rate);
    }

    [Fact]
    public void EmptySuppliesStartAtOneToOne()
    {
        int rate = RealmMoneyExchangePolicy.CalculateRateBps(0, 0, 5_000, 20_000);

        Assert.Equal(10_000, rate);
    }

    [Fact]
    public void OutputAppliesFeeAfterTheSupplyRate()
    {
        bool success = RealmMoneyExchangePolicy.TryCalculateOutput(
            Money.GetMoney(0, 1, 0, 0, 0),
            10_000,
            500,
            out long gross,
            out long fee,
            out long target);

        Assert.True(success);
        Assert.Equal(10_000_000L, gross);
        Assert.Equal(500_000L, fee);
        Assert.Equal(9_500_000L, target);
    }

    [Fact]
    public void OutputRejectsAFullWalletOverflow()
    {
        bool success = RealmMoneyExchangePolicy.TryCalculateOutput(
            Money.MaximumBalance,
            20_000,
            0,
            out _,
            out _,
            out _);

        Assert.False(success);
    }

    [Theory]
    [InlineData("10p", 100_000_000L)]
    [InlineData("250g", 2_500_000L)]
    [InlineData("1.5p", 15_000_000L)]
    [InlineData("10platinum", 100_000_000L)]
    public void AmountParserUsesTheStandardMoneyDenominations(string text, long expectedCopper)
    {
        Assert.True(RealmMoneyExchangeService.TryParseAmount(text, out long copper));
        Assert.Equal(expectedCopper, copper);
    }
}
