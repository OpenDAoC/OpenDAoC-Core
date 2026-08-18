using DOL.GS.Housing;

namespace DOL.GS.PacketHandler.Client.v168
{
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.BuyRequest, "Handles player buy", eClientStatus.PlayerInGame)]
	public class PlayerBuyRequestHandler : PacketHandler
	{
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			if (client.Player == null)
				return;

			uint X = packet.ReadInt();
			uint Y = packet.ReadInt();
			ushort id = packet.ReadShort();
			ushort item_slot = packet.ReadShort();
			byte item_count = (byte)packet.ReadByte();
			byte menu_id = (byte)packet.ReadByte();

			switch ((eMerchantWindowType)menu_id)
			{
				case eMerchantWindowType.HousingInsideShop:
				case eMerchantWindowType.HousingOutsideShop:
				case eMerchantWindowType.HousingBindstoneHookpoint:
				case eMerchantWindowType.HousingCraftingHookpoint:
				case eMerchantWindowType.HousingNPCHookpoint:
				case eMerchantWindowType.HousingVaultHookpoint:
				case eMerchantWindowType.HousingDeedMenu:
					{
						HouseMgr.BuyHousingItem(client.Player, item_slot, item_count, (eMerchantWindowType)menu_id);
						break;
					}
					default:
					{
						// A visible buyback window owns the request, even if the client
						// target changed after the window was opened.
						if (GameMerchant.TryHandleActiveBuybackPurchase(client.Player, item_slot, item_count))
							break;

						if (client.Player.TargetObject == null)
							return;

						//Forward the buy process to the merchant
						if (client.Player.TargetObject is GameMerchant merchant)
						{
							// Buyback must be handled before merchant-specific purchase
							// overrides. Those overrides may otherwise sell the catalogue
							// item at the selected slot instead.
							if (merchant.TryHandleBuybackPurchase(client.Player, item_slot, item_count))
								break;

							// Let merchant choose what happens for a normal purchase.
							merchant.OnPlayerBuy(client.Player, item_slot, item_count);
						}
						else if (client.Player.TargetObject is GameGuardMerchant guardMerchant)
						{
							guardMerchant.OnPlayerBuy(client.Player, item_slot, item_count);
						}
						else if (client.Player.TargetObject is GameItemCurrencyGuardMerchant guardCurrencyMerchant)
						{
							guardCurrencyMerchant.OnPlayerBuy(client.Player, item_slot, item_count);
						}
						else if (client.Player.TargetObject is GameLotMarker lot)
						{
							lot.OnPlayerBuy(client.Player, item_slot, item_count);
						}
						break;
					}
			}
		}
	}
}
