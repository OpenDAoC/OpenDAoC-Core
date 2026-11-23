using System;
using System.Collections;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.Language;

namespace DOL.GS
{
	/// <summary>
	/// Stable master that sells and takes horse route tickes
	/// </summary>
	[NPCGuildScript("Stable Master", eRealm.None)]
	public class GameStableMaster : GameMerchant
	{
		public const string GroupLeaderFlightTicketId = "blackthorn_group_leader_flight_ticket";

		private const int DragonFlyTemplateId = 301;
		private const int GryphonTemplateId = 302;
		private const int GroupLeaderFlightModel = 499;
		private const short GroupLeaderFlightSpeed = 1500;
		private const int GroupLeaderArrivalDistance = 180;
		private const int GroupLeaderFlightTimeout = 30000;
		private const int TicketPurchaseCooldownMilliseconds = 3 * 1000;
		private const string NextTicketPurchaseTimeProperty = "STABLE_MASTER_NEXT_TICKET_PURCHASE_TIME";

		/// <summary>
		/// Constructs a new stable master
		/// </summary>
		public GameStableMaster()
		{
		}

		public override void SendMerchantWindow(GamePlayer player)
		{
			player.Out.SendMerchantWindow(CreateGroupLeaderTravelItems(player), eMerchantWindowType.Normal);
		}

		/// <summary>
		/// Called when a player buys an item
		/// </summary>
		/// <param name="player">The player making the purchase</param>
		/// <param name="item_slot">slot of the item to be bought</param>
		/// <param name="number">Number to be bought</param>
		public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
		{
			// Buyback must be handled before the stable-master-specific flight logic.
			if (TryHandleBuybackPurchase(player, item_slot, number))
				return;

			//Get the template
			int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
			int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

			if (TryGetGroupLeaderFlightPosition(out int flightPage, out int flightSlot) &&
				pagenumber == flightPage &&
				slotnumber == flightSlot)
			{
				BuyGroupLeaderFlight(player);
				return;
			}

			DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
			if (template == null) return;

			//Calculate the amout of items
			int amountToBuy = number;

			// [BT] We dont want more then 1 ticket at a time
			if (amountToBuy > 1)
				amountToBuy = 1;

			if (template.PackSize > 0)
				amountToBuy *= template.PackSize;

			if (amountToBuy <= 0) return;

			//Calculate the value of items
			long totalValue = number * template.Price;

			GameInventoryItem item = GameInventoryItem.Create(template);

			lock (player.Inventory.Lock)
			{
				if ((item.Name.ToUpper().Contains("TICKET TO") || item.Description.ToUpper() == "TICKET") &&
					GameLoop.GameLoopTime < player.TempProperties.GetProperty<long>(NextTicketPurchaseTimeProperty, 0))
				{
					player.Out.SendMessage("Slow down!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				if (player.GetCurrentMoney() < totalValue)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}

				if (!player.Inventory.AddTemplate(item, amountToBuy, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.NotInventorySpace"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);
				//Generate the buy message
				string message;
				if (amountToBuy > 1)
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false), Money.GetString(totalValue));
				else
					message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));

				// Check if player has enough money and subtract the money
				if (!player.RemoveMoney(EMoneySink.Travel, new global::DOL.GS.Services.MoneyContext("Item", template.Id_nb, template.Name, amountToBuy), totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				{
					throw new Exception("Money amount changed while adding items.");
				}
				InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);

				if (item.Name.ToUpper().Contains("TICKET TO") || item.Description.ToUpper() == "TICKET")
					player.TempProperties.SetProperty(NextTicketPurchaseTimeProperty, GameLoop.GameLoopTime + TicketPurchaseCooldownMilliseconds);
			}

			if (item.Name.ToUpper().Contains("TICKET TO") || item.Description.ToUpper() == "TICKET")
			{
				// Give the ticket to the merchant
				DbInventoryItem ticket = player.Inventory.GetFirstItemByName(item.Name, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
				if (ticket != null)
					ReceiveItem(player, ticket);
			}
		}

		public static bool IsGroupLeaderFlightTicket(DbItemTemplate item)
		{
			return item != null && item.Id_nb == GroupLeaderFlightTicketId;
		}

		public static bool CanUseGroupLeaderFlight(GamePlayer player)
		{
			return player?.Group?.Leader is GamePlayer;
		}

		private MerchantTradeItems CreateGroupLeaderTravelItems(GamePlayer player)
		{
			if (TradeItems == null)
				return null;

			if (!TryGetGroupLeaderFlightPosition(out int page, out int slot))
				return TradeItems;

			MerchantTradeItems travelItems = new MerchantTradeItems(TradeItems.ItemsListID);
			travelItems.AddTradeItem(page, (eMerchantWindowSlot)slot, CreateGroupLeaderFlightTicket(player));

			return travelItems;
		}

		private bool TryGetGroupLeaderFlightPosition(out int page, out int slot)
		{
			page = 0;
			slot = 0;

			if (TradeItems == null)
				return false;

			for (int pageNumber = 0; pageNumber < MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS; pageNumber++)
			{
				var itemsInPage = TradeItems.GetItemsInPage(pageNumber);
				for (int slotNumber = (int)eMerchantWindowSlot.FirstInPage; slotNumber <= (int)eMerchantWindowSlot.LastInPage; slotNumber++)
				{
					if (itemsInPage == null || !itemsInPage.ContainsKey(slotNumber))
					{
						page = pageNumber;
						slot = slotNumber;
						return true;
					}
				}
			}

			return false;
		}

		private DbItemTemplate CreateGroupLeaderFlightTicket(GamePlayer player)
		{
			string mountName = GetGroupLeaderMountName(player);

			return new DbItemTemplate
			{
				Id_nb = GroupLeaderFlightTicketId,
				Name = $"{mountName} to group leader",
				Description = "TICKET",
				Level = 0,
				Item_Type = 40,
				Object_Type = 0,
				Color = GetGroupLeaderMountTemplate(player),
				Model = GroupLeaderFlightModel,
				Price = GetGroupLeaderFlightPrice(player),
				PackSize = 1,
				Quality = 100,
				Weight = 1
			};
		}

		private void BuyGroupLeaderFlight(GamePlayer player)
		{
			if (!CanUseGroupLeaderFlight(player))
			{
				SayTo(player, "This flight is kept for travelers who are grouped. Gather a company, then I will send you to its leader.");
				return;
			}

			if (player.Group.Leader == player)
			{
				SayTo(player, "You already stand as your group's leader. Even my finest mount cannot carry you closer to yourself.");
				return;
			}

			long price = GetGroupLeaderFlightPrice(player);
			if (player.GetCurrentMoney() < price)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(price)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!player.RemoveMoney(EMoneySink.Travel, price, $"You buy a flight to your group leader for {Money.GetString(price)}.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
				return;

			GamePlayer leader = player.Group.Leader;
			GameTaxi mount = new GameTaxi(NpcTemplateMgr.GetTemplate(GetGroupLeaderMountTemplate(player)))
			{
				Realm = player.Realm,
				X = X,
				Y = Y,
				Z = Z,
				CurrentRegion = CurrentRegion,
				Heading = GetHeading(leader),
				FixedSpeed = true,
				MaxSpeedBase = GroupLeaderFlightSpeed
			};

			mount.AddToWorld();
			new MountHorseAction(player, mount).Start(400);
			new GroupLeaderFlightAction(player, mount).Start(1200);
			if (!player.HideTips)
			    TipsCommandHandler.SendTipWindow(player, -1, DOL.GS.Tips.TipWindowMode.Browse);
		}


		/// <summary>
		/// How much faster than the route was drawn for the player rides, from realm standing. Every
		/// horse path carries its own speed limit per point, well under the mount's own maximum, so
		/// raising the mount's speed alone changes nothing: the limit has to be lifted with it.
		/// </summary>
		private static double GetHorseRouteSpeedMultiplier(GamePlayer player)
		{
			int tier = RealmStandingBonusMgr.GetBonusTier(player: player, bonus: EStandingBonus.HorseRouteSpeed);
			return tier <= 0 ? 1.0 : RealmStandingCatalog.GetHorseRouteSpeedMultiplier(tier);
		}
		private static int GetGroupLeaderMountTemplate(GamePlayer player)
		{
			return player != null && player.Realm == eRealm.Midgard ? GryphonTemplateId : DragonFlyTemplateId;
		}

		private static string GetGroupLeaderMountName(GamePlayer player)
		{
			return GetGroupLeaderMountTemplate(player) == GryphonTemplateId ? "Gryphon" : "Dragonfly";
		}

		private static long GetGroupLeaderFlightPrice(GamePlayer player)
		{
			int level = player != null ? Math.Max(1, (int)player.Level) : 1;
			int lootLevel = level + 1;
			long baseMobMoney = 2 + ((lootLevel * lootLevel * lootLevel) >> 3);

			return Math.Max(1L, (long)(baseMobMoney * ServerProperties.Properties.MONEY_DROP) * 10);
		}

		private static Point3D GetArrivalPoint(GamePlayer leader)
		{
			Point2D point = leader.GetPointFromHeading((ushort)((leader.Heading + 2048) & 0xFFF), 96);
			return new Point3D(point.X, point.Y, leader.Z);
		}

		/// <summary>
		/// Called when the living is about to get an item from someone
		/// else
		/// </summary>
		/// <param name="source">Source from where to get the item</param>
		/// <param name="item">Item to get</param>
		/// <returns>true if the item was successfully received</returns>
		public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
		{
			if (source == null || item == null) return false;
			
			if (RewardQuestTemplates.Count > 0)
			{
				foreach (var quest in RewardQuestTemplates)
				{
					quest.Notify(GameLivingEvent.ReceiveItem, this, new ReceiveItemEventArgs(source, this, item));
				}
			}

			if (source is GamePlayer)
			{
				GamePlayer player = (GamePlayer)source;

				if (item.Item_Type == 40 && isItemInMerchantList(item))
				{
					PathPoint path = MovementMgr.LoadPath(item.Id_nb);

					if ((path != null) && ((Math.Abs(path.X - this.X)) < 500) && ((Math.Abs(path.Y - this.Y)) < 500))
					{
						player.Inventory.RemoveCountFromStack(item, 1);
                        InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template);

						GameTaxi mount;
						
						// item.Color of ticket is used for npctemplate. defaults to standard horse if item.color is 0
						// item.Color(313)=hib horse, item.Color(312)=mid horse, item.Color(311)=alb horse
						if (item.Color > 0)
						{
							mount = new GameTaxi(NpcTemplateMgr.GetTemplate(item.Color));
						}
						else
						{
                            mount = new GameTaxi();

                            foreach (GameNPC npc in GetNPCsInRadius(400))
                            { 
                                if (npc.Name == LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "GameStableMaster.ReceiveItem.HorseName"))
                                {
                                    mount.Model = npc.Model;
                                    mount.Name = npc.Name;
                                    break;
                                }
                            }
						}
						
						switch ((eRace)player.Race)
						{
							case eRace.Lurikeen:
								mount.Size = 38;
								break;
							case eRace.Kobold:
								mount.Size = 38;
								break;
							case eRace.Dwarf:
								mount.Size = 42;
								break;
							case eRace.Inconnu:
								mount.Size = 45;
								break;
							case eRace.Frostalf:
								mount.Size = 48;
								break;
							case eRace.Shar:
								mount.Size = 48;
								break;
							case eRace.Briton:
								mount.Size = 50;
								break;
							case eRace.Saracen:
								mount.Size = 48;
								break;
							case eRace.Celt:
								mount.Size = 50;
								break;
							case eRace.Valkyn:
								mount.Size = 52;
								break;
							case eRace.Avalonian:
								mount.Size = 52;
								break;
							case eRace.Highlander:
								mount.Size = 55;
								break;
							case eRace.Norseman:
								mount.Size = 50;
								break;
							case eRace.Elf:
								mount.Size = 52;
								break;
							case eRace.Sylvan:
								mount.Size = 55;
								break;
							case eRace.Firbolg:
								mount.Size = 62;
								break;
							case eRace.HalfOgre:
								mount.Size = 62;
								break;
							case eRace.AlbionMinotaur:
								mount.Size = 65;
								break;
							case eRace.MidgardMinotaur:
								mount.Size = 65;
								break;
							case eRace.HiberniaMinotaur:
								mount.Size = 65;
								break;
							case eRace.Troll:
								mount.Size = 67;
								break;
							default:
								mount.Size = 50;
								break;
						}

						mount.Realm = source.Realm;
						mount.X = path.X;
						mount.Y = path.Y;
						mount.Z = path.Z;
						mount.CurrentRegion = CurrentRegion;
						mount.Heading = path.GetHeading( path.Next );
						double routeSpeedMultiplier = GetHorseRouteSpeedMultiplier(player);
						mount.FixedSpeed = true;
						mount.PathSpeedMultiplier = routeSpeedMultiplier;
						mount.MaxSpeedBase = (short) Math.Min(NpcMovementComponent.MAX_SPEED_FOR_CLIENT, 1500 * routeSpeedMultiplier);
						mount.AddToWorld();
						mount.CurrentPathPoint = path;
						new MountHorseAction(player, mount).Start(400);
						new HorseRideAction(mount).Start(4000);
						if (!player.HideTips)
						    TipsCommandHandler.SendTipWindow(player, -1, DOL.GS.Tips.TipWindowMode.Browse);
						return true;
					}
				}
				else
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameStableMaster.ReceiveItem.UnknownWay"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}
			return false;
		}

		private bool isItemInMerchantList(DbInventoryItem item)
		{
			if (m_tradeItems != null)
			{
				return m_tradeItems.GetAllItems().Exists(A => A.Id_nb == item.Id_nb);
			}
			return false;
		}

		/// <summary>
		/// Handles delayed player mount on horse
		/// </summary>
		protected class MountHorseAction : ECSGameTimerWrapperBase
		{
			/// <summary>
			/// The target horse
			/// </summary>
			protected readonly GameNPC m_horse;

			/// <summary>
			/// Constructs a new MountHorseAction
			/// </summary>
			/// <param name="actionSource">The action source</param>
			/// <param name="horse">The target horse</param>
			public MountHorseAction(GamePlayer actionSource, GameNPC horse) : base(actionSource)
			{
				if (horse == null)
					throw new ArgumentNullException("horse");
				m_horse = horse;
			}

			/// <summary>
			/// Called on every timer tick
			/// </summary>
			protected override int OnTick(ECSGameTimer timer)
			{
				GamePlayer player = (GamePlayer) timer.Owner;
				player.MountSteed(m_horse, true);
				return 0;
			}
		}

		/// <summary>
		/// Handles delayed horse ride actions
		/// </summary>
		protected class HorseRideAction : ECSGameTimerWrapperBase
		{
			/// <summary>
			/// Constructs a new HorseStartAction
			/// </summary>
			/// <param name="actionSource"></param>
			public HorseRideAction(GameNPC actionSource) : base(actionSource) { }

			/// <summary>
			/// Called on every timer tick
			/// </summary>
			protected override int OnTick(ECSGameTimer timer)
			{
				GameNPC horse = (GameNPC) timer.Owner;
				horse.MoveOnPath(horse.MaxSpeed);
				return 0;
			}
		}

		protected class GroupLeaderFlightAction : ECSGameTimerWrapperBase
		{
			private readonly GameTaxi m_mount;
			private readonly long m_timeoutAt;

			public GroupLeaderFlightAction(GamePlayer actionSource, GameTaxi mount) : base(actionSource)
			{
				m_mount = mount ?? throw new ArgumentNullException(nameof(mount));
				m_timeoutAt = GameLoop.GameLoopTime + GroupLeaderFlightTimeout;
			}

			protected override int OnTick(ECSGameTimer timer)
			{
				GamePlayer player = (GamePlayer)timer.Owner;
				GamePlayer leader = player?.Group?.Leader;

				if (player == null || leader == null || player.Group == null)
				{
					EndFlight(player, null);
					return 0;
				}

				if (player.CurrentRegionID != leader.CurrentRegionID || GameLoop.GameLoopTime >= m_timeoutAt)
				{
					EndFlight(player, leader);
					return 0;
				}

				Point3D arrival = GetArrivalPoint(leader);
				if (m_mount.IsWithinRadius(arrival, GroupLeaderArrivalDistance))
				{
					EndFlight(player, leader);
					return 0;
				}

				m_mount.WalkTo(arrival, GroupLeaderFlightSpeed);
				return 1000;
			}

			private void EndFlight(GamePlayer player, GamePlayer leader)
			{
				if (player != null && leader != null)
				{
					Point3D arrival = GetArrivalPoint(leader);
					player.MoveTo(leader.CurrentRegionID, arrival.X, arrival.Y, arrival.Z, leader.Heading);
				}
				else
				{
					player?.DismountSteed(true);
				}

				m_mount.RemoveFromWorld();
			}
		}
	}
}
