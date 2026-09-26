using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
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
