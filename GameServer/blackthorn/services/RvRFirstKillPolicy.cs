using System;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// The <see cref="EStandingBonus.RvRFirstKill"/> realm standing bonus. The first time the holder
    /// kills a particular enemy player, that kill pays the First Kill experience a monster pays and
    /// a quarter more realm points. Every kill of that enemy after the first pays the ordinary
    /// uplift instead, and only while the holder is sworn to the realm they are fighting for.
    ///
    /// Who has already been killed is kept in the same ledger the monster First Kill bonus uses, so
    /// it survives a relog the same way, with the enemy recorded under a prefixed key: a player and
    /// a monster of the same name must not stand in for one another.
    ///
    /// A kill is only ever recorded for a holder, so taking the bonus later does not arrive with the
    /// first kills already spent.
    /// </summary>
    public static class RvRFirstKillPolicy
    {
        /// <summary>Multiplier on the realm points a first kill of an enemy pays, before relics.</summary>
        public const double FirstKillRealmPointMultiplier = 1.25;

        /// <summary>The first kill multiplier as the realm's relics scale it.</summary>
        public static double GetFirstKillRealmPointMultiplier(double relicFactor)
        {
            return RelicBonusPolicy.ScaleMultiplier(value: FirstKillRealmPointMultiplier, factor: relicFactor);
        }

        // The monster ledger is keyed by name, so an enemy player is filed apart from it.
        private const string TrackingKeyPrefix = "rvrkill:";

        /// <summary>
        /// Whether this kill is the holder's first of that enemy. False for anyone who does not hold
        /// the bonus, so nothing is spent on a kill that could not pay for it.
        /// </summary>
        public static bool IsFirstKill(GamePlayer killer, GamePlayer victim)
        {
            if (killer == null || victim == null || victim is FakePlayer)
                return false;

            if (!RealmStandingBonusMgr.IsEligibleFor(player: killer, bonus: EStandingBonus.RvRFirstKill, value: out _))
                return false;

            return !killer.HasPlayerKilledMob(GetTrackingKey(victim));
        }

        /// <summary>Writes the enemy into the ledger, so the next kill of them is an ordinary one.</summary>
        public static void RecordKill(GamePlayer killer, GamePlayer victim)
        {
            if (killer == null || victim == null || victim is FakePlayer)
                return;

            killer.AddPlayerKilledMob(GetTrackingKey(victim));
        }

        /// <summary>
        /// What the bonus multiplies this player's realm points by. A first kill pays
        /// <see cref="FirstKillRealmPointMultiplier"/> whatever the holder's oath, and every other
        /// kill pays the catalog's own uplift only while they are sworn to the realm they fight for.
        /// </summary>
        public static double GetRealmPointMultiplier(GamePlayer player, bool isFirstKill)
        {
            if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.RvRFirstKill, value: out double held))
                return RealmStandingBonusMgr.NoBonus;

            if (isFirstKill)
                return GetFirstKillRealmPointMultiplier(relicFactor: RelicMgr.GetStandingFactor(player.Realm));

            return RealmStandingBonusMgr.IsSwornToCurrentRealm(player) ? held : RealmStandingBonusMgr.NoBonus;
        }

        private static string GetTrackingKey(GamePlayer victim)
        {
            return TrackingKeyPrefix + victim.Name;
        }
    }

    /// <summary>
    /// The First Kill experience bonus, shared by the monster kill that has always paid it and the
    /// enemy player kill that <see cref="EStandingBonus.RvRFirstKill"/> opens. An enemy player is
    /// counted as an unnamed monster of their own level, so the two pay alike.
    /// </summary>
    public static class FirstKillRewards
    {
        /// <summary>Level from which a first kill is worth twice as much.</summary>
        private const int DoubleValueLevel = 35;

        /// <summary>Level below which a character is paid half, so early levels are not run over.</summary>
        private const int HalfValueLevel = 5;

        /// <summary>
        /// Experience the first kill pays on top of the kill itself.
        /// <paramref name="experienceEarned"/> is what the kill paid before this, with any
        /// experience charge already taken off it so a charge is not multiplied twice.
        /// </summary>
        public static long GetExperienceBonus(GamePlayer player, long experienceEarned, bool isNamed, int victimLevel)
        {
            if (player == null)
                return 0;

            double standingMultiples = RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.FirstKillBonus, value: out double held)
                ? held
                : 0.0;

            return GetExperienceBonus(experienceEarned, isNamed, victimLevel, player.Level, standingMultiples);
        }

        /// <summary>
        /// The bonus on its own numbers, with <paramref name="standingMultiples"/> the extra
        /// multiples <see cref="EStandingBonus.FirstKillBonus"/> is worth, or 0 for a player without
        /// it.
        /// </summary>
        public static long GetExperienceBonus(long experienceEarned, bool isNamed, int victimLevel, int killerLevel, double standingMultiples)
        {
            if (experienceEarned <= 0)
                return 0;

            long multiple = isNamed ? 4 : 1;

            if (victimLevel >= DoubleValueLevel)
                multiple *= 2;

            // Realm standing adds flat multiples after the named and level multipliers, so the bonus
            // is the same size whatever was killed.
            multiple += (long) standingMultiples;

            long experience = experienceEarned * multiple;
            return killerLevel < HalfValueLevel ? experience / 2 : experience;
        }

        /// <summary>Tells the player and pays the bonus, the one place both kinds of first kill land.</summary>
        public static void Award(GamePlayer player, GameLiving source, long experienceBonus)
        {
            if (player == null || experienceBonus <= 0)
                return;

            string message = $"First Kill! You gain an extra {experienceBonus:N0} XP.";
            player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_ChatWindow);
            player.Out.SendMessage(message, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

            player.GainExperience(new GainedExperienceEventArgs(source, experienceBonus, 0, 0, 0, 0, 0, false, false, eXPSource.FirstKill));
        }
    }
}
