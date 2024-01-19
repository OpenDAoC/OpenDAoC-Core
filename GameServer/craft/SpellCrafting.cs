/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
using System;
using System.Collections;
using System.Collections.Generic;
using DOL.Database;
using DOL.Language;
using DOL.GS.PacketHandler;
using DOL.Events;
using DOL.GS.SalvageCalc;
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
		#region Requirement check

		/// <summary>
		/// This function is called when player accept the combine
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		public override bool IsAllowedToCombine(GamePlayer player, DbInventoryItem item)
		{


			if (IsEnhancement(player, item)) return true;

			if (!base.IsAllowedToCombine(player, item)) return false;

			if (((DbInventoryItem)player.TradeWindow.TradeItems[0]).Model == 525) // first ingredient to combine is Dust => echantement
			{
				if (item.Level < 15)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
						"SpellCrafting.IsAllowedToCombine.NoEnchanted"), eChatType.CT_System, 
						eChatLoc.CL_SystemWindow);

					return false;
				}

				lock (player.TradeWindow.Sync)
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

				lock (player.TradeWindow.Sync)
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

                List<eCraftingSkill> secondarySkills = new List<eCraftingSkill>();
                secondarySkills.Add(eCraftingSkill.GemCutting);
				
                GameInventoryItem weapon = new GameInventoryItem((DbInventoryItem)player.TradeWindow.PartnerTradeItems[0]);
                if (EnhancementManager.CanEnhanceItem(player, weapon, eCraftingSkill.SpellCrafting, true) != eEnhancementError.None)
                {
                    return;
                }
                SalvageCalculator calc = new SalvageCalculator();
                SalvageReturn salvage = calc.GetSalvage(player, weapon, true);

                List<DbInventoryItem> tradeItems = new List<DbInventoryItem>();
                foreach (DbInventoryItem tradeItem in player.TradeWindow.TradeItems.ToList())
                {
                    tradeItems.Add(tradeItem);
                }
                foreach (DbInventoryItem ti in player.TradeWindow.PartnerTradeItems)
                {

                    player.Debug($"PartnerTradeItems {ti.Count}x {ti.Name}");
                }
                player.Debug($"{tradeItems.Count} tradeItems");
				foreach (var ti in player.TradeWindow.TradeItems.ToList())
				{
					player.Debug($"TradeItems {ti.Count}x {ti.Name}");
				}

                List <SalvageMaterial> validSalvageMats = EnhancementManager.SALVAGE_MATERIALS.Where(A => A.Realm == player.Realm && (int)A.Type == salvage.MaterialType).ToList();

				int requiredBars = salvage.Count * 2;
                DbInventoryItem bars = player.TradeWindow.TradeItems.Where(a => validSalvageMats.Where(b => b.Id_nb == a.Id_nb).FirstOrDefault() != null && a.Count >= requiredBars).FirstOrDefault();
                if (bars == null)
                {
                    Console.WriteLine($"Missing {salvage.ID}");
                    string str = $"You are missing materials, you can use one of the following:\n";
                    foreach (var mat in validSalvageMats)
                    {
                        DbItemTemplate matItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(mat.Id_nb);
                        str += $" {salvage.Count} {matItem.Name} ({matItem.Id_nb})\n";
                    }
                    player.Out.SendMessage(str, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                //SalvageMaterial salvageMat = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == bars.Id_nb).FirstOrDefault();
                SalvageMaterial salvageMat = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == bars.Id_nb).FirstOrDefault();
                if (salvageMat == null)
                {
                    player.Out.SendMessage($"Something went wrong with using {bars.Id_nb}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }


                player.Inventory.RemoveItem(weapon);
                player.Inventory.RemoveCountFromStack(bars, requiredBars);
                DbItemUnique unique = new DbItemUnique(weapon.Template);

                //bool canImproveItem = EnhancementManager.CanImproveItem(player, weapon, craftSkill, out tierGap);

                int playerCraftSkill = player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting);
                int playerCraftSkillTier = (int)Math.Floor((double)playerCraftSkill / 100) + 1;
                if (playerCraftSkillTier > 9) playerCraftSkillTier = 9;

                int combinedTier = (int)Math.Floor(((double)playerCraftSkillTier + (double)salvageMat.Tier) / 2);



                int itemCraftSkill = weapon.Level * 20;
                int itemTier = EnhancementManager.GetSkillTier(itemCraftSkill);
                if (itemTier > 9) itemTier = 9;

                int effectiveTierDifference = combinedTier - itemTier;

            
                int points = (10 - Math.Abs(effectiveTierDifference));
                if (itemTier < playerCraftSkillTier - 1)
                {
                    points = 0;
                }
                player.Debug($"materialTier: {salvageMat.Tier}, itemTier: {itemTier}, points {points}, playerCraftSkillTier {playerCraftSkillTier}, combinedTier {combinedTier}, effectiveTierDifference {effectiveTierDifference}");

                if (points > 10)
                {
                    player.Out.SendMessage($"[Tip] You can use lower value materials in order to gain the same amount of craft skill points!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    points = 10;
                }

                if (points < 0)
                {
                    player.Out.SendMessage($"Your {CraftingMgr.GetSkillFriendlyName(eCraftingSkill.SpellCrafting)} skills are too powerful to gain crafting skill points for enhancing {weapon.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.GainCraftingSkill(player.CraftingPrimarySkill, points);

                    foreach (eCraftingSkill skill in secondarySkills)
                    {
                        int secondaryPoints = (int)(points);
                        player.GainCraftingSkill(skill, secondaryPoints);
                    }
                    player.Out.SendUpdateCraftingSkills();
                }

                if (unique.Description == null)
                {
                    unique.Description = "";
                }
                unique.Description += "\nUpgraded by " + player.Name;

                GamePlayer partner = player.TradeWindow.Partner;
                if (player.TradeWindow is SelfCraftWindow)
                {
                    partner = player;
                }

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
					eProperty prop = (eProperty)skill;
					if (prop.SkillIsValidForMagical((eCharacterClass)partner.CharacterClass.ID))
					{
						validStatsToPick.Add((eProperty)skill);
					}
                }

				eProperty propertyToAdd = eProperty.Undefined;

                double div = (double)(4 + Math.Abs(effectiveTierDifference));
                if (div > 8)
                    div = 8;

                if (div < 4)
                    div = 4;

				double wepUtil = weapon.GetTotalUtility();
				if (item.IsCrafted || wepUtil == 0)
				{
					wepUtil = weapon.Level * 1;
				}

                double addedStatUtilityValue = wepUtil / div;

				if (addedStatUtilityValue < 2)
					addedStatUtilityValue = 2;

				GameInventoryItem ginv = new GameInventoryItem(item);
				double itemUtility = ginv.GetTotalUtility();

				//cap total util after enhancement to 55
				if (itemUtility + addedStatUtilityValue > 55)
				{
					addedStatUtilityValue = 55 - itemUtility;
                }

                player.Debug($"addedStatUtilityValue {addedStatUtilityValue} for effectiveTierDifference {effectiveTierDifference} div {div}, wepUtil {wepUtil} level {weapon.Level}");

				int addedStatValue = 0;
                //idk why loop . i im tired
                for (int i = 1; i < 100; i++)
				{
					if (propertyToAdd != eProperty.Undefined) break;
					if (Util.Chance(60))
					{
						List<eProperty> playerMainProperties = new List<eProperty>()
						{
							partner.CharacterClass.PrimaryStat.StatToProperty(),
							partner.CharacterClass.SecondaryStat.StatToProperty(),
							partner.CharacterClass.TertiaryStat.StatToProperty(),
                            partner.CharacterClass.ManaStat.StatToProperty(),
							eProperty.Constitution
                        };
						int maxStatForLevel = (int)((double)partner.Level * 1.5d);

                        propertyToAdd = playerMainProperties.Where(a => partner.ItemBonus[a] < maxStatForLevel).FirstOrDefault();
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
							int maxForLevel = 0;
							if (valid >= eProperty.Resist_First && valid <= eProperty.Resist_Last)
							{
								maxForLevel = (int)((double)partner.Level);
								addedStatValue = (int)(addedStatUtilityValue / 2);
							}
                            else if (valid == eProperty.MaxHealth)
                            {
                                maxForLevel = (int)((double)partner.Level * 1.5);
                                addedStatValue = (int)(addedStatUtilityValue / 0.25);
                            }
                            else if (valid >= eProperty.Skill_First && valid <= eProperty.Skill_Last)
                            {
                                maxForLevel = (int)((double)partner.Level * 1.1);
                                addedStatValue = (int)(addedStatUtilityValue / 2);
                            }
							else
							{
								player.Debug($"Invalid stat found {valid.ToString()}");
                            }

							if (partner.ItemBonus[valid] < maxForLevel)
							{
								propertyToAdd = valid;

                                player.Debug($"Set stat to random property ({propertyToAdd} as its below {maxForLevel}");

								break;
                            }
                        }

                    }
				}
				if (addedStatValue <= 0) addedStatValue = 1;

                player.Debug($"property {propertyToAdd.ToString()} value {addedStatValue}");
				for (int i = 0; i < 10; i++)
				{
					if (unique.GetBonusType2(i) == 0)
					{
						player.Debug($"{i} is empty, adding stat here");
						unique.SetBonusAmount2(i, addedStatValue);
						unique.SetBonusType(i, (int)propertyToAdd);

                        break;
					} else
					{

                        player.Debug($"{i} is not empty, cant add stat here");
                    }
				}

                GameServer.Database.AddObject(unique);
                DbInventoryItem newInventoryItem = GameInventoryItem.Create(unique as DbItemTemplate);
                if (weapon.IsCrafted)
                    newInventoryItem.IsCrafted = true;
                if (weapon.Creator != "")
                    newInventoryItem.Creator = weapon.Creator;
                newInventoryItem.Count = 1;

                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);
                player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { newInventoryItem });

                player.Notify(GamePlayerEvent.EnhanceItem, player, new EnhanceEventArgs(weapon));

                long xp = CraftingMgr.GetXPGainForRecipe(weapon.Level * 20, player.Level);

                if (player.Group == null)
                {
                    player.GainExperience(eXPSource.Crafting, xp);
                }
                else
                {
                    xp = xp / player.Group.GetPlayersInTheGroup().Count;
                    foreach (GamePlayer p in player.Group.GetPlayersInTheGroup())
                    {
                        p.GainExperience(eXPSource.Crafting, xp);
                    }
                }

                player.SaveIntoDatabase();
                if (addedStatValue > 0)
                {
					string valueStr = addedStatValue.ToString();
					if (propertyToAdd >= eProperty.Resist_First && propertyToAdd <= eProperty.Resist_Last)
					{
						valueStr += "%";
					}
                    player.Out.SendMessage($"You have successfully added {valueStr} {SkillBase.GetPropertyName(propertyToAdd)} to {weapon.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
			/*
			if (item.Template is DbItemUnique)
			{
				GameServer.Database.SaveObject(item);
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
			lock (player.TradeWindow.Sync)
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
				lock (player.TradeWindow.Sync)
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

				lock (player.TradeWindow.Sync)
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

		/// <summary>
		/// Shaw to player all infos about the current spellcraft
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		public virtual void ShowSpellCraftingInfos(GamePlayer player, DbInventoryItem item)
		{
			if (((DbInventoryItem)player.TradeWindow.TradeItems[0]).Model == 525) return; // check if applying dust

            List<DbInventoryItem> tradeItems = new List<DbInventoryItem>();
            foreach (DbInventoryItem tradeItem in player.TradeWindow.TradeItems.ToList())
            {
				if (tradeItem.Object_Type != (int)eObjectType.SpellcraftGem)
					return;
            }

            ArrayList spellcraftInfos = new ArrayList(10);

			int totalItemCharges = GetItemMaxImbuePoints(item);
			int totalGemmesCharges = GetTotalImbuePoints(player, item);

			spellcraftInfos.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.TotalImbue", item.Name, totalItemCharges));
			spellcraftInfos.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.CurrentBonus", item.Name));
			if (item.Bonus1Type != 0)
			{
				spellcraftInfos.Add("\t" + SkillBase.GetPropertyName((eProperty)item.Bonus1Type) + ": " + item.Bonus1 + " " + ((item.Bonus1Type >= (int)eProperty.Resist_First && item.Bonus1Type <= (int)eProperty.Resist_Last) ? "%" : " pts"));
				if (item.Bonus2Type != 0)
				{
					spellcraftInfos.Add("\t" + SkillBase.GetPropertyName((eProperty)item.Bonus2Type) + ": " + item.Bonus2 + " " + ((item.Bonus2Type >= (int)eProperty.Resist_First && item.Bonus2Type <= (int)eProperty.Resist_Last) ? "%" : "pts"));
					if (item.Bonus3Type != 0)
					{
						spellcraftInfos.Add("\t" + SkillBase.GetPropertyName((eProperty)item.Bonus3Type) + ": " + item.Bonus3 + " " + ((item.Bonus3Type >= (int)eProperty.Resist_First && item.Bonus3Type <= (int)eProperty.Resist_Last) ? "%" : "pts"));
						if (item.Bonus4Type != 0)
						{
							spellcraftInfos.Add("\t" + SkillBase.GetPropertyName((eProperty)item.Bonus4Type) + ": " + item.Bonus4 + " " + ((item.Bonus4Type >= (int)eProperty.Resist_First && item.Bonus4Type <= (int)eProperty.Resist_Last) ? "%" : "pts"));
						}
					}
				}
			}
			spellcraftInfos.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.GemBonuses"));
			lock (player.TradeWindow.Sync)
			{
				for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
				{
					DbInventoryItem currentGem = (DbInventoryItem)player.TradeWindow.TradeItems[i];
					spellcraftInfos.Add("\t" + currentGem.Name + " - " + SkillBase.GetPropertyName((eProperty)currentGem.Bonus1Type) + ": (" + GetGemImbuePoints(currentGem.Bonus1Type, currentGem.Bonus1) + ") " + currentGem.Bonus1 + " " + ((currentGem.Bonus1Type >= (int)eProperty.Resist_First && currentGem.Bonus1Type <= (int)eProperty.Resist_Last) ? "%" : "pts"));
				}
			}
			spellcraftInfos.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.ImbueCapacity", totalGemmesCharges, totalItemCharges));

			if (totalGemmesCharges > totalItemCharges)
			{
				int maxBonusLevel = GetItemMaxImbuePoints(item);
				int bonusLevel = GetTotalImbuePoints(player, item);
				spellcraftInfos.Add("\t");
				spellcraftInfos.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.Penality", GetOverchargePenality(totalItemCharges, totalGemmesCharges)));
				spellcraftInfos.Add("\t");
				spellcraftInfos.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.Success", CalculateChanceToOverchargeItem(player, item, maxBonusLevel, bonusLevel)));
			}

			GamePlayer partner = player.TradeWindow.Partner;
			foreach (string line in spellcraftInfos)
			{
				player.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				if (partner != null) partner.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			if (totalGemmesCharges > totalItemCharges)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.Modified"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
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

			lock (player.TradeWindow.Sync)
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
			lock (player.TradeWindow.Sync)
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

	}
}
