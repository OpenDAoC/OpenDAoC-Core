using System;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.Events;
using DOL.AI.Brain;



namespace DOL.GS.Scripts
{
    internal static class OFMerchantInteractionText
    {
        public const string Value = "These medallions bear the old frontier wards, friend. Purchase one and its magic will speed your journey to the battle lines where your realm has need of you most.";
    }

    public class OFMerchant : GameDiamondSealsMerchant
    {
        #region Constructor

        public OFMerchant()
            : base()
        {
            SetOwnBrain(new BlankBrain());
        }

        #endregion Constructor

        #region AddToWorld

        public override bool AddToWorld()
        {
            GuildName = "Medallion Merchant";
            Level = 75;
            Flags |= eFlags.PEACE;

            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Sall Fadri";
                    Model = 61;
                    TradeItems = new MerchantTradeItems("OFMerchant_Alb");
                    break;
                case eRealm.Midgard:
                    Name = "Gwulla";
                    Model = 215;
                    TradeItems = new MerchantTradeItems("OFMerchant_Mid");
                    break;
                case eRealm.Hibernia:
                    Name = "Araisa";
                    Model = 342;
                    TradeItems = new MerchantTradeItems("OFMerchant_Hib");
                    break;
                default:
                    break;
            }
         
            MaxSpeedBase = 0;


            return base.AddToWorld();
        }

        #endregion AddToWorld

        #region OnPlayerBuy

        public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
        {
            bool inBuybackMode = player.TempProperties.GetProperty<string>(BUYBACK_MODE_PROPERTY, "") == InternalID;

            int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            DbItemTemplate template = !inBuybackMode ? TradeItems?.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber) : null;

            base.OnPlayerBuy(player, item_slot, number);

            if (template == null || template.Item_Type != (int)eInventorySlot.Mythical)
                return;

            DbInventoryItem boughtItem = null;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item.Id_nb == template.Id_nb)
                {
                    boughtItem = item;
                    break;
                }
            }

            if (boughtItem != null)
                player.Inventory.MoveItem((eInventorySlot)boughtItem.SlotPosition, eInventorySlot.Mythical, 1);
        }

        protected override void SendInteractMessage(GamePlayer player)
        {
            player.Out.SendMessage(OFMerchantInteractionText.Value, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
        }

        #endregion OnPlayerBuy

    }
    
    public class OFMerchantHome : GameMerchant
    {
        #region Constructor

        public OFMerchantHome()
            : base()
        {
            SetOwnBrain(new BlankBrain());
        }

        #endregion Constructor

        #region AddToWorld

        public override bool AddToWorld()
        {

            GuildName = "Medallion Merchant";
            Level = 75;
            Flags |= eFlags.PEACE;

            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Sall Fadri";
                    Model = 61;
                    if(CurrentRegionID == 241)
                        TradeItems = new MerchantTradeItems("OFMerchant_Alb_HomeHib");
                    else if(CurrentRegionID == 240)
                        TradeItems = new MerchantTradeItems("OFMerchant_Alb_HomeMid");
                    else 
                        TradeItems = new MerchantTradeItems("OFMerchant_Alb_Home");
                    break;
                case eRealm.Midgard:
                    Name = "Gwulla";
                    Model = 215;
                    if(CurrentRegionID == 241)
                        TradeItems = new MerchantTradeItems("OFMerchant_Mid_HomeHib");
                    else if(CurrentRegionID == 239)
                        TradeItems = new MerchantTradeItems("OFMerchant_Mid_HomeAlb");
                    else 
                        TradeItems = new MerchantTradeItems("OFMerchant_Mid_Home");
                    break;
                case eRealm.Hibernia:
                    Name = "Araisa";
                    Model = 342;
                    if(CurrentRegionID == 240)
                        TradeItems = new MerchantTradeItems("OFMerchant_Hib_HomeMid");
                    else if(CurrentRegionID == 239)
                        TradeItems = new MerchantTradeItems("OFMerchant_Hib_HomeAlb");
                    else 
                        TradeItems = new MerchantTradeItems("OFMerchant_Hib_Home");
                    break;
            }
         
            MaxSpeedBase = 0;
            return base.AddToWorld();
        }

        #endregion AddToWorld

        #region OnPlayerBuy

        public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
        {
            bool inBuybackMode = player.TempProperties.GetProperty<string>(BUYBACK_MODE_PROPERTY, "") == InternalID;

            int pagenumber = item_slot / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            int slotnumber = item_slot % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            DbItemTemplate template = !inBuybackMode ? TradeItems?.GetItem(pagenumber, (eMerchantWindowSlot)slotnumber) : null;

            base.OnPlayerBuy(player, item_slot, number);

            if (template == null || template.Item_Type != (int)eInventorySlot.Mythical)
                return;

            DbInventoryItem boughtItem = null;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item.Id_nb == template.Id_nb)
                {
                    boughtItem = item;
                    break;
                }
            }

            if (boughtItem != null)
                player.Inventory.MoveItem((eInventorySlot)boughtItem.SlotPosition, eInventorySlot.Mythical, 1);
        }

        #endregion OnPlayerBuy

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            player.TempProperties.RemoveProperty(BUYBACK_MODE_PROPERTY);
            player.Out.SendMessage(OFMerchantInteractionText.Value, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            player.Out.SendMerchantWindow(TradeItems, eMerchantWindowType.Normal);
            return true;
        }
    }  
 }
