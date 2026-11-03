using System;
using System.Collections.Generic;
using System.Text;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public class BotEconomyLeaderboardTests
{
    [Theory]
    [InlineData("BUYERS", "Buyers")]
    [InlineData("listings", "Listers")]
    [InlineData("enhancers", "Enhancers")]
    [InlineData("enhanced", "Enhanced")]
    [InlineData("crafts", "Crafters")]
    [InlineData("fulfillers", "Orders")]
    [InlineData("richest", "Wealth")]
    public void EconomyBoardNamesResolveCaseInsensitively(string name, string expected)
    {
        Assert.True(BotEconomyLeaderboard.TryParse(name, out BotEconomyBoard board));
        Assert.Equal(expected, board.ToString());
    }

    [Fact]
    public void RankingsUseSuccessfulActivityAndStableNamesForTies()
    {
        var ranked = BotEconomyLeaderboard.Rank(new[]
        {
            Entry("Zed", 12), Entry("Bob", 4), Entry("Amy", 12), Entry("Idle", 0), Entry("Invalid", -1)
        }, 10);
        Assert.Equal(new[] { "Amy", "Zed", "Bob" }, ranked.ConvertAll(row => row.Name));
        Assert.Equal(2, BotEconomyLeaderboard.Rank(ranked, 2).Count);
    }

    [Fact]
    public void RequestedCountsCannotFloodTheChat()
    {
        List<BotEconomyStanding> entries = new();
        for (int i = 0; i < 50; i++) entries.Add(Entry("Bot" + i, i + 1));
        Assert.Equal(20, BotEconomyLeaderboard.Rank(entries, int.MaxValue).Count);
        Assert.Single(BotEconomyLeaderboard.Rank(entries, 0));
    }

    [Fact]
    public void IndividualRowsStayWithinChatPacketLimits()
    {
        var entry = new BotEconomyStanding(new string('\u4e2d', 4000), new string('\u4e2d', 4000), eRealm.Albion, 50, long.MaxValue);
        foreach (BotEconomyBoard board in Enum.GetValues<BotEconomyBoard>())
        {
            string row = BotEconomyLeaderboard.Row(entry, board, 20);
            Assert.True(Encoding.UTF8.GetByteCount(row) < 1000);
            Assert.Contains("Albion", row);
        }
    }

    [Fact]
    public void EnhancementCreditGoesToTheProviderAndReceiptIsSeparate()
    {
        BotEconomy provider = new(null), recipient = new(null);
        provider.RecordEnhancement(recipient);
        Assert.Equal(1, provider.Enhancements);
        Assert.Equal(0, provider.EnhancementsReceived);
        Assert.Equal(0, recipient.Enhancements);
        Assert.Equal(1, recipient.EnhancementsReceived);
        provider.RecordEnhancement(provider);
        Assert.Equal(2, provider.Enhancements);
        Assert.Equal(1, provider.EnhancementsReceived);
    }

    private static BotEconomyStanding Entry(string name, long score) => new(name, "Armsman", eRealm.Albion, 5, score);
}
