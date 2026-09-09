using System;

namespace DOL.GS
{
    /// <summary>
    /// What a player pays for siege goods once the <see cref="EStandingBonus.SiegeDiscount"/> realm
    /// standing bonus is taken into account.
    ///
    /// A siege item cannot be recognised from the item alone: a deployable ram is an ordinary magical
    /// item, and the ram beaks and ammo buckets are generic items, so nothing on the template marks
    /// them apart from jewellery or crafting stock. The discount is therefore decided by the merchant
    /// doing the selling, and every such merchant prices through here so the rate cannot drift.
    /// </summary>
    public static class SiegeDiscountPolicy
    {
        /// <summary>The multiplier this player buys siege goods at, when they hold the bonus at all.</summary>
        public static bool TryGetDiscount(GamePlayer player, out double multiplier)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SiegeDiscount, value: out multiplier);
        }

        /// <summary>
        /// The price after the discount, or the price unchanged when the player does not hold the
        /// bonus.
        /// </summary>
        public static long ApplyDiscount(GamePlayer player, long price)
        {
            return TryGetDiscount(player, out double multiplier) ? ApplyDiscount(price, multiplier) : price;
        }

        /// <summary>
        /// The rounding every discounted price goes through, taken on its own so a merchant window
        /// can price a row without a player in hand and still land on the figure the sale charges.
        /// A sale never falls below a single copper, so a discount cannot make an item free.
        /// </summary>
        public static long ApplyDiscount(long price, double multiplier)
        {
            if (price <= 0)
                return price;

            long discounted = (long) Math.Round(price * multiplier, MidpointRounding.AwayFromZero);
            return Math.Max(1, discounted);
        }
    }
}
