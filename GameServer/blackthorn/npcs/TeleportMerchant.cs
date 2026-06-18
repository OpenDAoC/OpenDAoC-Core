using System;
using System.Collections;
using System.Collections.Specialized;
using DOL.Database;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using DOL.Language;
using System.Linq;
using System.Collections.Generic;
using DOL.GS.Spells;
namespace DOL.GS
{
    /// <summary>
    /// Stable master that sells and takes horse route tickes
    /// </summary>
    public class TeleportMerchant : GameMerchant
    {
        
        public override void LoadFromDatabase(DataObject merchantobject)
        {
            DbMob merchant = (DbMob)merchantobject;
            if (merchant.ItemsListTemplateID != null && merchant.ItemsListTemplateID.Length > 0)
                m_tradeItems = new TeleportMerchantTradeItems(merchant.ItemsListTemplateID);
        }
        public override bool Interact(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel >= (int)ePrivLevel.GM)
            {
                string msg = $"As a GM, you can refresh this teleporter's list of options (if you've edited them) - do you wish to [refresh]?\n";
                if (string.IsNullOrEmpty(this.m_tradeItems.ItemsListID)) {
                    msg += $"This merchant currently doesn't have an ItemListID, add one with /merchant sell add id\n";
                }
                msg += $"\n\nInstructions:todo";

                SayTo(player, msg);
            }
            return base.Interact(player);
        }
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (base.WhisperReceive(source, text))
            {
                GamePlayer player = source as GamePlayer;
                if (player.Client.Account.PrivLevel >= (int)ePrivLevel.GM)
                {
                    switch (text)
                    {
                        case "refresh":
                            TeleportMerchantTradeItems teleportTradeItems = m_tradeItems as TeleportMerchantTradeItems;
          
                            teleportTradeItems.Refresh();
                            SayTo(player, "Refreshed!");
                            break;
                    }
                    return true;
                }
                return false;
            }
            return false;
        }
        /// <summary>
        /// Called when a player buys an item
        /// </summary>
        /// <param name="player">The player making the purchase</param>
        /// <param name="item_slot">slot of the item to be bought</param>
        /// <param name="number">Number to be bought</param>
        public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
        {
            if (TryHandleBuybackPurchase(player, item_slot, number))
                return;

            //Get the template
            int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;

            DbItemTemplate template = this.TradeItems.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber);
            if (template == null) return;

            //Calculate the amout of items
            int amountToBuy = number;
            if (template.PackSize > 0)
                amountToBuy *= template.PackSize;

            if (amountToBuy <= 0) return;

            //Calculate the value of items
            long totalValue = number * template.Price;

            GameInventoryItem item = GameInventoryItem.Create(template);

            lock (player.Inventory.Lock)
            {
                if (player.GetCurrentMoney() < totalValue)
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.YouNeed", Money.GetString(totalValue)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, template, amountToBuy);

                TeleportMerchantTradeItems teleportTradeItems = m_tradeItems as TeleportMerchantTradeItems;
                if (teleportTradeItems == null)
                {
                    player.Out.SendMessage($"Internal server error", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                    return;
                }
                var mob = teleportTradeItems.GetMob(item.Name.Replace("Teleport to ", ""));
                if (mob == null)
                {
                    player.Out.SendMessage($"Internal server error finding destination", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                    return;
                }
                SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells);
                List<Spell> spellList = SkillBase.GetSpellList(GlobalSpellsLines.Mob_Spells);
                Spell spell = SkillBase.GetSpellByID(5999); // UniPortal spell.

                DbTeleport tempDestination = new DbTeleport()
                {
                    Heading = mob.Heading,
                    X = mob.X,
                    Y = mob.Y,
                    Z = mob.Z,
                    RegionID = mob.Region,
                    Realm = (int)player.Realm
                };
                if (spell != null)
                {
                    UniPortal portalHandler = new UniPortal(this, spell, spellLine, tempDestination);
                    if (!portalHandler.CheckBeginCast(player) || !portalHandler.StartSpell(player))
                        return;
                }
                else
                {
                    player.Out.SendMessage($"Internal server error finding teleport spell", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                    return;
                }


                //Generate the buy message
                string message;
                if (amountToBuy > 1)
                    message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.BoughtPieces", amountToBuy, template.GetName(1, false), Money.GetString(totalValue));
                else
                    message = LanguageMgr.GetTranslation(player.Client.Account.Language, "GameMerchant.OnPlayerBuy.Bought", template.GetName(1, false), Money.GetString(totalValue));


                // Check if player has enough money and subtract the money
                if (!player.RemoveMoney(totalValue, message, eChatType.CT_Merchant, eChatLoc.CL_SystemWindow))
                {
                    throw new Exception("Money amount changed while adding items.");
                }


                InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, totalValue);


            }
           

            if (item.Name.ToUpper().Contains("TICKET TO") || item.Description.ToUpper() == "TICKET")
            {
                // Give the ticket to the merchant
                DbInventoryItem ticket = player.Inventory.GetFirstItemByName(item.Name, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) as DbInventoryItem;
                if (ticket != null)
                    ReceiveItem(player, ticket);
            }
        } 

    }

    public class TeleportMerchantTradeItems : MerchantTradeItems
    {
        Dictionary<int, MerchantRow> cachedPageData = null;
        Dictionary<string, DbMob> cachedMobData = null;
        public TeleportMerchantTradeItems(string itemsListId) : base(itemsListId)
        {
        }

        public override Dictionary<int, MerchantRow> GetItemsInPage(int page)
        {
            if (cachedPageData != null) return cachedPageData;

            Console.WriteLine($"CAlculating itemsinpage");
            Dictionary<int, MerchantRow> itemsInPage = new Dictionary<int, MerchantRow>(MAX_ITEM_IN_TRADEWINDOWS);
            cachedMobData = new Dictionary<string, DbMob>();
            List<DbMob> teleportPoints = GameServer.Database.SelectObjects<DbMob>(DB.Column("ClassType").IsEqualTo("DOL.GS.TeleportPoint")).ToList();
            int index = 0;
            Console.WriteLine($"teleportPoints {teleportPoints.Count}");
            foreach (DbMob mob in teleportPoints)
            {
                if (string.IsNullOrEmpty(mob.Guild)) continue;

                List<string> validLists = new List<string>();
                if (mob.Guild.Contains(";"))
                {
                    validLists = mob.Guild.Split(";").ToList();
                } else
                {
                    validLists.Add(mob.Guild);
                }

                if (!validLists.Contains(this.m_itemsListID))
                {
                    Console.WriteLine($"validLists does not contain {this.m_itemsListID}");
                    continue;
                }
                DbItemTemplate teleportTicket = GameServer.Database.FindObjectByKey<DbItemTemplate>($"teleport_ticket_{mob.Name}");
                if (teleportTicket == null)
                {
                    teleportTicket = new DbItemTemplate();
                    teleportTicket.Price = 2500;
                    teleportTicket.Model = 499;
                    teleportTicket.Id_nb = $"teleport_ticket_{mob.Name}";
                    teleportTicket.Name = $"Teleport to {mob.Name}";
                    teleportTicket.AllowAdd = true;
                    GameServer.Database.AddObject(teleportTicket);
                }
                else
                {
                    teleportTicket.Name = $"Teleport to {mob.Name}";
                    GameServer.Database.SaveObject(teleportTicket);
                }
                if (!cachedMobData.ContainsKey(mob.Name))
                {
                    cachedMobData.Add(mob.Name, mob);
                }
                Console.WriteLine($"added {mob.Name}");
                itemsInPage.Add(index, new MerchantRow()
                {
                     DbItemTemplate = teleportTicket,
                     DbMerchantItem = new DbMerchantItem()
                     {
                         SlotPosition = index
                     }
                });
                index += 1;
            }


            cachedPageData = itemsInPage;
            return itemsInPage;
        }
        public DbMob GetMob(string name)
        {
            if (!cachedMobData.ContainsKey(name)) return null;
            return cachedMobData[name];
        }
        public override DbItemTemplate GetItem(int page, eMerchantWindowSlot slot)
        {
            slot = GetValidSlot(page, slot);
            if (slot == eMerchantWindowSlot.Invalid) return null;
            if (cachedPageData == null)
            {
                Console.WriteLine($"nothing cached");
                return null;
            }
            int sll = (int)slot + (page * MAX_ITEM_IN_TRADEWINDOWS);
            return cachedPageData[(int)slot + (page * MAX_ITEM_IN_TRADEWINDOWS)].DbItemTemplate as DbItemTemplate;
        }

        public void Refresh()
        {
            cachedPageData = null;
            cachedMobData = null;
        }

    }
}
