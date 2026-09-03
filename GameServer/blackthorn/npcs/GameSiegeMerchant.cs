using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// A merchant whose whole stock counts as siege goods, so a player holding the realm standing
    /// siege discount buys everything on it cheaper. It exists as a class rather than a list of item
    /// ids because nothing on a siege item's template identifies it, and because anything later added
    /// to one of these merchants' lists is then discounted without further work.
    /// </summary>
    public class GameSiegeMerchant : GameMerchant
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            // The merchant window can only show the template price, so the discount is announced
            // rather than displayed. Without this the lower charge looks like a bug.
            if (RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SiegeDiscount, value: out double multiplier))
                SayTo(player, $"Your standing with the realm earns you {(1.0 - multiplier) * 100.0:0.#}% off everything I sell.");

            return true;
        }

        protected override long GetPurchasePrice(GamePlayer player, DbItemTemplate template, int number)
        {
            return SiegeDiscountPolicy.ApplyDiscount(player, base.GetPurchasePrice(player, template, number));
        }
    }
}
