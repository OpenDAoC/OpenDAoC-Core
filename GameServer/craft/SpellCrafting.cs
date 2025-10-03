using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    public class SpellCrafting : AdvancedCraftingSkill
	{
        protected override String Profession
        {
            get
            {
                return "CraftersProfession.Spellcrafter";
            }
        }

        private static readonly int[,] itemMaxBonusLevel =  // taken from mythic Spellcraft calculator
		{
			{0,1,1,1,1,1,1},
			{1,1,1,1,1,2,2},
			{1,1,1,2,2,2,2},
			{1,1,2,2,2,3,3},
			{1,2,2,2,3,3,4},
			{1,2,2,3,3,4,4},
			{2,2,3,3,4,4,5},
			{2,3,3,4,4,5,5},
			{2,3,3,4,5,5,6},
			{2,3,4,4,5,6,7},
			{2,3,4,5,6,6,7},
			{3,4,4,5,6,7,8},
			{3,4,5,6,6,7,9},
			{3,4,5,6,7,8,9},
			{3,4,5,6,7,8,10},
			{3,5,6,7,8,9,10},
			{4,5,6,7,8,10,11},
			{4,5,6,8,9,10,12},
			{4,6,7,8,9,11,12},
			{4,6,7,8,10,11,13},
			{4,6,7,9,10,12,13},
			{5,6,8,9,11,12,14},
			{5,7,8,10,11,13,15},
			{5,7,9,10,12,13,15},
			{5,7,9,10,12,14,16},
			{5,8,9,11,12,14,16},
			{6,8,10,11,13,15,17},
			{6,8,10,12,13,15,18},
			{6,8,10,12,14,16,18},
			{6,9,11,12,14,16,19},
			{6,9,11,13,15,17,20},
			{7,9,11,13,15,17,20},
			{7,10,12,14,16,18,21},
			{7,10,12,14,16,19,21},
			{7,10,12,14,17,19,22},
			{7,10,13,15,17,20,23},
			{8,11,13,15,17,20,23},
			{8,11,13,16,18,21,24},
			{8,11,14,16,18,21,24},
			{8,11,14,16,19,22,25},
			{8,12,14,17,19,22,26},
			{9,12,15,17,20,23,26},
			{9,12,15,18,20,23,27},
			{9,13,15,18,21,24,27},
			{9,13,16,18,21,24,28},
			{9,13,16,19,22,25,29},
			{10,13,16,19,22,25,29},
			{10,14,17,20,23,26,30},
			{10,14,17,20,23,27,31},
			{10,14,17,20,23,27,31},
			{10,15,18,21,24,28,32},
		};

        private static readonly int[] OCStartPercentages = { 0, 10, 20, 30, 50, 70 };
        private static readonly int[] ItemQualOCModifiers = { 0, 0, 6, 8, 10, 18, 26 };

		public SpellCrafting()
		{
			Icon = 0x0D;
			Name = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, 
				"Crafting.Name.Evocation");
			eSkill = eCraftingSkill.SpellCrafting;
		}

		#region Classic craft functions
				public override void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			if (Util.Chance(CalculateChanceToGainPoint(player, recipe.Level)))
			{
				player.GainCraftingSkill(eCraftingSkill.SpellCrafting, 1);
				
				// Check for extra craft points spell and grant bonus
				CheckForExtraCraftPointsSpell(player, eCraftingSkill.SpellCrafting);

				if (player.GetCraftingSkillValue(eCraftingSkill.GemCutting) < subSkillCap)
					player.GainCraftingSkill(eCraftingSkill.GemCutting, 1);

				player.Out.SendUpdateCraftingSkills();
			}
		}

		#endregion


		public override bool IsEnhancement(GamePlayer player, DbInventoryItem item)
		{
            for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
            {
                DbInventoryItem currentItem = (DbInventoryItem)player.TradeWindow.TradeItems[i];

                if (currentItem.Object_Type == (int)eObjectType.SpellcraftGem)
                {
					return false;
                }
            }
			return true;
        }

        public override bool HasItemCraftSkillCheck
        {
            get
            {
                // SpellCrafting can enhance any item as secondary enhancement
                return false;
            }
        }
		#region Requirement check

		/// <summary>
		/// This function is called when player accept the combine
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		public override bool IsAllowedToCombine(GamePlayer player, DbInventoryItem item)
		{
			// if none of the items are spellcraft gems, it's enhancement, return true
			if (IsEnhancement(player, item))
                return true;

			// If the item has gained levels from enhancement, no spellcrafting allowed.
            if (item.ItemData?.ItemLevelPreEnhancement > 0 && item.ItemData?.ItemLevelPreEnhancement < item.Level)
            {
                player.Out.SendMessage("You cannot spellcraft an item that has gained levels from Enhancement.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

			if (!base.IsAllowedToCombine(player, item)) 
                return false;

			if (((DbInventoryItem)player.TradeWindow.TradeItems[0]).Model == 525) // first ingredient to combine is Dust => echantement
			{
				if (item.Level < 15)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
						"SpellCrafting.IsAllowedToCombine.NoEnchanted"), eChatType.CT_System, 
						eChatLoc.CL_SystemWindow);

					return false;
				}

				lock (player.TradeWindow.Lock)
				{
					foreach (DbInventoryItem materialToCombine in player.TradeWindow.TradeItems)
					{
						if (materialToCombine.Model != 525)
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
								"SpellCrafting.IsAllowedToCombine.FalseMaterial", 
								materialToCombine.Name), 
								eChatType.CT_System, eChatLoc.CL_SystemWindow);

							return false;
						}
					}
				}
			}
			else
			{
				ArrayList bonusToApply = new ArrayList(4);
				if (item.Bonus1Type != 0)
				{
					bonusToApply.Add(item.Bonus1Type);
					if (item.Bonus2Type != 0)
					{
						bonusToApply.Add(item.Bonus2Type);
						if (item.Bonus3Type != 0)
						{
							bonusToApply.Add(item.Bonus3Type);
							if (item.Bonus4Type != 0)
							{
								player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.AlreadyImbued", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
								return false;
							}
						}
					}
				}

				lock (player.TradeWindow.Lock)
				{
					for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
					{
						DbInventoryItem currentItem = (DbInventoryItem)player.TradeWindow.TradeItems[i];

						if (currentItem.Object_Type != (int)eObjectType.SpellcraftGem)
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.FalseItem"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
							continue;
							//return false;
						}

						if (bonusToApply.Contains(currentItem.Bonus1Type))
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.NoSameBonus"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}

						if (bonusToApply.Count > 4)
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.DifferentTypes", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}

						bonusToApply.Add(currentItem.Bonus1Type);
					}
				}

				int bonusLevel = GetTotalImbuePoints(player, item);
				if (bonusLevel > player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting) / 20)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.NotEnoughSkill"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}

				if (bonusLevel - GetItemMaxImbuePoints(item) > 6)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.NoMoreLevels", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}
			}

			return true;
		}

		#endregion

		#region Apply magical effect

		/// <summary>
		/// Apply all needed magical bonus to the item
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		protected override void ApplyMagicalEffect(GamePlayer player, DbInventoryItem item)
		{
			if (item == null) return; // be sure at least one item in each side

			if (player.TradeWindow.TradeItems.Count > 0 && ((DbInventoryItem)player.TradeWindow.TradeItems[0]).Model == 525) // Echant item
			{
				ApplyMagicalDusts(player, item);
			}
			else if (player.TradeWindow.TradeItems.Count > 0 && ((DbInventoryItem)player.TradeWindow.TradeItems[0]).Object_Type == (int)eObjectType.SpellcraftGem) // Spellcraft item
			{
				//make sure to keep this, or you'll be able to add SC gems to non crafted items :c
                if (!item.IsCrafted)
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.CraftedItems"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                ApplySpellcraftGems(player, item);
			} else
            {

               
            }
			/*
			if (item.Template is DbItemUnique)
			{
				GameInventoryObjectExtensions.SaveItem(item);
				GameServer.Database.SaveObject(item.Template as DbItemUnique);
			}
			else
			{
				ChatUtil.SendErrorMessage(player, "Spellcrafting error: Item was not an ItemUnique, crafting changes not saved to DB!");
				log.ErrorFormat("Spellcrafting error: Item {0} was not an ItemUnique for player {1}, crafting changes not saved to DB!", item.Id_nb, player.Name);
			}*/
		}

		/// <summary>
		/// Apply all magical dust
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		private void ApplyMagicalDusts(GamePlayer player, DbInventoryItem item)
		{
			int spellCrafterLevel = player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting);

			int bonusCap;
			if (spellCrafterLevel < 300 || item.Level < 15) bonusCap = 0;
			else if (spellCrafterLevel < 400 || item.Level < 20) bonusCap = 5;
			else if (spellCrafterLevel < 500 || item.Level < 25) bonusCap = 10;
			else if (spellCrafterLevel < 600 || item.Level < 30) bonusCap = 15;
			else if (spellCrafterLevel < 700 || item.Level < 35) bonusCap = 20;
			else if (spellCrafterLevel < 800 || item.Level < 40) bonusCap = 25;
			else if (spellCrafterLevel < 900 || item.Level < 45) bonusCap = 30;
			else bonusCap = 35;

			player.Inventory.BeginChanges();

			int bonusMod = item.Bonus;
			lock (player.TradeWindow.Lock)
			{
				foreach (DbInventoryItem gemme in player.TradeWindow.TradeItems)
				{
					switch (gemme.Name)
					{
						case "coppery imbued dust": bonusMod += 2; break;
						case "coppery enchanted dust": bonusMod += 4; break;
						case "coppery glowing dust": bonusMod += 6; break;
						case "coppery ensorcelled dust": bonusMod += 8; break;

						case "silvery imbued dust": bonusMod += 10; break;
						case "silvery enchanted dust": bonusMod += 12; break;
						case "silvery glowing dust": bonusMod += 14; break;
						case "silvery ensorcelled dust": bonusMod += 16; break;

						case "golden imbued dust": bonusMod += 18; break;
						case "golden enchanted dust": bonusMod += 20; break;
						case "golden glowing dust": bonusMod += 22; break;
						case "golden ensorcelled dust": bonusMod += 24; break;

						case "mithril imbued dust": bonusMod += 26; break;
						case "mithril enchanted dust": bonusMod += 28; break;
						case "mithril glowing dust": bonusMod += 30; break;
						case "mithril ensorcelled dust": bonusMod += 32; break;

						case "platinum imbued dust": bonusMod += 34; break;
						case "platinum enchanted dust": bonusMod += 36; break;
						case "platinum glowing dust": bonusMod += 38; break;
						case "platinum ensorcelled dust": bonusMod += 40; break;

					}
					player.Inventory.RemoveCountFromStack(gemme, 1);
					InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, gemme.Template);
				}
			}

			item.Bonus = Math.Min(bonusMod, bonusCap);

			player.Inventory.CommitChanges();
		}

		/// <summary>
		/// Apply all spellcraft gems bonus
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		private void ApplySpellcraftGems(GamePlayer player, DbInventoryItem item)
		{
			int maxBonusLevel = GetItemMaxImbuePoints(item);
			int bonusLevel = GetTotalImbuePoints(player, item);

			int sucessChances = 100;
			if (bonusLevel > maxBonusLevel) sucessChances = CalculateChanceToOverchargeItem(player, item, maxBonusLevel, bonusLevel);
			int destroyChance = 100 - CalculateChanceToPreserveItem(player, item, maxBonusLevel, bonusLevel);


			GamePlayer tradePartner = player.TradeWindow.Partner;

			if (Util.Chance(sucessChances))
			{
				lock (player.TradeWindow.Lock)
				{
					player.Inventory.BeginChanges();
					foreach (DbInventoryItem gem in player.TradeWindow.TradeItems.ToList())
					{
						if (item.Bonus1Type == 0)
						{
							item.Bonus1Type = gem.Bonus1Type;
							item.Bonus1 = gem.Bonus1;
						}
						else if (item.Bonus2Type == 0)
						{
							item.Bonus2Type = gem.Bonus1Type;
							item.Bonus2 = gem.Bonus1;
						}
						else if (item.Bonus3Type == 0)
						{
							item.Bonus3Type = gem.Bonus1Type;
							item.Bonus3 = gem.Bonus1;
						}
						else if (item.Bonus4Type == 0)
						{
							item.Bonus4Type = gem.Bonus1Type;
							item.Bonus4 = gem.Bonus1;
						}
						player.Inventory.RemoveCountFromStack(gem, 1);
						InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, gem.Template);
					}
					player.Inventory.CommitChanges();
				}

				if (tradePartner != null)
				{
					tradePartner.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.ImbuedItem", player.Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.ImbuedItem", player.Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}
			else if (Util.Chance(destroyChance))
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.PowerExplodes"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

				lock (player.TradeWindow.Lock)
				{
					player.Inventory.BeginChanges();
                    // Luhz Crafting Update:
                    // The base item is no longer lost when spellcrafting explodes - only gems are destroyed.
                    foreach (DbInventoryItem gem in player.TradeWindow.TradeItems.ToList())
                    {
                        if (gem.Object_Type == (int)eObjectType.SpellcraftGem)
						{
                            player.Inventory.RemoveCountFromStack(gem, 1);
							InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, gem.Template);
						}
                    }
                    player.Inventory.CommitChanges();
				}

				player.Emote(eEmote.SpellGoBoom);
				player.Health = 0;
				player.Die(player); // On official you take damages
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

				if (tradePartner != null)
				{
					if (Util.Chance(40))
					{
						tradePartner.Emote(eEmote.SpellGoBoom);
						tradePartner.Health = 0;
						tradePartner.Die(player);
					}
					tradePartner.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
			}
			else
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				if (tradePartner != null)
				{
					tradePartner.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
			}
		}

		#endregion

		# region Show informations to player

		public virtual void ShowSpellCraftingInfo(GamePlayer player, DbInventoryItem item)
		{
			// 525 == dust.
			if ((player.TradeWindow.TradeItems[0] as DbInventoryItem).Model == 525)
				return;

			// [BT] Stuff.
            List<DbInventoryItem> tradeItems = new List<DbInventoryItem>();
            foreach (DbInventoryItem tradeItem in player.TradeWindow.TradeItems.ToList())
            {
				if (tradeItem.Object_Type != (int)eObjectType.SpellcraftGem)
					return;
            }

            ArrayList spellCraftingInfo = new ArrayList(10);

			int totalItemCharges = GetItemMaxImbuePoints(item);
			int totalGemCharges = GetTotalImbuePoints(player, item);
			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.TotalImbue", item.Name, totalItemCharges));
			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.CurrentBonus", item.Name));

			if (item.Bonus1Type != 0)
			{
				spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus1Type)}: {item.Bonus1} {(item.Bonus1Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : " pts")}");

				if (item.Bonus2Type != 0)
				{
					spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus2Type)}: {item.Bonus2} {(item.Bonus2Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : "pts")}");

					if (item.Bonus3Type != 0)
					{
						spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus3Type)}: {item.Bonus3} {(item.Bonus3Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : "pts")}");

						if (item.Bonus4Type != 0)
							spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus4Type)}: {item.Bonus4} {(item.Bonus4Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : "pts")}");
					}
				}
			}

			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.GemBonuses"));

			lock (player.TradeWindow.Lock)
			{
				for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
				{
					DbInventoryItem currentGem = player.TradeWindow.TradeItems[i] as DbInventoryItem;
					spellCraftingInfo.Add($"* {currentGem.Name} - {SkillBase.GetPropertyName((eProperty) currentGem.Bonus1Type)}: ({GetGemImbuePoints(currentGem.Bonus1Type, currentGem.Bonus1)}) {currentGem.Bonus1} {(currentGem.Bonus1Type >= (int) eProperty.Resist_First && currentGem.Bonus1Type <= (int) eProperty.Resist_Last ? "%" : "pts")}");
				}
			}

			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.ImbueCapacity", totalGemCharges, totalItemCharges));

			if (totalGemCharges > totalItemCharges)
			{
				int maxBonusLevel = GetItemMaxImbuePoints(item);
				int bonusLevel = GetTotalImbuePoints(player, item);
				spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.Penalty", GetOverchargePenality(totalItemCharges, totalGemCharges)));
				spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.Success", CalculateChanceToOverchargeItem(player, item, maxBonusLevel, bonusLevel)));
				spellCraftingInfo.Add($"max bonus level: {maxBonusLevel}, BonusLevel: {bonusLevel}, item quality: {item.Quality}%, total imbue points: {totalGemCharges}, max item imbue points: {totalItemCharges} ");


			}


            GamePlayer partner = player.TradeWindow.Partner;

			foreach (string line in spellCraftingInfo)
			{
				player.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				partner?.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			if (totalGemCharges > totalItemCharges)
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.Modified"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		# endregion

		#region Calcul functions

		/// <summary>
        /// Get the sucess chance to overcharge the item
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <param name="maxBonusLevel"></param>
		/// <param name="bonusLevel"></param>
		/// <returns></returns>
		protected int CalculateChanceToOverchargeItem(GamePlayer player, DbInventoryItem item, int maxBonusLevel, int bonusLevel)
		{
            // Luhz Crafting Update:
            // Overcharge success rate is now dependent only on item quality, points overcharged, and spellcrafter skill.
            // This formula is taken from Kort's Spellcrafting Calculator, which appears to be correct (for 1.87). Much Thanks!
            if(bonusLevel - maxBonusLevel > 5) return 0;
            if(bonusLevel - maxBonusLevel < 0) return 100;

            try {
            int success = 34 + ItemQualOCModifiers[item.Quality - 94];
            success -= OCStartPercentages[bonusLevel-maxBonusLevel];
            int skillbonus = (player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting) / 10);
            if (skillbonus > 100) 
                skillbonus = 100;
            success += skillbonus;
            int fudgefactor = (int)(100.0 * ((skillbonus / 100.0 - 1.0) * (OCStartPercentages[bonusLevel-maxBonusLevel] / 200.0)));
            success += fudgefactor;
            if (success > 100)
                success = 100;
            return success;
            }
            catch(Exception)
            {
                // Array access exception: someone is trying to imbue 100 < item.Quality < 94
                // Probably a GM or someone testing; I suppose we should just let them.
                return 100;
            }

            
		}

		/// <summary>
		/// Get the maximum bonus level the item can hold
		/// </summary>
		/// <param name="item"></param>
		/// <returns></returns>
		protected int GetItemMaxImbuePoints(DbInventoryItem item)
		{
			//if (item.Level > 51) return 32;
			if (item.Level < 1) return 0;
            // Luhz Crafting Update:
            // All items have MP level imbue points
            //return itemMaxBonusLevel[item.Level - 1, 100 - 94];
            
            if (item.Quality == 100)
	            return (int)Math.Round(0.625 * item.Level);
            if (item.Quality == 99)
	            return (int)Math.Round(0.55 * item.Level);
            if (item.Quality == 98)
	            return (int)Math.Round(0.475 * item.Level);
            if (item.Quality == 97)
	            return (int)Math.Round(0.42 * item.Level);
            if (item.Quality == 96)
	            return (int)Math.Round(0.353 * item.Level);
            if (item.Quality == 95)
	            return (int)Math.Round(0.295 * item.Level);
            
            return (int)Math.Round(0.2 * item.Level);
            
		}

		/// <summary>
		/// Get gems bonus level
		/// </summary>
		/// <param name="player">player spellcrafting</param>
		/// <param name="item">item to calculate imbues for</param>
		/// <returns></returns>
		protected int GetTotalImbuePoints(GamePlayer player, DbInventoryItem item)
		{
			int totalGemBonus = 0;
			int biggerGemCharge = 0;

			if (item.Bonus1Type != 0)
			{
				int currentBonusImbuePoint = GetGemImbuePoints(item.Bonus1Type, item.Bonus1);
				totalGemBonus += currentBonusImbuePoint;
				if (currentBonusImbuePoint > biggerGemCharge) biggerGemCharge = currentBonusImbuePoint;

				if (item.Bonus2Type != 0)
				{
					currentBonusImbuePoint = GetGemImbuePoints(item.Bonus2Type, item.Bonus2);
					totalGemBonus += currentBonusImbuePoint;
					if (currentBonusImbuePoint > biggerGemCharge) biggerGemCharge = currentBonusImbuePoint;

					if (item.Bonus3Type != 0)
					{
						currentBonusImbuePoint = GetGemImbuePoints(item.Bonus3Type, item.Bonus3);
						totalGemBonus += currentBonusImbuePoint;
						if (currentBonusImbuePoint > biggerGemCharge) biggerGemCharge = currentBonusImbuePoint;
					}
				}
			}

			lock (player.TradeWindow.Lock)
			{
				for (int i = 0; i < player.TradeWindow.TradeItems.Count; i++)
				{
					DbInventoryItem currentGem = (DbInventoryItem)player.TradeWindow.TradeItems[i];
					int currentGemCharge = GetGemImbuePoints(currentGem.Bonus1Type, currentGem.Bonus1);
					if (currentGemCharge > biggerGemCharge) biggerGemCharge = currentGemCharge;

					totalGemBonus += currentGemCharge;
				}
			}
			totalGemBonus += biggerGemCharge;
			totalGemBonus /= 2;

			return (int)Math.Floor((double)totalGemBonus);
		}

		/// <summary>
		/// Get how much the gem use like bonus point
		/// </summary>
		/// <param name="bonusType"></param>
		/// <param name="bonusValue"></param>
		/// <returns></returns>
		protected int GetGemImbuePoints(int bonusType, int bonusValue)
		{
			int gemBonus;
			if (bonusType <= (int)eProperty.Stat_Last) gemBonus = (int)(((bonusValue - 1) * 2 / 3) + 1); //stat
			else if (bonusType == (int)eProperty.MaxMana) gemBonus = (int)((bonusValue * 2) - 2); //mana
			else if (bonusType == (int)eProperty.MaxHealth) gemBonus = (int)(bonusValue / 4); //HP
			else if (bonusType <= (int)eProperty.Resist_Last) gemBonus = (int)((bonusValue * 2) - 2);//resist
			else if (bonusType <= (int)eProperty.Skill_Last) gemBonus = (int)((bonusValue - 1) * 5);//skill
			else gemBonus = 1;// focus
			if (gemBonus < 1) gemBonus = 1;

			return gemBonus;
		}

		/// <summary>
		/// Get the % overcharge penality
		/// </summary>
		/// <param name="maxBonusLevel"></param>
		/// <param name="bonusLevel"></param>
		/// <returns></returns>
		protected int GetOverchargePenality(int maxBonusLevel, int bonusLevel)
		{
			int diff = bonusLevel - maxBonusLevel;
			if (diff == 1) return -10;
			else if (diff == 2) return -20;
			else if (diff == 3) return -30;
			else if (diff == 4) return -50;
			else return -70;
		}

		/// <summary>
        /// Get the chance to preserve item while overcharging
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <param name="maxBonusLevel"></param>
		/// <param name="bonusLevel"></param>
		/// <returns></returns>
		protected int CalculateChanceToPreserveItem(GamePlayer player, DbInventoryItem item, int maxBonusLevel, int bonusLevel)
		{
			int baseChance = 0;

			double gemModifier = 0;
			lock (player.TradeWindow.Lock)
			{
				foreach (DbInventoryItem gem in player.TradeWindow.TradeItems)
					gemModifier += (gem.Quality - 92) * 1.8;
			}

			gemModifier = gemModifier * item.Quality / 100;

			int intSkill = player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting);
			int intSkillMod;
			if (intSkill < 50) { intSkillMod = -50; }
			else if (intSkill < 100) { intSkillMod = -45; }
			else if (intSkill < 150) { intSkillMod = -40; }
			else if (intSkill < 200) { intSkillMod = -35; }
			else if (intSkill < 250) { intSkillMod = -30; }
			else if (intSkill < 300) { intSkillMod = -25; }
			else if (intSkill < 350) { intSkillMod = -20; }
			else if (intSkill < 400) { intSkillMod = -15; }
			else if (intSkill < 450) { intSkillMod = -10; }
			else if (intSkill < 500) { intSkillMod = -5; }
			else if (intSkill < 550) { intSkillMod = 0; }
			else if (intSkill < 600) { intSkillMod = 5; }
			else if (intSkill < 650) { intSkillMod = 10; }
			else if (intSkill < 700) { intSkillMod = 15; }
			else if (intSkill < 750) { intSkillMod = 20; }
			else if (intSkill < 800) { intSkillMod = 25; }
			else if (intSkill < 850) { intSkillMod = 30; }
			else if (intSkill < 900) { intSkillMod = 35; }
			else if (intSkill < 950) { intSkillMod = 40; }
			else if (intSkill < 1000) { intSkillMod = 45; }
			else { intSkillMod = 50; }

			int finalChances = (int)(intSkillMod + gemModifier + baseChance);
			if (finalChances > 100) finalChances = 100;
			else if (finalChances < 0) finalChances = 0;

			return finalChances;
		}

		#endregion

		public static string SC_ENHANCE_PROPERTY (int tier, GameInventoryItem weapon) => $"SC_ENHANCE_PROPERTY_{weapon.Id_nb}_t:{tier}";

 
        public override EnhancementPreviewResponse PreviewEnhancement(BTPlayer player, GameInventoryItem weapon, bool inclBars, bool silent = false)
        {
            EnhancementPreviewResponse response = base.PreviewEnhancement(player, weapon, inclBars, silent);
			if (!string.IsNullOrEmpty(response.Error)) return response;
			List<eProperty> previewProperties = new List<eProperty>();
			if (response.Preview != null)
			{
                List<eProperty> validStatsToPick = new List<eProperty>() {

                    eProperty.MaxHealth,
                    eProperty.Resist_Body,
                    eProperty.Resist_Cold,
                    eProperty.Resist_Crush,
                    eProperty.Resist_Energy,
                    eProperty.Resist_Heat,
                    eProperty.Resist_Matter,
                    eProperty.Resist_Slash,
                    eProperty.Resist_Spirit,
                    eProperty.Resist_Thrust,
                };
                for (int skill = (int)eProperty.Skill_First; skill <= (int)eProperty.Skill_Last; skill++)
                {
					if (skill >= (int)eProperty.Skill_Dementia) continue;
                    eProperty prop = (eProperty)skill;
                    if (prop.SkillIsValidForMagical((eCharacterClass)player.CharacterClass.ID))
                    {
                        validStatsToPick.Add((eProperty)skill);
                    }
                }

                eProperty propertyToAdd = eProperty.Undefined;
				if (player.TempProperties.GetProperty<eProperty>(SC_ENHANCE_PROPERTY(response.Preview.Tier, weapon)) != default(eProperty))
				{
					propertyToAdd = player.TempProperties.GetProperty<eProperty>(SC_ENHANCE_PROPERTY(response.Preview.Tier, weapon));
					previewProperties.Add(propertyToAdd);
                }

				//double div = (double)(4 + preview.EffectiveTierDifference);
				//double div = (double)(preview.EffectiveTierDifference * 2);
				//double div = (double)(((double)preview.EffectiveTierDifference * (double)preview.EffectiveTierDifference * (double)preview.EffectiveTierDifference) / 1);
				double div = (double)(((double)response.Preview.EffectiveTierDifference));
                if (div > 16)
                    div = 16;

                if (div < 1)
                    div = 1;

				

                double wepUtil = weapon.GetTotalUtility();
                if (weapon.IsCrafted || wepUtil == 0)
                {
                    wepUtil = weapon.Level * 1;
                }

                double addedStatUtilityValue = wepUtil / div;

                if (addedStatUtilityValue < 2)
                    addedStatUtilityValue = 2;

                GameInventoryItem ginv = new GameInventoryItem(weapon);
                double itemUtility = ginv.GetTotalUtility();

                //cap total util after enhancement to 55
                if (itemUtility + addedStatUtilityValue > 55)
                {
					//addedStatUtilityValue = 5;
					addedStatUtilityValue = 55 - itemUtility;
                }

                player.Debug($"{response.Preview.Name} addedStatUtilityValue {addedStatUtilityValue} for effectiveTierDifference {response.Preview.EffectiveTierDifference} div {div}, wepUtil {wepUtil} level {weapon.Level}   afterutil: {itemUtility + addedStatUtilityValue}");

                int addedStatValue = 0;
                //idk why loop . i im tired
                for (int i = 1; i < 100; i++)
                {
                    if (propertyToAdd != eProperty.Undefined) break;
                    if (Util.Chance(60))
                    {
                        List<eProperty> playerMainProperties = new List<eProperty>()
                        {
                            player.CharacterClass.PrimaryStat.StatToProperty(),
                            player.CharacterClass.SecondaryStat.StatToProperty(),
                            player.CharacterClass.TertiaryStat.StatToProperty(),
                            player.CharacterClass.ManaStat.StatToProperty(),
                            eProperty.Constitution
                        };
                        int maxStatForLevel = (int)((double)player.Level * 1.5d);

                        propertyToAdd = playerMainProperties.Where(a => !previewProperties.Contains(a) && player.ItemBonus[a] < maxStatForLevel).FirstOrDefault();
                        if (propertyToAdd != eProperty.Undefined)
                        {
                            player.Debug($"Set stat to one of the main stats as it's below {maxStatForLevel}");
                            addedStatValue = (int)(addedStatUtilityValue / 0.6667d);
                            break;
                        }
                    }
                    else
                    {
                        validStatsToPick = validStatsToPick.OrderBy(a => System.Guid.NewGuid().ToString()).ToList();
                        foreach (var valid in validStatsToPick)
                        {
							if (previewProperties.Contains(valid)) continue;

                            int maxForLevel = 0;
                            if (valid >= eProperty.Resist_First && valid <= eProperty.Resist_Last)
                            {
                                maxForLevel = (int)((double)player.Level);
                                addedStatValue = (int)(addedStatUtilityValue / 2);
                            }
                            else if (valid == eProperty.MaxHealth)
                            {
                                maxForLevel = (int)((double)player.Level * 1.5);
                                addedStatValue = (int)(addedStatUtilityValue / 0.25);
                            }
                            else if (valid >= eProperty.Skill_First && valid <= eProperty.Skill_Last)
                            {
                                maxForLevel = (int)((double)player.Level * 1.1);
                                addedStatValue = (int)(addedStatUtilityValue / 2);
                            }
                            else
                            {
                                player.Debug($"Invalid stat found {valid.ToString()}");
                            }

                            if (player.ItemBonus[valid] < maxForLevel)
                            {
                                propertyToAdd = valid;

                                player.Debug($"Set stat to random property ({propertyToAdd} as its below {maxForLevel}");

                                break;
                            }
                        }

                    }
                }
				previewProperties.Add(propertyToAdd);
                if (addedStatValue <= 0) addedStatValue = 1;

				player.TempProperties.SetProperty(SC_ENHANCE_PROPERTY(response.Preview.Tier, weapon), propertyToAdd);
                response.Preview.statToAdd = SkillBase.GetPropertyName(propertyToAdd);
                response.Preview.statToAddValue = (int)addedStatUtilityValue;

            }

            return response;
		}


        public static (eProperty property, string propertyName, int value) GetLackingStatForPlayer(BTPlayer player, DbInventoryItem item)
		{
			return GetLackingStatForPlayer(player, new GameInventoryItem(item));
		}

        public static (eProperty property, string propertyName, int value) GetLackingStatForPlayer(BTPlayer player, GameInventoryItem item)
        {
			// We're preventing an item from getting the same property it already has.
            var previousItemProperties = QualityAssessmentService.GetItemProperties(item, true);

            eProperty propertyToAdd = eProperty.Undefined;

			// maybe there is util from spellcrafting before the item was enhanced
            double itemCurrentUtility = item.GetTotalUtility();

			// take whatever is smaller, the cap util for enhanced items, or the items level x the util property
			// then minus the current util from that to determine what our max util is.
			double utilOfNewStat = Math.Min(item.Level * Properties.UTIL_ITEM_LEVEL_FACTOR, Properties.MAX_UTIL_AFTER_ENHANCEMENT) - itemCurrentUtility;

			// Don't always give max util, instead give a range, like 50-100% of the max.
            utilOfNewStat *= (double)Util.Random(Properties.MIN_MULTIPLIER_OF_REMAINING_UTIL, 100) / 100.0; 

            int addedStatValue = 0;

            if (Util.Chance(Properties.PERCENT_CHANCE_FOR_REGULAR_STAT))
            {
                List<eProperty> playerMainProperties =
                [
                    player.CharacterClass.PrimaryStat.StatToProperty(),
                    player.CharacterClass.SecondaryStat.StatToProperty(),
                    player.CharacterClass.TertiaryStat.StatToProperty(),
                    player.CharacterClass.ManaStat.StatToProperty()
                ];

                if (!playerMainProperties.Contains(eProperty.Constitution))
                {
                    playerMainProperties.Add(eProperty.Constitution);
                }

                // shuffle the main stats, then find one that the item doesn't already have and that the player is not capped on.
                playerMainProperties.Shuffle();
                int maxStatForLevel = (int)((double)item.Level * 1.5d); // 50 x 1.5 = 75

                propertyToAdd = playerMainProperties.FirstOrDefault(a => player.ItemBonus[a] < maxStatForLevel && !previousItemProperties.Contains(a) && IsPropertyAppropriateForItem(a, (eObjectType)item.Object_Type, item.Item_Type));
                if (propertyToAdd != eProperty.Undefined)
                    addedStatValue = (int)(utilOfNewStat / 0.6667d); // the util of stats is this value, so if there was 6.66 util available, you'd get +10 stat
            }

			// Either the random above didn't pick a stat, or they were capped on all their stats already
            if (propertyToAdd == eProperty.Undefined)
            {
                List<eProperty> validStatsToPick = new List<eProperty>
                {
                    eProperty.MaxHealth,
                    eProperty.Resist_Body,
                    eProperty.Resist_Cold,
                    eProperty.Resist_Crush,
                    eProperty.Resist_Energy,
                    eProperty.Resist_Heat,
                    eProperty.Resist_Matter,
                    eProperty.Resist_Slash,
                    eProperty.Resist_Spirit,
                    eProperty.Resist_Thrust,
                };

				// add any valid skills given their class
                for (int skill = (int)eProperty.Skill_First; skill <= (int)eProperty.Skill_Last; skill++)
                {
                    if (skill >= (int)eProperty.Skill_Dementia)
                        continue;

                    eProperty prop = (eProperty)skill;
                    if (prop.SkillIsValidForMagical((eCharacterClass)player.CharacterClass.ID))
                        validStatsToPick.Add((eProperty)skill);
                }

				// shuffle the valid stats
                validStatsToPick = validStatsToPick.OrderBy(a => System.Guid.NewGuid().ToString()).ToList();

				int maxResistForLevel = (int)((double)player.Level / 2 + 1); // 50 / 2 + 1 = 26
                int maxHealthForLevel = (int)((double)player.Level * 4); // 50 x 4 = 200
				int maxSkillForLevel = (int)((double)player.Level / 5 + 1); // 50 / 5 + 1 = 11
                int resistStatValue = (int)(utilOfNewStat / 2); // 3 resist is 6 util
                int healthStatValue= (int)(utilOfNewStat / 0.25); // 20 hp is 5 util
                int skillStatValue = (int)(utilOfNewStat / 5); // each rank of a skill is 5 util
                
                foreach (var valid in validStatsToPick)
                {
                    if (previousItemProperties.Contains(valid) || IsPropertyAppropriateForItem(valid, (eObjectType)item.Object_Type, item.Item_Type) == false)
                        continue;

                    int maxForLevel = 0;
                    if (valid is >= eProperty.Resist_First and <= eProperty.Resist_Last)
                    {
                        maxForLevel = maxResistForLevel;
                        addedStatValue = resistStatValue;
                    }
                    else if (valid == eProperty.MaxHealth)
                    {
                        maxForLevel = maxHealthForLevel;
                        addedStatValue = healthStatValue;
                    }
                    else if (valid is >= eProperty.Skill_First and <= eProperty.Skill_Last)
                    {
                        maxForLevel = maxSkillForLevel;
                        addedStatValue = skillStatValue;
                    }

                    if (player.ItemBonus[valid] < maxForLevel)
                    {
                        propertyToAdd = valid;
                        player.Debug($"Set stat to random property ({propertyToAdd} as its below {maxForLevel}, addedStatValue: {addedStatValue}");
                        break;
                    }
                }
            }

            if (addedStatValue <= 0) 
                addedStatValue = 1;

			// I think there is no point in setting this if we won't do anything with it in the next function
            if (propertyToAdd != eProperty.Undefined)
                player.TempProperties.SetProperty(SC_ENHANCE_PROPERTY(1, item), propertyToAdd);

			return (propertyToAdd, SkillBase.GetPropertyName(propertyToAdd), addedStatValue);
        }

        // This function assumes that the property is already appropriate for the class using it.
        // That means we don't bother to check whether instruments is on a bow because any bow user can use instruments.
        public static bool IsPropertyAppropriateForItem(eProperty property, eObjectType objType, int itemType)
        {
            /*
			 * Goal: prevent adding a stat that is not appropriate for the item type.
			 * Example: Melee weapon skills on instruments or ranged weapons
             * Bow skills on melee weapons
			 * CON or HP on any weapons - technically okay but makes you lose hp when you alternate between them which sucks.
			 */

            // resists are always valid
            if (property is >= eProperty.Resist_First and <= eProperty.Resist_Last)
                return true;

			bool isWeapon = objType is >= eObjectType._FirstWeapon and <= eObjectType._LastWeapon;
			bool isInstrument = objType == eObjectType.Instrument;
			bool isShield = objType == eObjectType.Shield;

            // No hp or con on weapons, instruments, or shields
            if ((isWeapon || isInstrument || isShield) && (property == eProperty.Constitution || property == eProperty.MaxHealth))
				return false;

			bool isTwoHandedWeapon = objType == eObjectType.TwoHandedWeapon || objType == eObjectType.Longbow || objType == eObjectType.RecurveBow || objType == eObjectType.CompositeBow || objType == eObjectType.Crossbow
                || objType == eObjectType.PolearmWeapon || objType == eObjectType.CelticSpear || objType == eObjectType.LargeWeapons || objType == eObjectType.Spear || objType == eObjectType.Staff 
                || itemType == (int)eInventorySlot.TwoHandWeapon;
            bool isRangedWeapon = objType == eObjectType.Longbow || objType == eObjectType.RecurveBow || objType == eObjectType.CompositeBow || objType == eObjectType.Crossbow || objType == eObjectType.Fired;

            switch (property)
            {
				case eProperty.Skill_Long_bows:
                    if (isWeapon && objType != eObjectType.Longbow)
                        return false;
                    break;
                case eProperty.Skill_RecurveBow:
                    if (isWeapon && objType != eObjectType.RecurveBow)
                        return false;
                    break;
                case eProperty.Skill_Composite:
                    if (isWeapon && objType != eObjectType.CompositeBow)
                        return false;
                    break;
                case eProperty.Skill_Cross_Bows:
                    if (isWeapon && objType != eObjectType.Crossbow)
                        return false;
                    break;
				case eProperty.Skill_Shields:
                    if (isTwoHandedWeapon || isRangedWeapon)
                        return false;
                    break;
				case eProperty.Skill_Celtic_Spear:
					if (isWeapon && objType != eObjectType.CelticSpear)
						return false;
					break;
                case eProperty.Skill_Large_Weapon:
                    if (isWeapon && objType != eObjectType.LargeWeapons)
                        return false;
                    break;
                case eProperty.Skill_Polearms:
                    if (isWeapon && objType != eObjectType.PolearmWeapon)
                        return false;
                    break;
                case eProperty.Skill_Two_Handed:
                    if (isWeapon && objType != eObjectType.TwoHandedWeapon)
                        return false;
                    break;
                case eProperty.Skill_Spear:
                    if (isWeapon && objType != eObjectType.Spear)
                        return false;
                    break;
				case eProperty.Skill_Left_Axe:
				case eProperty.Skill_Dual_Wield:
				case eProperty.Skill_Celtic_Dual:
                    if (objType == eObjectType.Shield || isTwoHandedWeapon || objType == eObjectType.Fired)
                        return false;
                    break;
				case eProperty.Skill_Critical_Strike:
				case eProperty.Skill_Stealth:
				case eProperty.Skill_Envenom:
				case eProperty.Skill_Parry:
                    if (isRangedWeapon)
                        return false;
                    break;
				case eProperty.Skill_Thrown_Weapons:
                    if (isWeapon)
                        return false;
                    break;
				case eProperty.MaxMana:
                    if (objType != eObjectType.Staff)
                        return false;
                    break;
            }

            if (isRangedWeapon)
            {
                // If it's a ranged weapon, then only allow skills that are valid for ranged weapons.
                // Remember that at this point we're only considering class valid skills
                switch (property)
                {
                    case eProperty.Skill_Long_bows:
                    case eProperty.Skill_RecurveBow:
                    case eProperty.Skill_Composite:
                    case eProperty.Skill_Cross_Bows:
                    case eProperty.Skill_Thrown_Weapons:
                    case eProperty.Skill_Stealth:
                    case eProperty.Skill_BeastCraft:
                    case eProperty.Skill_Pathfinding:
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        public override EnhancementResult EnhanceItem(BTPlayer enhancerPlayer, BTPlayer playerWithItemBeingEnhanced, EnhancementPreview preview, DbItemUnique unique, GameInventoryItem originalItem)
        {
            if (string.IsNullOrEmpty(preview.statToAdd) || preview.statToAddValue == 0)
			{
                enhancerPlayer.Out.SendMessage($"Something went wrong, no stat to add?", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

				return null;
            }
			//eProperty statToAdd = SkillBase.GetPropertyFromName(preview.statToAdd);
			eProperty statToAdd = playerWithItemBeingEnhanced.TempProperties.GetProperty<eProperty>(SC_ENHANCE_PROPERTY(preview.Tier,originalItem));
            for (int i = 0; i < 10; i++)
            {
                if (unique.GetBonusType2(i) == 0)
                {
                    playerWithItemBeingEnhanced.Out.SendMessage($"{i} is empty, adding stat here", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    unique.SetBonusAmount2(i, preview.statToAddValue);
                    unique.SetBonusType(i, (int)statToAdd);

                    break;
                }
                else
                {

                    playerWithItemBeingEnhanced.Debug($"{i} is not empty, cant add stat here");
                }
            }
            return new EnhancementResult();

        }
        public override List<string> EnhancementCompletionMessages(GamePlayer player, EnhancementPreview preview, DbItemUnique unique)
        {
            List<string> msgs = new List<string>();
            if (!string.IsNullOrEmpty(preview.statToAdd))
            {
				msgs.Add($"You have successfully added {preview.statToAddValue} {preview.statToAdd} to {unique.Name}!");
            }
            return msgs;
        }
    }
}
