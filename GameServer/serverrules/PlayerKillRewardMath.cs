using System;

namespace DOL.GS;

public static class PlayerKillRewardMath
{
    public const int ThidrankiZoneId = OldThidranki.ZoneId;
    public const double ThidrankiRewardMultiplier = 0.4;
    // Thidranki PvP XP is 30% above the shared reward reduction (0.4 * 1.3).
    public const double ThidrankiExperienceMultiplier = 0.52;

    public static double CalculateDamagePercent(double entityDamage, double totalDamage)
    {
        double damagePercent = entityDamage / totalDamage;
        return Math.Min(damagePercent, 1.0);
    }

    public static long CalculateBaseExperience(long victimExperience, long killerExperience, int entityCount, bool victimBolstered, bool killerIsPlayer)
    {
        return victimBolstered && killerIsPlayer
            ? killerExperience / entityCount
            : victimExperience / entityCount;
    }

    public static long CalculateBaseMoney(long victimMoney, long bolsteredKillerMoney, int entityCount, bool killerIsBolsteredBtPlayer)
    {
        return (killerIsBolsteredBtPlayer ? bolsteredKillerMoney : victimMoney) / entityCount;
    }

    public static int CalculateStolenBounty(long stolenBountyDividend, int playerCount, double damagePercent)
    {
        return (int) (stolenBountyDividend / playerCount * damagePercent);
    }

    public static void ApplyThidrankiReduction(ref int realmPoints, ref long experience, ref long money, bool isThidrankiKill)
    {
        if (!isThidrankiKill)
            return;

        realmPoints = (int) Math.Round(realmPoints * ThidrankiRewardMultiplier);
        experience = (long) Math.Round(experience * ThidrankiExperienceMultiplier);
        money = (long) Math.Round(money * ThidrankiRewardMultiplier);
    }

    public static int CalculateGroupRealmPointBonus(int realmPoints, int groupMemberCount)
    {
        return (int) (realmPoints * (groupMemberCount - 1) * 0.125);
    }
}
