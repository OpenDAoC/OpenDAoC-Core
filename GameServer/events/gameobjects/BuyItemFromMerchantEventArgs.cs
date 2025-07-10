
using DOL.Database;
using System;

namespace DOL.Events
{ 
	public class BuyItemFromMerchantEventArgs : EventArgs
	{
		private DbInventoryItem m_item; 
        public BuyItemFromMerchantEventArgs(DbInventoryItem item)
		{
			this.m_item = item; 
		}
		 
		public DbInventoryItem Item
		{
			get { return m_item; }
		}
		 
	}
} 