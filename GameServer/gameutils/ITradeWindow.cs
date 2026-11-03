using System.Collections.Generic;
using System.Threading;
using DOL.Database;

namespace DOL.GS
{
	/// <summary>
	/// Description r�sume de ITradeWindow.
	/// </summary>
	public interface ITradeWindow
	{
		List<DbInventoryItem> TradeItems { get; set;}
		List<DbInventoryItem> PartnerTradeItems { get; }

		long TradeMoney { get; set; }
		long PartnerTradeMoney { get; }

		GamePlayer Owner { get; }
		GamePlayer Partner { get; }

		int ItemsCount { get; }
		int PartnerItemsCount { get; }

		bool Repairing { get; set; }
		bool Combine { get; set; }
		
		bool AddItemToTrade(DbInventoryItem itemForTrade);
		void RemoveItemToTrade(DbInventoryItem itemToRemove);
		void AddMoneyToTrade(long money);
		
		bool AcceptTrade();
		void TradeUpdate();

		Lock Lock { get; }

		void CloseTrade();
	}
}
