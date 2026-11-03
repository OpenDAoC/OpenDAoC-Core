
using DOL.Database;
using System;

namespace DOL.Events
{ 
	public class BuyItemFromMerchantEventArgs : EventArgs
	{
		private DbInventoryItem m_item; 
		public BuyItemFromMerchantEventArgs(DbInventoryItem item, int amount = 1)
		{
			this.m_item = item; 
			Amount = Math.Max(1, amount);
		}
		 
		public DbInventoryItem Item
		{
			get { return m_item; }
		}

		/// <summary>
		/// The number of inventory items granted by the purchase. This can be greater
		/// than one when the merchant purchase uses a pack size or quantity.
		/// </summary>
		public int Amount { get; }
		 
	}
}
