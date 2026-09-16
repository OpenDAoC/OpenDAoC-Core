using System;
using System.Collections.Generic;
using System.Threading;
using DOL.Database;
using DOL.GS.PacketHandler;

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
        private readonly Lock _discountLock = new();

        private MerchantTradeItems _discountedItems;
        private double _discountedMultiplier;

        /// <summary>
        /// The merchant window carries one price per item and no notion of who is looking, so a
        /// discounted player is sent a discounted copy of the list rather than the real one. Only
        /// the copy's prices differ; the sale still resolves against <see cref="GameMerchant.TradeItems"/>.
        /// </summary>
        public override void SendMerchantWindow(GamePlayer player)
        {
            if (TradeItems == null || !SiegeDiscountPolicy.TryGetDiscount(player, out double multiplier))
            {
                base.SendMerchantWindow(player);
                return;
            }

            player.Out.SendMerchantWindow(GetDiscountedTradeItems(multiplier), eMerchantWindowType.Normal);
        }

        protected override long GetPurchasePrice(GamePlayer player, DbItemTemplate template, int number)
        {
            // Discounted per item rather than on the total, so the sale charges exactly what the
            // window quoted times the number bought.
            return number * SiegeDiscountPolicy.ApplyDiscount(player, template.Price);
        }

        /// <summary>
        /// The discounted view of this merchant's stock. The rate is the same for everyone who holds
        /// the bonus, so one copy is built on first use and handed to every discounted player; a rate
        /// that ever differs simply rebuilds it.
        /// </summary>
        private MerchantTradeItems GetDiscountedTradeItems(double multiplier)
        {
            lock (_discountLock)
            {
                if (_discountedItems == null || _discountedMultiplier != multiplier)
                {
                    _discountedItems = new RepricedMerchantTradeItems(TradeItems, (_, price) => SiegeDiscountPolicy.ApplyDiscount(price, multiplier));
                    _discountedMultiplier = multiplier;
                }

                return _discountedItems;
            }
        }
    }

    /// <summary>
    /// A display only copy of a merchant's stock with every price rewritten. The templates are
    /// clones, because the originals are shared out of the item cache and are what the rest of the
    /// server prices from. Nothing buys through this list: it exists to be written into a merchant
    /// window packet, which has no way to say what a particular player pays.
    /// </summary>
    public class RepricedMerchantTradeItems : MerchantTradeItems
    {
        // The base constructor loads from the database whenever it is given a list id, and this copy
        // is built from a list that is already in memory, so it is deliberately handed none.
        public RepricedMerchantTradeItems(MerchantTradeItems source, Func<string, long, long> reprice) : base(null)
        {
            m_itemsListID = source.ItemsListID;

            List<MerchantRow> rows = source.GetAllMerchantData();
            List<MerchantRow> discounted = new(rows.Count);

            for (int i = 0; i < rows.Count; i++)
            {
                MerchantRow row = rows[i];
                DbItemTemplate template = row.DbItemTemplate.Clone() as DbItemTemplate;

                if (template == null)
                    continue;

                template.Price = reprice(row.DbItemTemplate.Id_nb, row.DbItemTemplate.Price);
                discounted.Add(new MerchantRow { DbMerchantItem = row.DbMerchantItem, DbItemTemplate = template });
            }

            MerchantItems = discounted;
        }
    }
}
