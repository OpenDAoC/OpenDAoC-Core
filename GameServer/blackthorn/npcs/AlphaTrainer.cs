using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace Blackthorn.GS
{ 
    public class AlphaTrainer : GameTrainer
    {
        /// <summary>
        /// Constructs a new GameTrainer
        /// </summary>
        public AlphaTrainer()
        {
        }
        /// <summary>
        /// Constructs a new GameTrainer that will also train Champion levels
        /// </summary>
        public AlphaTrainer(eChampionTrainerType championTrainerType)
        {
            m_championTrainerType = championTrainerType;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player) || !BlackthornUtils.IsTest)
            {
                return false;
            }

            if (player.Level != 50)
            {
                SayTo(player, "Do you with to proceed to [level 50]?");
            }

            return true;
        }

        /// <summary>
        /// If "level 50" received, push to level 50
        /// </summary>
        /// <param name="source">The source which sent this whisper</param>
        /// <param name="text">The text he sent</param>
        /// <returns></returns>
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
            {
                return false;
            }

            if (source is not BTPlayer player || player.Level == 50)
            {
                return false;
            }

            if (!text.Equals("level 50"))
            {
                return false;
            }

            player.Out.SendCustomDialog("WARNING: You won't be able to undo i50!", OnInstantLevel50Response);

            return true;
        }

        /// <summary>
        /// Check if the player chose to level to 50
        /// </summary>
        /// <param name="player">The player object</param>
        /// <param name="response">The reponse chosen from the player</param>
        private void OnInstantLevel50Response(GamePlayer player, byte response)
        {
            if (response == 0x00)
            {
                return;
            }

            //clear all items in inventory/equipped to remove starter items.. uhh
            foreach (var item in player.Inventory.EquippedItems)
            {
                player.Inventory.RemoveItem(item);
            }
            foreach (var item in player.Inventory.AllItems)
            {
                if (item.Name.Contains("Personal")) continue;
                player.Inventory.RemoveItem(item);
            }

            player.Level = 50;
            player.CraftingPrimarySkill = eCraftingSkill.WeaponCrafting;
            player.GainRealmPoints(514000 - player.RealmPoints, false);
            player.GainBountyPoints(10000, false);
            player.AddMoney(EMoneySource.Unknown, Money.GetMoney(0, 10, 0, 0, 0));
            foreach (var ee in Enum.GetValues(typeof(eCraftingSkill)).Cast<eCraftingSkill>())
            {
                if (player.GetCraftingSkillValue(ee) < 1500)
                {
                    player.GainCraftingSkill(ee, 1500 - player.GetCraftingSkillValue(ee));
                }
            }

            List<eInventorySlot> bodySlots = new List<eInventorySlot>();
            bodySlots.Add(eInventorySlot.ArmsArmor);
            bodySlots.Add(eInventorySlot.FeetArmor);
            bodySlots.Add(eInventorySlot.HandsArmor);
            bodySlots.Add(eInventorySlot.HeadArmor);
            bodySlots.Add(eInventorySlot.LegsArmor);
            bodySlots.Add(eInventorySlot.TorsoArmor);

            eRealm realm = player.Realm;
            eCharacterClass charclass = (eCharacterClass)player.CharacterClass.ID;
            eObjectType armorType = LootGeneratorUniqueItem.GetArmorType(realm, charclass, (byte)(player.Level));
            List<DbInventoryItem> newItems = new List<DbInventoryItem>();
            foreach (eInventorySlot islot in bodySlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, player.Level, armorType, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                item.Quality = 100;
                item.ProcSpellID = 31100;
                //item.CapUtility(81);
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (player.Inventory.GetItem(islot) == null)
                {
                    player.Inventory.AddItem(islot, invitem);
                }
                else
                {   
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
                //player.Out.SendMessage("Generated: " + item.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            List<eInventorySlot> jewelSlots = new List<eInventorySlot>();
            jewelSlots.Add(eInventorySlot.Neck);
            jewelSlots.Add(eInventorySlot.Cloak);

            foreach (eInventorySlot islot in jewelSlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, player.Level, eObjectType.Magical, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                item.Quality = 100;
                //item.CapUtility(81);
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (player.Inventory.GetItem(islot) == null)
                {
                    player.Inventory.AddItem(islot, invitem);
                }
                else
                {
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
                //player.Out.SendMessage("Generated: " + item.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            List<eObjectType> weapons = LootGeneratorUniqueItem.GenerateWeaponsForClass(charclass, player);

            player.Health = player.MaxHealth;
            player.Endurance = player.Endurance;
            player.Mana = player.MaxMana;

            player.Out.SendUpdatePlayer();
            player.Out.SendUpdatePoints();
            player.Out.SendCharStatsUpdate();
            player.Out.SendUpdateCraftingSkills();
            player.Out.SendInventoryItemsUpdate(newItems);
            player.BroadcastLivingEquipmentUpdate();
            player.UpdatePlayerStatus();
            player.SaveIntoDatabase();

            player.Out.SendMessage($"You have been equipped with a starter suit of armor and given weapons!", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        #region GetExamineMessages
        /// <summary>
        /// Adds messages to ArrayList which are sent when object is targeted
        /// </summary>
        /// <param name="player">GamePlayer that is examining this object</param>
        /// <returns>list with string messages</returns>
        public override IList GetExamineMessages(GamePlayer player)
        {
            string TrainerClassName = string.Empty;
            switch (player.Client.Account.Language)
            {
                case "DE":
                    {
                        var translation = (DbLanguageGameNpc)LanguageMgr.GetTranslation(player.Client.Account.Language, this);

                        if (translation != null)
                        {
                            int index = -1;
                            if (translation.GuildName.Length > 0)
                                index = translation.GuildName.IndexOf("-Ausbilder");
                            if (index >= 0)
                                TrainerClassName = translation.GuildName.Substring(0, index);
                        }
                        else
                        {
                            TrainerClassName = GuildName;
                        }
                    }
                    break;
                default:
                    {
                        int index = -1;
                        if (GuildName.Length > 0)
                            index = GuildName.IndexOf(" Trainer");
                        if (index >= 0)
                            TrainerClassName = GuildName.Substring(0, index);
                    }
                    break;
            }

            IList list = new ArrayList();
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.YouTarget",
                                                GetName(0, false, player.Client.Account.Language, this)));
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.YouExamine",
                                                GetName(0, false, player.Client.Account.Language, this), GetPronoun(0, true, player.Client.Account.Language),
                                                GetAggroLevelString(player, false), TrainerClassName));
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.RightClick"));
            return list;
        }
        #endregion

        /// <summary>
        /// For Recieving Respec Stones.
        /// </summary>
        /// <param name="source"></param>
        /// <param name="item"></param>
        /// <returns></returns>
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source == null || item == null) return false;

            GamePlayer player = source as GamePlayer;
            if (player != null)
            {
                switch (item.Id_nb)
                {
                    case "respec_single":
                        {
                            player.Inventory.RemoveCountFromStack(item, 1);
                            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template);
                            player.RespecAmountSingleSkill++;
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecSingle"), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            return true;
                        }
                    case "respec_full":
                        {
                            player.Inventory.RemoveCountFromStack(item, 1);
                            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template);
                            player.RespecAmountAllSkill++;
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecFull", item.Name), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            return true;
                        }
                    case "respec_realm":
                        {
                            player.Inventory.RemoveCountFromStack(item, 1);
                            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template);
                            player.RespecAmountRealmSkill++;
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.ReceiveItem.RespecRealm"), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            return true;
                        }
                }
            }
            return base.ReceiveItem(source, item);
        }

        /// <summary>
        /// Offer training to the player.
        /// </summary>
        /// <param name="player"></param>
        protected override void OfferTraining(GamePlayer player)
        {
            // Left this here if messaging is ever requested

            //SayTo(player, eChatLoc.CL_ChatWindow, LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.Train.WouldYouLikeTo"));
        }

        /// <summary>
        /// No trainer for disabled classes
        /// </summary>
        /// <returns></returns>
        public override bool AddToWorld()
        {
            // This may need to be checked for accuracy before pushing to the live server
            // Wasn't 100% about this due to differences in DB

            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Albion Trainer";
                    Model = 39;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1290);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 713);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 715);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 714);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 716);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 717);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4105);
                    break;

                case eRealm.Midgard:
                    Name = "Midgard Trainer";
                    Model = 153;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1291);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 698);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 700);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 699);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 701);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 702);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4107);
                    break;

                case eRealm.Hibernia:
                    Name = "Hibernia Trainer";
                    Model = 302;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1292);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 739);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 741);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 740);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 742);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 743);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4109);
                    break;
            }

            Inventory = template.CloseTemplate();
            Flags |= eFlags.PEACE;
            GuildName = "Blackthorn Alpha";
            Level = 75;

            return base.AddToWorld();
        }

        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
	    {
		    return eQuestIndicator.Available;
	    }
    }

}
