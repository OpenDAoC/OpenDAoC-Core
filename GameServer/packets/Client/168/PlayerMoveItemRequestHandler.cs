using DOL.Database;
using DOL.Events;
using DOL.Language;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.PlayerMoveItem, "Handle Moving Items Request", eClientStatus.PlayerInGame)]
    public class PlayerMoveItemRequestHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (client.Player == null)
                return;

            _ = packet.ReadShort();
            eInventorySlot toClientSlot = (eInventorySlot) packet.ReadShort();
            eInventorySlot fromClientSlot = (eInventorySlot) packet.ReadShort();
            ushort itemCount = packet.ReadShort();

            // If `toClientSlot` is > 1000, then the target is a `GameObject` with an `ObjectID` of `toClientSlot` - 1000.
            if ((int) toClientSlot > 1000)
            {
                MoveItemToTargetObject(client, toClientSlot, fromClientSlot, itemCount);
                return;
            }

            // Try to convert `PlayerPaperDoll` into an actual slot, using the source slot as context.
            if (toClientSlot is eInventorySlot.PlayerPaperDoll or eInventorySlot.NewPlayerPaperDoll)
            {
                if (!ConvertPaperDollDestinationSlot(client, fromClientSlot, out toClientSlot))
                {
                    client.Out.SendInventorySlotsUpdate(null);
                    return;
                }
            }

            // Let `GameInventoryObject` handle the move, if there's any.
            if (client.Player.ActiveInventoryObject?.MoveItem(client.Player, fromClientSlot, toClientSlot, itemCount) == true)
                return;

            bool isFromSlotValid = fromClientSlot is (>= eInventorySlot.Ground and <= eInventorySlot.LastBackpack) or
                                                     (>= eInventorySlot.FirstVault and <= eInventorySlot.LastVault) or
                                                     (>= eInventorySlot.FirstBagHorse and <= eInventorySlot.LastBagHorse);

            if (!isFromSlotValid)
            {
                client.Out.SendInventoryItemsUpdate(null);
                return;
            }

            bool isToSlotValid = toClientSlot is eInventorySlot.GeneralVault or
                                                 (>= eInventorySlot.Ground and <= eInventorySlot.LastBackpack) or
                                                 (>= eInventorySlot.FirstVault and <= eInventorySlot.LastVault) or
                                                 (>= eInventorySlot.FirstBagHorse and <= eInventorySlot.LastBagHorse);

            if (!isToSlotValid)
            {
                client.Out.SendInventoryItemsUpdate(null);
                return;
            }

            // The character vault only opens at a vault keeper, but nothing stopped a client (or the BTUI bridge)
            // from sending vault slots anywhere. Open vaults that aren't the player's own (house, account, magical
            // bag) were handled by `ActiveInventoryObject` above.
            if ((IsCharacterVaultSlot(fromClientSlot) || IsCharacterVaultSlot(toClientSlot)) && !CanUseCharacterVault(client.Player))
            {
                client.Out.SendMessage("You must be near a vault keeper to move personal vault items.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                client.Out.SendInventoryItemsUpdate(null);
                return;
            }

            // Are we dropping the item?
            if (toClientSlot == eInventorySlot.Ground)
            {
                DropItem(client.Player, fromClientSlot);
                return;
            }

            // Are we shift right clicking with a character vault open?
            // House and account vaults are handled by `GameInventoryObject`.
            if (toClientSlot is eInventorySlot.GeneralVault)
            {
                MoveItemBetweenVaultAndInventory(client, fromClientSlot, itemCount);
                return;
            }

            // We're simply moving the item from one inventory slot to another.
            EquipItem(client.Player, fromClientSlot, toClientSlot, itemCount);
        }

        /// <summary>
        /// Moves an item between two of the player's own inventory slots, applying the equip slot correction below.
        /// If the destination is the left hand weapon slot, it may be changed to the right hand slot, because left
        /// hand weapons are valid in the right hand slot but most classes can't use left hand weapons.
        /// </summary>
        public static bool EquipItem(GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, int itemCount)
        {
            if (toClientSlot == eInventorySlot.LeftHandWeapon)
            {
                var itemBeingMoved = player.Inventory.GetItem(fromClientSlot);
                if (itemBeingMoved != null && itemBeingMoved.Object_Type != (int)eObjectType.Shield) // don't apply this logic to shields
                {
                    // this player can't use left hand weapons, so we need to change the destination slot to the right hand weapon slot
                    if (player.CharacterClass.CanUseLefthandedWeapon == false)
                    {
                        toClientSlot = eInventorySlot.RightHandWeapon;
                    }
                    else
                    {
                        // go into the first empty slot, starting with right hand, then left hand
                        // it checks twohanded because weirdly enough that is the active slot if you have Nothing - Left Hand Equipped - Nothing
                        if (player.ActiveWeapon == null && (player.ActiveWeaponSlot == eActiveWeaponSlot.TwoHanded || player.ActiveWeaponSlot == eActiveWeaponSlot.Standard))
                        {
                            toClientSlot = eInventorySlot.RightHandWeapon;
                        }
                        else if (player.ActiveWeapon != null && player.ActiveWeaponSlot == eActiveWeaponSlot.Distance && player.Inventory.IsSlotsFree(1, eInventorySlot.RightHandWeapon, eInventorySlot.RightHandWeapon))
                        {
                            // I put this in a separate else to avoid the IsSlotsFree call if possible, and avoid a giant if statement
                            // If the player has a ranged weapon active, and nothing in their right hand slot, go into that.
                            toClientSlot = eInventorySlot.RightHandWeapon;
                        }
                        else if (itemBeingMoved.Object_Type == (int)eObjectType.LeftAxe && player.CharacterClass.ID == (int)eCharacterClass.Savage)
                        {
                            // put left axes into the right hand of savages
                            toClientSlot = eInventorySlot.RightHandWeapon;
                        }
                    }
                    // else, it will stay as left hand weapon, either filling an empty left hand slot or replacing the previous left hand weapon.
                }
            }

            return player.Inventory.MoveItem(fromClientSlot, toClientSlot, itemCount);
        }

        private static bool IsCharacterVaultSlot(eInventorySlot slot)
        {
            return slot is eInventorySlot.GeneralVault or (>= eInventorySlot.FirstVault and <= eInventorySlot.LastVault);
        }

        private static bool CanUseCharacterVault(GamePlayer player)
        {
            if (ServerProperties.Properties.ALLOW_VAULT_COMMAND || player.Client.Account.PrivLevel > (uint) ePrivLevel.Player)
                return true;

            foreach (GameNPC npc in player.GetNPCsInRadius(ServerProperties.Properties.WORLD_PICKUP_DISTANCE))
            {
                if (npc is GameVaultKeeper)
                    return true;
            }

            return false;
        }

        private static bool ConvertPaperDollDestinationSlot(GameClient client, eInventorySlot fromClientSlot, out eInventorySlot toClientSlot)
        {
            if (GameInventoryObjectExtensions.IsEquipmentSlot(fromClientSlot))
            {
                toClientSlot = client.Player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                return true;
            }
            else
            {
                DbInventoryItem item = null;

                if (GameInventoryObjectExtensions.IsCharacterInventorySlot(fromClientSlot) || GameInventoryObjectExtensions.IsCharacterVaultSlot(fromClientSlot))
                    item = client.Player.Inventory.GetItem(fromClientSlot);
                else
                    client.Player.ActiveInventoryObject?.TryGetItem(client.Player, (int) fromClientSlot, out item);

                if (item == null)
                {
                    toClientSlot = eInventorySlot.Invalid;
                    return false;
                }

                if (GameInventoryObjectExtensions.IsEquipmentSlot((eInventorySlot) item.Item_Type))
                {
                    toClientSlot = (eInventorySlot) item.Item_Type;

                    if (toClientSlot is eInventorySlot.LeftBracer or eInventorySlot.RightBracer)
                    {
                        if (client.Player.Inventory.GetItem(eInventorySlot.LeftBracer) == null)
                            toClientSlot = eInventorySlot.LeftBracer;
                        else
                            toClientSlot = eInventorySlot.RightBracer;
                    }
                    else if (toClientSlot is eInventorySlot.LeftRing or eInventorySlot.RightRing)
                    {
                        if (client.Player.Inventory.GetItem(eInventorySlot.LeftRing) == null)
                            toClientSlot = eInventorySlot.LeftRing;
                        else
                            toClientSlot = eInventorySlot.RightRing;
                    }
                    else if (toClientSlot is eInventorySlot.LeftHandWeapon && (eObjectType) item.Object_Type is not eObjectType.Shield)
                    {
                        // Simplify the logic by not handling one-handed weapons in the two-handed slot, as this would be confusing even for the player.
                        // Prioritize right hand slot.
                        if (!client.Player.attackComponent.CanUseLefthandedWeapon || client.Player.Inventory.GetItem(eInventorySlot.RightHandWeapon) == null)
                            toClientSlot = eInventorySlot.RightHandWeapon;
                    }

                    return true;
                }
            }

            toClientSlot = eInventorySlot.Invalid;
            return false;
        }

        private static void MoveItemToTargetObject(GameClient client, eInventorySlot toClientSlot, eInventorySlot fromClientSlot, ushort itemCount)
        {
            ushort objectID = (ushort) (toClientSlot - 1000);
            GameObject obj = WorldMgr.GetObjectByIDFromRegion(client.Player.CurrentRegionID, objectID);

            if (obj == null || obj.ObjectState != GameObject.eObjectState.Active)
            {
                client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                client.Out.SendMessage("Invalid trade target.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            GamePlayer tradeTarget = obj as GamePlayer;

            // If our target is another player we set the trade target.
            // trade permissions are checked in `GamePlayer`.
            if (tradeTarget != null)
            {
                if (tradeTarget.Client.ClientState != GameClient.eClientState.Playing)
                {
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    client.Out.SendMessage("Can't trade with inactive players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (tradeTarget == client.Player)
                {
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    client.Out.SendMessage("You can't trade with yourself, silly!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (!GameServer.ServerRules.IsAllowedToTrade(client.Player, tradeTarget, false))
                {
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }
            }

            // Is the item we want to move in our backpack?
            // We also allow drag'n drop from equipped to item-modifying NPCs.
            if (GameInventoryObjectExtensions.IsBackpackSlot(fromClientSlot) ||
                (GameInventoryObjectExtensions.IsEquipmentSlot(fromClientSlot) && obj is Blacksmith or Recharger or I50ProcChargeNPC))
            {
                if (!obj.IsWithinRadius(client.Player, WorldMgr.GIVE_ITEM_DISTANCE))
                {
                    if (obj is GamePlayer player)
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "PlayerMoveItemRequestHandler.TooFarAway", client.Player.GetName(player)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    else
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "PlayerMoveItemRequestHandler.TooFarAway", obj.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

                DbInventoryItem item = client.Player.Inventory.GetItem(fromClientSlot);

                if (item == null)
                {
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

				// Quest items may only be consumed by the Quest Director objective that owns the
				// current hand-in. Resolve that path before generic NPC/event handlers so a wrong
				// NPC cannot accept and destroy the item.
				if (QuestItemProtection.IsProtected(item))
				{
					if (obj is GameNPC protectedItemNpc && protectedItemNpc.TryHandleDirectorReceiveItem(client.Player, item))
					{
						client.Out.SendInventorySlotsUpdate([fromClientSlot]);
						return;
					}

					client.Player.Out.SendMessage("This quest item can only be delivered as part of its active quest.",
						eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					client.Out.SendInventorySlotsUpdate([fromClientSlot]);
					return;
				}

                if (obj is not GameNPC || item.Count == 1)
                {
                    // See if any event handlers will handle this move.
                    client.Player.Notify(GamePlayerEvent.GiveItem, client.Player, new GiveItemEventArgs(client.Player, obj, item));

                    // If the item has been removed by the event handlers, return.
                    if (item == null || item.OwnerID == null)
                    {
                        client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                        return;
                    }
                }

                if (tradeTarget != null)
                {
                    // This is a player trade, let trade code handle.
                    tradeTarget.ReceiveTradeItem(client.Player, item);
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

				if (obj is GameNPC npc && npc.HandleTownNpcCraftedSupplyTurnIn(client.Player, item))
				{
					client.Out.SendInventorySlotsUpdate([fromClientSlot]);
					return;
				}

				// Quest Director deliveries must be handled before custom NPC ReceiveItem
				// overrides (for example Enchanter), which may reject non-crafting items.
				if (obj is GameNPC directorNpc && directorNpc.TryHandleDirectorReceiveItem(client.Player, item))
				{
					client.Out.SendInventorySlotsUpdate([fromClientSlot]);
					return;
				}

				if (obj.ReceiveItem(client.Player, item))
                {
                    // This object was expecting an item and handled it.
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

                client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                return;
            }

            // Is the "item" we want to move money? For Version 1.78+
            if (client.Version >= GameClient.eClientVersion.Version178 && fromClientSlot >= eInventorySlot.Mithril178 && fromClientSlot <= eInventorySlot.Copper178)
                fromClientSlot -= eInventorySlot.Mithril178 - eInventorySlot.Mithril;

            // Is the "item" we want to move money?
            if (fromClientSlot is >= eInventorySlot.Mithril and <= eInventorySlot.Copper)
            {
                int[] money = new int[5];
                money[fromClientSlot - eInventorySlot.Mithril] = itemCount;
                long flatMoney = Money.GetMoney(money[0], money[1], money[2], money[3], money[4]);

                if (client.Version >= GameClient.eClientVersion.Version178)
                    fromClientSlot += eInventorySlot.Mithril178 - eInventorySlot.Mithril;

                if (!obj.IsWithinRadius(client.Player, WorldMgr.GIVE_ITEM_DISTANCE))
                {
                    if (obj is GamePlayer player)
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "PlayerMoveItemRequestHandler.TooFarAway", client.Player.GetName(player)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    else
                        client.Out.SendMessage(LanguageMgr.GetTranslation(client.Account.Language, "PlayerMoveItemRequestHandler.TooFarAway", obj.GetName(0, false)), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

                if (flatMoney > client.Player.GetCurrentMoney())
                {
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

                client.Player.Notify(GamePlayerEvent.GiveMoney, client.Player, new GiveMoneyEventArgs(client.Player, obj, flatMoney));

                if (tradeTarget != null)
                {
                    tradeTarget.ReceiveTradeMoney(client.Player, flatMoney);
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

                if (obj.ReceiveMoney(client.Player, flatMoney))
                {
                    client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                    return;
                }

                client.Out.SendInventorySlotsUpdate([fromClientSlot]);
                return;
            }

            client.Out.SendInventoryItemsUpdate(null);
        }

        /// <summary>
        /// Drops the item in the given slot on the ground, sending the player the same messaging and inventory
        /// updates as a client-initiated drop. Returns true if the item was dropped.
        /// </summary>
        public static bool DropItem(GamePlayer player, eInventorySlot fromClientSlot)
        {
            DbInventoryItem item = player.Inventory.GetItem(fromClientSlot);

            if (item == null)
            {
                player.Out.SendInventorySlotsUpdate([fromClientSlot]);
                player.Out.SendMessage($"Invalid item (slot #{fromClientSlot}).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (player.DropItem(fromClientSlot))
            {
                player.Out.SendMessage($"You drop {item.GetName(0, false)} on the ground!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            player.Out.SendInventoryItemsUpdate(null);
            return false;
        }

        private static void MoveItemBetweenVaultAndInventory(GameClient client, eInventorySlot fromClientSlot, ushort itemCount)
        {
            eInventorySlot toClientSlot;
            DbInventoryItem item = client.Player.Inventory.GetItem(fromClientSlot);

            if (item == null)
                return;

            eInventorySlot first;
            eInventorySlot last;

            if (GameInventoryObjectExtensions.IsCharacterInventorySlot(fromClientSlot))
            {
                first = eInventorySlot.FirstVault;
                last = eInventorySlot.LastVault;
            }
            else if (GameInventoryObjectExtensions.IsCharacterVaultSlot(fromClientSlot))
            {
                first = eInventorySlot.FirstBackpack;
                last = eInventorySlot.LastBackpack;
            }
            else
                return;

            toClientSlot = item.IsStackable ?
                           client.Player.Inventory.FindFirstPartiallyFullSlot(first, last, item) :
                           client.Player.Inventory.FindFirstEmptySlot(first, last);
            client.Player.Inventory.MoveItem(fromClientSlot, toClientSlot, itemCount);
        }
    }
}
