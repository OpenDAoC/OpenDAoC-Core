using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace DOL.GS
{
	/// <summary>
	/// TradeWindow is the object for tradewindow from the side of one trader 
	/// with all his money and items but nothing of other trader
	/// </summary>
	public class PlayerTradeWindow : ITradeWindow
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		public PlayerTradeWindow(GamePlayer owner, bool isRecipiantWindow, Lock sync)
		{
			if (owner == null)
				throw new ArgumentNullException("owner");
			
			m_owner = owner;
			m_tradeAccept = false;
			m_tradeItems = new List<DbInventoryItem>();
			m_tradeMoney = 0;
			m_combine = false;
			m_repair = false;
			m_recipiant = isRecipiantWindow;
			_lock = sync;
		}

		#region Fields

		/// <summary>
		/// Holds a list of tradeitems we offer to the other player
		/// </summary>
		protected List<DbInventoryItem> m_tradeItems;
		/// <summary>
		/// Holds money we offer to the other player
		/// </summary>
		protected long	m_tradeMoney;
		/// <summary>
		/// Holds if we have accepted the trade or not
		/// </summary>
		protected bool	m_tradeAccept;
		/// <summary>
		/// Holds the owner of this window and items in it
		/// </summary>
		protected GamePlayer m_owner;
		/// <summary>
		/// Holds our trade partner
		/// </summary>
		protected PlayerTradeWindow	m_partnerWindow;
		/// <summary>
		/// Holds the flag for repair
		/// </summary>
		protected bool m_repair;
		/// <summary>
		/// Holds the flag for combine (spellcraft)
		/// </summary>
		protected bool m_combine;
		/// <summary>
		/// Holds the flag to know the it's a recipiant window
		/// </summary>
		protected bool m_recipiant;
		/// <summary>
		/// Stores the begin changes count
		/// </summary>
		protected int m_changesCount;

		#endregion

		#region Properties

		/// <summary>
		/// Returns the array of items we offer for trade
		/// </summary>
		public List<DbInventoryItem> TradeItems
		{
			get { return m_tradeItems; }
			set { m_tradeItems = value; }
		}

		/// <summary>
		/// Returns the array of items the partner offer for trade
		/// </summary>
		public List<DbInventoryItem> PartnerTradeItems
		{
			get { return m_partnerWindow.TradeItems; }
		}

		/// <summary>
		/// Returns the money we offer for trade
		/// </summary>
		public long TradeMoney
		{
			get { return m_tradeMoney; }
			set { m_tradeMoney = value; }
		}

		/// <summary>
		/// Returns the money the partner offer for trade
		/// </summary>
		public long PartnerTradeMoney
		{
			get { return m_partnerWindow.TradeMoney; }
		}

		/// <summary>
		/// Gets the owner of this window and items in it
		/// </summary>
		public GamePlayer Owner
		{
			get { return m_owner; }
		}

		/// <summary>
		/// Gets the owner of this window and items in it
		/// </summary>
		public GamePlayer Partner
		{
			get { return m_partnerWindow.Owner; }
		}

		/// <summary>
		/// Gets the partner window of this window and items in it
		/// </summary>
		public PlayerTradeWindow PartnerWindow
		{
			set { m_partnerWindow = value; }
		}

		private readonly Lock _lock = new();
		public Lock Lock => _lock;

		/// <summary>
		/// Gets the item count in trade window
		/// </summary>
		public int ItemsCount
		{
			get { return m_tradeItems.Count; }
		}

		/// <summary>
		/// Gets the item count in partner trade window
		/// </summary>
		public int PartnerItemsCount
		{
			get { return m_partnerWindow.TradeItems.Count; }
		}

		/// <summary>
		/// Gets or sets the repair flag is switched
		/// </summary>
		public bool Repairing
		{
			get { return m_repair; }
			set 
			{ 		
				if(value == false)
				{
					m_partnerWindow.m_repair = false;
					m_repair = false;
					return;
				}

				if(!m_recipiant)
				{
					m_owner.Out.SendMessage("Only a recipient of a trade can initiate a repair.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					m_partnerWindow.m_repair = false;
					m_repair = false;
					return;
				}

				if(m_partnerWindow.ItemsCount != 1)
				{
					m_owner.Out.SendMessage("You can only repair one item at a time!",eChatType.CT_System,eChatLoc.CL_SystemWindow);
					m_partnerWindow.m_repair = false;
					m_repair = false;
					return;
				}

				if(ItemsCount > 0)
				{
					m_owner.Out.SendMessage("Your trade windows side must be empty to repair!",eChatType.CT_System,eChatLoc.CL_SystemWindow);
					m_partnerWindow.m_repair = false;
					m_repair = false;
					return;	
				}

				DbInventoryItem itemToRepair = (DbInventoryItem) m_partnerWindow.TradeItems[0];
				if(itemToRepair == null)
				{
					m_partnerWindow.m_repair = false;
					m_repair = false;
					return;
				}

				if(Repair.IsAllowedToBeginWork(m_owner, itemToRepair, 100))
				{
					m_partnerWindow.m_repair = true;
					m_repair = true;
					m_partnerWindow.m_combine = false;
					m_combine = false;
					return;
				}

				m_partnerWindow.m_repair = false;
				m_repair = false;
				return;
			}
		}

		/// <summary>
		/// Gets or sets the combine flag is switched
		/// </summary>
		public bool Combine
		{
			get { return m_combine; }
			set 
			{ 
				if(value == false)
				{
					m_partnerWindow.m_combine = false;
					m_combine = false;
					return;
				}

				if(!m_recipiant)
				{
					m_owner.Out.SendMessage("Only a recipient of a trade can initiate a combine.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					m_partnerWindow.m_combine = false;
					m_combine = false;
					return;
				}

				if(m_partnerWindow.ItemsCount != 1)
				{
					m_owner.Out.SendMessage("You can only combine your items into one item!",eChatType.CT_System,eChatLoc.CL_SystemWindow);
					m_partnerWindow.m_combine = false;
					m_combine = false;
					return;
				}

				DbInventoryItem itemToCombine = (DbInventoryItem) m_partnerWindow.TradeItems[0];
				if(itemToCombine == null)
				{
					m_partnerWindow.m_combine = false;
					m_combine = false;
					return;
				}

                // --------------------------------------------------------------
                // Luhz Crafting Update:
                // Players may now have any, and all, "primary" crafting skills.
                AbstractCraftingSkill skill = null;
                lock (m_owner.TradeWindow.Lock)
                {
                    foreach (DbInventoryItem i in m_owner.TradeWindow.TradeItems.ToList())
                    {
                        if (i.Object_Type == (int)eObjectType.AlchemyTincture)
                        {
                            if (m_owner.GetCraftingSkillValue(eCraftingSkill.Alchemy) > 0)
                            {
                                skill = CraftingMgr.getSkillbyEnum(eCraftingSkill.Alchemy);
                                break;
                            }
                        }
						else if (i.Object_Type == (int)eObjectType.SpellcraftGem)
						{
							if (m_owner.GetCraftingSkillValue(eCraftingSkill.SpellCrafting) > 0)
							{
								skill = CraftingMgr.getSkillbyEnum(eCraftingSkill.SpellCrafting);
								break;
							}
						}
	                }
                }
                // --------------------------------------------------------------
				if(skill != null && skill is AdvancedCraftingSkill advancedSkill)
				{
					if (advancedSkill.IsAllowedToCombine(m_owner, itemToCombine) && !advancedSkill.IsEnhancement(m_owner, itemToCombine))
                    {
						if(skill is SpellCrafting)
							((SpellCrafting)skill).ShowSpellCraftingInfo(m_owner, itemToCombine);

						m_partnerWindow.m_combine = true;
						m_combine = true;
						m_partnerWindow.m_repair = false;
						m_repair = false;
						return;
					}
				}

				m_partnerWindow.m_combine = false;
				m_combine = false;
				return;
			}
		}

		#endregion

		#region Add/Remove/Update

		/// <summary>
		/// The max amount of items that can be added to tradewindow
		/// </summary>
		public const int MAX_ITEMS = 10;

		/// <summary>
		/// Adds an item to the tradewindow
		/// </summary>
		/// <param name="itemForTrade">InventoryItem to add</param>
		/// <returns>true if added</returns>
		public bool AddItemToTrade(DbInventoryItem itemForTrade)
		{
			lock(Lock)
			{
				if (ItemLock.IsBlocked(m_owner, itemForTrade, "traded"))
					return false;

				if (CharacterModeRules.IsRaceTo50(Partner) && GamePlayer.IsBuffPotion(itemForTrade))
				{
					m_owner.Out.SendMessage("Buff potions cannot be traded to Race to 50 characters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}

				// allow admin and gm account opened windows to trade any item
				if (this.m_owner.Client.Account.PrivLevel == 1)
				{
					if (!itemForTrade.IsDropable || !itemForTrade.IsPickable || itemForTrade.IsNotLosingDur || !itemForTrade.IsTradable)
						return false;
				}
				if (TradeItems.Contains(itemForTrade))
					return false;
				if (TradeItems.Count >= MAX_ITEMS)
				{
					TradeUpdate();
					return false;
				}
				TradeItems.Add(itemForTrade);
				TradeUpdate();
				return true;
			}
		}

		/// <summary>
		/// Adds money to the tradewindow
		/// </summary>
		/// <param name="money">Array of money values to add</param>
		public void AddMoneyToTrade(long money)
		{
			lock(Lock)
			{
				TradeMoney += money;
				TradeUpdate();
			}
		}

		/// <summary>
		/// Removes an item from the tradewindow
		/// </summary>
		/// <param name="itemToRemove"></param>
		public void RemoveItemToTrade(DbInventoryItem itemToRemove)
		{
			if (itemToRemove == null)
				return;

			lock(Lock)
			{
				TradeItems.Remove(itemToRemove);
				if(!m_tradeAccept || !m_partnerWindow.m_tradeAccept) TradeUpdate();
			}
		}

		/// <summary>
		/// Updates the trade window
		/// </summary>
		public void TradeUpdate()
		{
			lock (Lock)
			{
				m_tradeAccept = false;
				m_partnerWindow.m_tradeAccept = false;

				if (m_changesCount > 0)
					return;

				if (m_changesCount < 0)
				{
					m_changesCount = 0;

					if (log.IsErrorEnabled)
						log.Error("Changes count is less than 0, forgot to add m_changesCount++?\n\n" + Environment.StackTrace);
				}
			}

			m_owner.Out.SendTradeWindow();
			m_partnerWindow.Owner.Out.SendTradeWindow();
		}

		#endregion	

		#region AcceptTrade/CloseTraide
		
		/// <summary>
		/// Called each time a player push the accept button to accept the trade
		/// </summary>
		public bool AcceptTrade()
		{
			lock (Lock)
			{
				m_tradeAccept = true;
				GamePlayer partner = m_partnerWindow.Owner;

				partner.Out.SendMessage(m_owner.Name + " has accepted the trade.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

				// Check if the tradepartner has also agreed to the trade
				if (!m_partnerWindow.m_tradeAccept) return false;

				bool logTrade = ServerProperties.Properties.LOG_TRADES;
				if (m_owner.Client.Account.PrivLevel > 1 || partner.Client.Account.PrivLevel > 1)
					logTrade = true;
				string gmActionAuthor = m_owner.Client.Account.PrivLevel > 1
					? m_owner.Client.Account.Name
					: partner.Client.Account.PrivLevel > 1
						? partner.Client.Account.Name
						: m_owner.Client.Account.Name;

				bool completedPlayerTrade = false;
				object ownerTradeItemsAudit = null;
				object partnerTradeItemsAudit = null;

				//Test if we and our partner have enough money
				bool enoughMoney        = m_owner.RemoveMoney(EMoneySink.Trade, partner, TradeMoney);
				bool partnerEnoughMoney = partner.RemoveMoney(EMoneySink.Trade, m_owner, m_partnerWindow.TradeMoney);

				//Check the preconditions
				if (!enoughMoney || !partnerEnoughMoney)
				{
					if (!enoughMoney)
					{
						//Reset the money if we don't have enough
						TradeMoney = 0;
                        if (partnerEnoughMoney)
                        {
                            partner.AddMoney(EMoneySource.TradeRefund, m_partnerWindow.TradeMoney);
                            InventoryLogging.LogInventoryAction(partner, m_owner, eInventoryActionType.Trade, m_partnerWindow.TradeMoney);
                        }

					    m_owner.Out.SendMessage("You don't have enough money.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						partner.Out.SendMessage(m_owner.Name + " doesn't have enough money.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
					}
					if (!partnerEnoughMoney)
					{
						//Reset the money if our partner doesn't have enough
						m_partnerWindow.TradeMoney = 0;
                        if (enoughMoney)
                        {
                            m_owner.AddMoney(EMoneySource.TradeRefund, TradeMoney);
                            InventoryLogging.LogInventoryAction(m_owner, partner, eInventoryActionType.Trade, TradeMoney);
                        }

					    partner.Out.SendMessage("You don't have enough money.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						m_owner.Out.SendMessage(partner.Name + " doesn't have enough money.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
					}

					//Update our tradewindow and return
					TradeUpdate();
					return false;
				}

				if(m_combine == true)
				{
					GamePlayer crafter = (m_recipiant == true ? m_owner : partner);					
                    // --------------------------------------------------------------
                    // Luhz Crafting Update:
                    // Players may now have any, and all, "primary" crafting skills.
                    // AbstractCraftingSkill skill = CraftingMgr.getSkillbyEnum(crafter.CraftingPrimarySkill);
                    AbstractCraftingSkill skill = null;
                    lock (crafter.TradeWindow.Lock)
                    {
                        foreach (DbInventoryItem i in crafter.TradeWindow.TradeItems.ToList())
                        {
                            if (i.Object_Type == (int)eObjectType.AlchemyTincture)
                            {
                                if (m_owner.GetCraftingSkillValue(eCraftingSkill.Alchemy) > 0)
                                {
                                    skill = CraftingMgr.getSkillbyEnum(eCraftingSkill.Alchemy);
                                    break;
                                }
                            }
                            else if (i.Object_Type == (int)eObjectType.SpellcraftGem)
                            {
                                if (crafter.GetCraftingSkillValue(eCraftingSkill.SpellCrafting) > 0)
                                {
                                    skill = CraftingMgr.getSkillbyEnum(eCraftingSkill.SpellCrafting);
                                    break;
                                }
                            }
                        }
                    }
                    // --------------------------------------------------------------
					if(skill != null && skill is AdvancedCraftingSkill)
					{
						((AdvancedCraftingSkill)skill).CombineItems(crafter);
					}
				}
				else if(m_repair == true)
				{
					GamePlayer crafter = (m_recipiant == true ? m_owner : partner);
					DbInventoryItem itemToRepair = (DbInventoryItem)(m_recipiant == true ? m_partnerWindow.TradeItems[0] : TradeItems[0]);
					if(itemToRepair != null)
					{
						crafter.RepairItem(itemToRepair);
					}
				}
				else
				{
					//Calculate the count of items 
					int myTradeItemsCount = m_tradeItems.Count;
					int partnerTradeItemsCount = m_partnerWindow.TradeItems.Count;

					//Test if we and our partner have enough space in inventory
					int mySpaceNeeded      = Math.Max(0, partnerTradeItemsCount - myTradeItemsCount);
					int partnerSpaceNeeded = Math.Max(0, myTradeItemsCount - partnerTradeItemsCount);
					bool enoughSpace        = m_owner.Inventory.IsSlotsFree(mySpaceNeeded, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
					bool partnerEnoughSpace = partner.Inventory.IsSlotsFree(partnerSpaceNeeded, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

					//Check the preconditions
					if (!enoughSpace || !partnerEnoughSpace)
					{
						if (!enoughSpace)
						{
							m_owner.Out.SendMessage("You don't have enough space in your inventory.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
							partner.Out.SendMessage(m_owner.Name + " doesn't have enough space in his inventory.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						}
						if (!partnerEnoughSpace)
						{
							partner.Out.SendMessage("You don't have enough space in your inventory.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
							m_owner.Out.SendMessage(partner.Name + " doesn't have enough space in his inventory.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						}

						//Update our tradewindow and return
						TradeUpdate();

                        //This was already removed above, needs to be returned to the players on trade failure.
                        m_owner.AddMoney(EMoneySource.TradeRefund, TradeMoney);
                        partner.AddMoney(EMoneySource.TradeRefund, m_partnerWindow.TradeMoney);

						return false;
					}

					List<DbInventoryItem> ownerTradeItems = TradeItems.ToList();
					List<DbInventoryItem> partnerTradeItems = m_partnerWindow.TradeItems.ToList();
					ownerTradeItemsAudit = AuditLogService.SnapshotItems(ownerTradeItems);
					partnerTradeItemsAudit = AuditLogService.SnapshotItems(partnerTradeItems);

					if (KeepReforgeService.WouldExceedFrontierResourceCarryCap(
						m_owner.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack),
						ownerTradeItems,
						partnerTradeItems,
						out EFrontierResource ownerResource,
						out int ownerResourceCount,
						KeepReforgeService.GetFrontierResourceCarryCap(m_owner)))
					{
						FrontierResourceInfo info = KeepReforgeService.GetFrontierResourceInfo(ownerResource);
						m_owner.Out.SendMessage($"You can only carry {KeepReforgeService.GetFrontierResourceCarryCap(m_owner)} {info.name} at a time.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						partner.Out.SendMessage($"{m_owner.Name} cannot carry {ownerResourceCount} {info.name}.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						TradeUpdate();
						m_owner.AddMoney(EMoneySource.TradeRefund, TradeMoney);
						partner.AddMoney(EMoneySource.TradeRefund, m_partnerWindow.TradeMoney);
						return false;
					}

					if (KeepReforgeService.WouldExceedFrontierResourceCarryCap(
						partner.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack),
						partnerTradeItems,
						ownerTradeItems,
						out EFrontierResource partnerResource,
						out int partnerResourceCount,
						KeepReforgeService.GetFrontierResourceCarryCap(partner)))
					{
						FrontierResourceInfo info = KeepReforgeService.GetFrontierResourceInfo(partnerResource);
						partner.Out.SendMessage($"You can only carry {KeepReforgeService.GetFrontierResourceCarryCap(partner)} {info.name} at a time.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						m_owner.Out.SendMessage($"{partner.Name} cannot carry {partnerResourceCount} {info.name}.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
						TradeUpdate();
						m_owner.AddMoney(EMoneySource.TradeRefund, TradeMoney);
						partner.AddMoney(EMoneySource.TradeRefund, m_partnerWindow.TradeMoney);
						return false;
					}

					//Now transfer everything
					m_owner.Inventory.BeginChanges();
					partner.Inventory.BeginChanges();
					m_changesCount++;
					m_partnerWindow.m_changesCount++;

					// remove all items first to make sure there is enough space
					// if inventory is full but removed items count >= received count
                    foreach (DbInventoryItem item in ownerTradeItems)
                    {
                        lock (m_owner.Inventory.Lock)
                        {
							if (!m_owner.Inventory.RemoveItemWithoutDbDeletion(item))
							{
								if (logTrade)
									GameServer.Instance.LogGMAction("   NOTItem: " + m_owner.Name + "(" + m_owner.Client.Account.Name + ") -> " + partner.Name + "(" + partner.Client.Account.Name + ") : " + item.Name + "(" + item.Id_nb + ")", gmActionAuthor);

								//BOT.Ban(m_owner, "Trade Hack");
								//BOT.Ban(partner, "Trade Hack");

								return false;
							}
                        }
                    }
                    foreach (DbInventoryItem item in partnerTradeItems)
                    {
                        lock (partner.Inventory.Lock)
                        {
							if (!partner.Inventory.RemoveItemWithoutDbDeletion(item))
							{
								if (logTrade)
									GameServer.Instance.LogGMAction("   NOTItem: " + m_owner.Name + "(" + m_owner.Client.Account.Name + ") -> " + partner.Name + "(" + partner.Client.Account.Name + ") : " + item.Name + "(" + item.Id_nb + ")", gmActionAuthor);

								//BOT.Ban(m_owner, "Trade Hack");
								//BOT.Ban(partner, "Trade Hack");

								return false;
							}
                        }
                    }

					foreach(DbInventoryItem item in ownerTradeItems)
					{
						if (m_owner.Guild != partner.Guild)
						{
							item.Emblem = 0;
						}

						bool tradeSuccess = false;

						DbInventoryItem itemtoadd = item;

						// If PLayer is not Infiltrator (9), Shadowblade (23), Nightshade (49), remove Envenom bonus before add the item in the inventory
						if (item.PoisonSpellID > 0 && !(partner.CharacterClass.ID == 9 || partner.CharacterClass.ID == 23 || partner.CharacterClass.ID == 49))
						{
							itemtoadd = GameInventoryItem.Create(itemtoadd);
							itemtoadd.PoisonCharges = 0;
							itemtoadd.PoisonMaxCharges = 0;
							itemtoadd.PoisonSpellID = 0;
						}

						if (item.IsDeleted)
						{
							tradeSuccess = partner.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, itemtoadd);
						}
						else
						{
							tradeSuccess = partner.Inventory.AddItemWithoutDbAddition(eInventorySlot.FirstEmptyBackpack, itemtoadd);
						}

						if (!tradeSuccess)
						{
							log.Error("Trade item was not added to Partner first free slot.  Owner = " + m_owner.Name + ", Partner = " + partner.Name + "; Item = " + item.Id_nb);
						}
						else
						{
                            InventoryLogging.LogInventoryAction(m_owner, partner, eInventoryActionType.Trade, item.Template, item.Count);
						    if (logTrade)
						    {
						        GameServer.Instance.LogGMAction("   Item: " + m_owner.Name + "(" + m_owner.Client.Account.Name + ") -> " + partner.Name + "(" + partner.Client.Account.Name + ") : " + item.Name + "(" + item.Id_nb + ")", gmActionAuthor);
						    }
						}
					}

					foreach(DbInventoryItem item in partnerTradeItems)
					{
						if (m_owner.Guild != partner.Guild)
						{
							item.Emblem = 0;
						}

						bool tradeSuccess = false;

						DbInventoryItem itemtoadd = item;

						// If PLayer is not Infiltrator (9), Shadowblade (23), Nightshade (49), remove Envenom bonus before add the item in the inventory
						if (item.PoisonSpellID > 0 && !(m_owner.CharacterClass.ID == 9 || m_owner.CharacterClass.ID == 23 || m_owner.CharacterClass.ID == 49))
						{
							itemtoadd = GameInventoryItem.Create(itemtoadd);
							itemtoadd.PoisonCharges = 0;
							itemtoadd.PoisonMaxCharges = 0;
							itemtoadd.PoisonSpellID = 0;
						}

						if (item.IsDeleted)
						{
							tradeSuccess = m_owner.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, itemtoadd);
						}
						else
						{
							tradeSuccess = m_owner.Inventory.AddItemWithoutDbAddition(eInventorySlot.FirstEmptyBackpack, itemtoadd);
						}

						if (!tradeSuccess)
						{
							log.Error("Trade item was not added to Owner first free slot.  Owner = " + m_owner.Name + ", Partner = " + partner.Name + "; Item = " + item.Id_nb);
						}
						else
						{
                            InventoryLogging.LogInventoryAction(partner, m_owner, eInventoryActionType.Trade, item.Template, item.Count);
						    if (logTrade)
						    {
						        GameServer.Instance.LogGMAction("   Item: " + partner.Name + "(" + partner.Client.Account.Name + ") -> " + m_owner.Name + "(" + m_owner.Client.Account.Name + ") : " + item.Name + "(" + item.Id_nb + ")", gmActionAuthor);
						    }
						}
					}

					m_owner.Inventory.CommitChanges();
					partner.Inventory.CommitChanges();
					m_changesCount--;
					m_partnerWindow.m_changesCount--;

					m_owner.Out.SendMessage("Trade Completed. " + myTradeItemsCount + " items for " + partnerTradeItemsCount + " items.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					partner.Out.SendMessage("Trade Completed. " + partnerTradeItemsCount + " items for " + myTradeItemsCount + " items.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

					m_owner.Inventory.SaveIntoDatabase(m_owner.InternalID);
					partner.Inventory.SaveIntoDatabase(partner.InternalID);
					completedPlayerTrade = true;
				}

				if(logTrade)
				{
					if(m_partnerWindow.TradeMoney > 0)
						GameServer.Instance.LogGMAction("  Money: "+partner.Name+"("+partner.Client.Account.Name+") -> "+m_owner.Name+"("+m_owner.Client.Account.Name+") : "+m_partnerWindow.TradeMoney+"coppers", gmActionAuthor);
					if(TradeMoney > 0)
						GameServer.Instance.LogGMAction("  Money: "+m_owner.Name+"("+m_owner.Client.Account.Name+") -> "+partner.Name+"("+partner.Client.Account.Name+") : "+TradeMoney+"coppers", gmActionAuthor);
				}

				if (TradeMoney > 0 || m_partnerWindow.TradeMoney > 0)
				{
					//Now add the money
					m_owner.AddMoney(EMoneySource.Trade, partner, m_partnerWindow.TradeMoney, "You get {0}.");
					partner.AddMoney(EMoneySource.Trade, m_owner, TradeMoney, "You get {0}.");
                    InventoryLogging.LogInventoryAction(m_owner, partner, eInventoryActionType.Trade, TradeMoney);
                    InventoryLogging.LogInventoryAction(partner, m_owner, eInventoryActionType.Trade, m_partnerWindow.TradeMoney);
					m_owner.SaveIntoDatabase();
					partner.SaveIntoDatabase();
				}

				if (completedPlayerTrade)
				{
					var tradeDetails = new
					{
						owner = AuditLogService.SnapshotPlayer(m_owner),
						partner = AuditLogService.SnapshotPlayer(partner),
						ownerOffer = new
						{
							money = TradeMoney,
							items = ownerTradeItemsAudit
						},
						partnerOffer = new
						{
							money = m_partnerWindow.TradeMoney,
							items = partnerTradeItemsAudit
						}
					};

					AuditLogService.Record(m_owner, AuditLogService.PlayerTradeCompleted, tradeDetails);
					AuditLogService.Record(partner, AuditLogService.PlayerTradeCompleted, tradeDetails);
				}

				CloseTrade();// Close the Trade Window

				return true;
			}
		}

		/// <summary>
		/// Closes the tradewindow
		/// </summary>
		public void CloseTrade()
		{
			lock(Lock)
			{
				m_owner.Out.SendCloseTradeWindow();
				m_partnerWindow.Owner.Out.SendCloseTradeWindow();
			}
			lock (m_owner)
			{
				m_owner.TradeWindow = null;
			}
			lock (m_partnerWindow.Owner)
			{
				m_partnerWindow.Owner.TradeWindow = null;
			}
		}
		#endregion
	}
}
