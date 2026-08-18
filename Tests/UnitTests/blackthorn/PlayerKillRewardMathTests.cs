using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class PlayerKillRewardMathTests
{
    [Theory]
    [InlineData(25, 100, 0.25)]
    [InlineData(100, 100, 1.0)]
    [InlineData(125, 100, 1.0)]
    public void DamagePercent_MatchesLegacyCalculation(double damage, double totalDamage, double expected)
    {
        Assert.Equal(expected, PlayerKillRewardMath.CalculateDamagePercent(damage, totalDamage));
    }

    [Theory]
    [InlineData(10_000, 20_000, 2, false, true, 5_000)]
    [InlineData(10_000, 20_000, 2, true, false, 5_000)]
    [InlineData(10_000, 20_000, 2, true, true, 10_000)]
    public void BaseExperience_PreservesBolsteredVictimRule(long victimXp, long killerXp, int count, bool victimBolstered, bool killerIsPlayer, long expected)
    {
        Assert.Equal(expected, PlayerKillRewardMath.CalculateBaseExperience(victimXp, killerXp, count, victimBolstered, killerIsPlayer));
    }

    [Theory]
    [InlineData(10_000, 20_000, 2, false, 5_000)]
    [InlineData(10_000, 20_000, 2, true, 10_000)]
    public void BaseMoney_PreservesBolsteredBtKillerRule(long victimMoney, long killerMoney, int count, bool bolsteredBtKiller, long expected)
    {
        Assert.Equal(expected, PlayerKillRewardMath.CalculateBaseMoney(victimMoney, killerMoney, count, bolsteredBtKiller));
    }

    [Theory]
    [InlineData(4_000, 4, 1.0, 1_000)]
    [InlineData(4_000, 4, 0.5, 500)]
    [InlineData(4_003, 4, 0.5, 500)]
    public void StolenBounty_PreservesIntegerDivisionBeforeDamageScaling(long dividend, int playerCount, double damagePercent, int expected)
    {
        Assert.Equal(expected, PlayerKillRewardMath.CalculateStolenBounty(dividend, playerCount, damagePercent));
    }

    [Fact]
    public void ThidrankiReduction_PreservesLegacyFortyPercentAndRounding()
    {
        int realmPoints = 101;
        long experience = 103;
        long money = 107;

        PlayerKillRewardMath.ApplyThidrankiReduction(ref realmPoints, ref experience, ref money, true);

        Assert.Equal(40, realmPoints);
        Assert.Equal(41, experience);
        Assert.Equal(43, money);
    }

    [Fact]
    public void NonThidrankiKill_DoesNotReduceRewards()
    {
        int realmPoints = 101;
        long experience = 103;
        long money = 107;

        PlayerKillRewardMath.ApplyThidrankiReduction(ref realmPoints, ref experience, ref money, false);

        Assert.Equal(101, realmPoints);
        Assert.Equal(103, experience);
        Assert.Equal(107, money);
    }

    [Theory]
    [InlineData(1_000, 1, 0)]
    [InlineData(1_000, 2, 125)]
    [InlineData(1_000, 8, 875)]
    public void GroupRealmPointBonus_PreservesLegacyTwelvePointFivePercentPerAdditionalMember(int realmPoints, int memberCount, int expected)
    {
        Assert.Equal(expected, PlayerKillRewardMath.CalculateGroupRealmPointBonus(realmPoints, memberCount));
    }
}
