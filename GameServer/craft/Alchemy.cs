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

using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.SalvageCalc;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
	public class Alchemy : AdvancedCraftingSkill
	{
		public Alchemy()
		{
			Icon = 0x04;
			Name = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, 
                "Crafting.Name.Alchemy");
			eSkill = eCraftingSkill.Alchemy;
		}

        protected override String Profession
        {
            get 
            { 
                return "CraftersProfession.Alchemist"; 
            }
        }

		#region Classic Crafting Overrides
		public override void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			if (Util.Chance( CalculateChanceToGainPoint(player, recipe.Level)))
			{
				player.GainCraftingSkill(eCraftingSkill.Alchemy, 1);

				if (player.GetCraftingSkillValue(eCraftingSkill.HerbalCrafting) < subSkillCap)
					player.GainCraftingSkill(eCraftingSkill.HerbalCrafting, 1);

				player.Out.SendUpdateCraftingSkills();
			}
		}

        #endregion

        public override bool IsEnhancement(GamePlayer player, DbInventoryItem item)
        {
            for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
            {
                DbInventoryItem currentItem = (DbInventoryItem)player.TradeWindow.TradeItems[i];

                if (currentItem.Object_Type == (int)eObjectType.AlchemyTincture)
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
            if (!base.IsAllowedToCombine(player, item)) 
                return false;
			
			if (((DbInventoryItem)player.TradeWindow.TradeItems[0]).Object_Type != 
                (int)eObjectType.AlchemyTincture)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                    "Alchemy.IsAllowedToCombine.AlchemyTinctures"), PacketHandler.eChatType.CT_System, 
                    PacketHandler.eChatLoc.CL_SystemWindow);
				
                return false;
			}

			if (player.TradeWindow.ItemsCount > 1)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language,
                    "Alchemy.IsAllowedToCombine.OneTincture"), PacketHandler.eChatType.CT_System, 
                    PacketHandler.eChatLoc.CL_SystemWindow);

				return false;
			}

			if (item.ProcSpellID != 0 || item.SpellID != 0)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                    "Alchemy.IsAllowedToCombine.AlreadyImbued", item.Name), 
                    PacketHandler.eChatType.CT_System, PacketHandler.eChatLoc.CL_SystemWindow);

				return false;
			}

			return true;
		}

        #endregion

        public static List<DbSpell> EnhancementSpells = new List<DbSpell>();

		#region Apply magical effect

		/// <summary>
		/// Apply all needed magical bonus to the item
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		protected override void ApplyMagicalEffect(GamePlayer player, DbInventoryItem item)
		{
            if (EnhancementSpells.Count == 0)
            {
                EnhancementSpells = GameServer.Database.SelectObjects<DbSpell>(DB.Column("PackageID").IsEqualTo("ENHANCEMENT_PROCS")).ToList();
            }
			DbInventoryItem tincture = (DbInventoryItem)player.TradeWindow.TradeItems[0];

            // One item each side of the trade window.

			if (item == null || tincture == null) 
                return ;

			if (IsEnhancement(player, item))
			{
				HandleEnhancement(player);
            }
			else
			{

				if (tincture.ProcSpellID != 0)
				{
					item.ProcSpellID = tincture.ProcSpellID;
					if (tincture.ProcChance != 0)
						item.ProcChance = tincture.ProcChance;
				}
				else
				{
					item.MaxCharges = GetItemMaxCharges(item);
					item.Charges = item.MaxCharges;
					item.SpellID = tincture.SpellID;
				}

				item.LevelRequirement = tincture.LevelRequirement;
				//item.Level = tincture.LevelRequirement;

				player.Inventory.RemoveCountFromStack(tincture, 1);
				InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, tincture.Template);

				if (item.Template is DbItemUnique)
				{
					GameServer.Database.SaveObject(item);
					GameServer.Database.SaveObject(item.Template as DbItemUnique);
				}
				else
				{
					ChatUtil.SendErrorMessage(player, "Alchemy crafting error: Item was not an ItemUnique, crafting changes not saved to DB!");
					log.ErrorFormat("Alchemy crafting error: Item {0} was not an ItemUnique for player {1}, crafting changes not saved to DB!", item.Id_nb, player.Name);
				}
			}
		}

		#endregion

		public AlchemyEnhancementResult HandleEnhancement(GamePlayer player)
		{
            List<eCraftingSkill> secondarySkills = new List<eCraftingSkill>();
            secondarySkills.Add(eCraftingSkill.HerbalCrafting);

            GameInventoryItem weapon = new GameInventoryItem((DbInventoryItem)player.TradeWindow.PartnerTradeItems[0]);
            eEnhancementError error = EnhancementManager.CanEnhanceItem(player, weapon, eCraftingSkill.SpellCrafting, true);
            if (error != eEnhancementError.None)
            {
                return new AlchemyEnhancementResult()
                {
                    Error = error
                };
            }
            if (weapon.ProcSpellID != 0)
            {
                player.Out.SendMessage($"{weapon.Name} already has a proc!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return new AlchemyEnhancementResult()
                {
                    Error = eEnhancementError.AlreadyHasProc
                };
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

            List<SalvageMaterial> validSalvageMats = EnhancementManager.SALVAGE_MATERIALS.Where(A => A.Realm == player.Realm && (int)A.Type == salvage.MaterialType).ToList();

            int requiredBars = salvage.Count * 2;
            DbInventoryItem bars = player.TradeWindow.TradeItems.Where(a => validSalvageMats.Where(b => b.Id_nb == a.Id_nb).FirstOrDefault() != null && a.Count >= requiredBars).FirstOrDefault();
            if (bars == null)
            {
                Console.WriteLine($"Missing {salvage.ID}");
                string str = $"You are missing materials, you can use one of the following:\n";
                foreach (var mat in validSalvageMats)
                {
                    DbItemTemplate matItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(mat.Id_nb);
                    if (matItem != null)
                    {
                        str += $" {requiredBars} {matItem.Name} ({matItem.Id_nb})\n";
                    } else
                    {
                        str += "missing material item " + mat.Id_nb + "\n";
                    }
                }
                player.Out.SendMessage(str, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return new AlchemyEnhancementResult()
                {
                    Error = eEnhancementError.DoesNotHaveMaterials
                };
            }

            SalvageMaterial salvageMat = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == bars.Id_nb).FirstOrDefault();
            if (salvageMat == null)
            {
                player.Out.SendMessage($"Something went wrong with using {bars.Id_nb}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return new AlchemyEnhancementResult()
                {
                    Error = eEnhancementError.SalvageMaterialIssue
                };
            }


            player.Inventory.RemoveItem(weapon);
            player.Inventory.RemoveCountFromStack(bars, requiredBars);
            DbItemUnique unique = new DbItemUnique(weapon.Template);


            int playerCraftSkill = player.GetCraftingSkillValue(eCraftingSkill.Alchemy);
            int playerCraftSkillTier = (int)Math.Floor((double)playerCraftSkill / 100) + 1;
            if (playerCraftSkillTier > 9) playerCraftSkillTier = 9;

            int matsTier = salvageMat.Tier;
            int combinedTier = (int)Math.Floor(((double)playerCraftSkillTier + (double)matsTier) / 2);



            int itemCraftSkill = weapon.Level * 20;
            int itemTier = EnhancementManager.GetSkillTier(itemCraftSkill);
            if (itemTier > 9) itemTier = 9;

            int effectiveTierDifference = combinedTier - itemTier;
            if (effectiveTierDifference < -4)
            {
                effectiveTierDifference = -4;
            }

            int procValue = -1;
            string procType = "";
            int rnd = Util.Random(1, 100);
            if (weapon.Object_Type >= (int)eObjectType._FirstArmor && weapon.Object_Type <= (int)eObjectType._LastArmor)
            {
                if (rnd < 45)
                {
                    procType = "Melee Health Buffer";
                    procValue = (int)((double)weapon.Level * 1.5);
                }
                else if (rnd < 70)
                {
                    procType = "Heal";
                    procValue = (int)((double)weapon.Level * 1.25);
                }
                else if (rnd < 90)
                {
                    procType = "DoT";
                    procValue = (int)((double)weapon.Level * 1.1);
                }
                else
                {
                    procType = "Lifedrain";
                    procValue = (int)((double)weapon.Level * 1.1);
                }
            } else if ((weapon.Object_Type >= (int)eObjectType._FirstWeapon && weapon.Object_Type <= (int)eObjectType._LastWeapon) || weapon.Object_Type == (int)eObjectType.Shield)
            {
                if (rnd <= 15)
                {
                    procType = "Cold DD";
                    procValue = (int)((double)weapon.Level * 1.5);
                }
                else if (rnd <= 30)
                {
                    procType = "Heat DD";
                    procValue = (int)((double)weapon.Level * 1.5);
                }
                else if (rnd <= 45)
                {
                    procType = "Spirit DD";
                    procValue = (int)((double)weapon.Level * 1.5);
                }
                else if (rnd <= 60)
                {
                    procType = "Energy DD";
                    procValue = (int)((double)weapon.Level * 1.5);
                }
                else if (rnd <= 80)
                {
                    procType = "DoT";
                    procValue = (int)((double)weapon.Level * 1.1);
                }
                else
                {
                    procType = "Lifedrain";
                    procValue = (int)((double)weapon.Level * 1.1);
                }
            }

            Console.WriteLine($"ProcValue was {procValue}");
            if (effectiveTierDifference < 0)
            {
                procValue = (int)((double)procValue * (Math.Pow(0.85d, Math.Abs((double)effectiveTierDifference))));
            }
            Console.WriteLine($"ProcValue now {procValue}");


            DbSpell procSpell = null;
            switch (procType)
            {
                case "Melee Health Buffer":
                    procSpell = EnhancementSpells.Where(A => A.Type == "AblativeArmor" && A.Value == procValue).FirstOrDefault();
                    break;
                case "Heal":
                    procSpell = EnhancementSpells.Where(A => A.Type == "Heal" && A.Value == procValue).FirstOrDefault();
                    break;
                case "DoT":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DamageOverTime" && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Lifedrain":
                    procSpell = EnhancementSpells.Where(A => A.Type == "Lifedrain" && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Cold DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Cold && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Heat DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Heat && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Spirit DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Spirit && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Energy DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Energy && A.Damage == procValue).FirstOrDefault();
                    break;
            }
            if (procSpell == null)
            {
                string msg = $"Can't find proc spell for value {procValue} procTYpe {procType} EnhancementSpells {EnhancementSpells.Count}";
                log.Error($"EnhancementManager - Alchemy - {msg}");
                player.Debug(msg);
                return new AlchemyEnhancementResult()
                {
                    Error = eEnhancementError.ProcSpellMissing
                };
            }
            unique.ProcSpellID = procSpell.SpellID;
            unique.LevelRequirement = unique.Level - 4;

            int points = (10 - Math.Abs(effectiveTierDifference));
            if (itemTier < playerCraftSkillTier - 1)
            {
                points = 0;
            }
            player.Debug($"procSpell: {procSpell.SpellID} materialTier: {matsTier}, itemTier: {itemTier}, points {points}, playerCraftSkillTier {playerCraftSkillTier}, combinedTier {combinedTier}, effectiveTierDifference {effectiveTierDifference}");

            if (points > 10)
            {
                player.Out.SendMessage($"[Tip] You can use lower value materials in order to gain the same amount of craft skill points!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                points = 10;
            }

            if (points < 0)
            {
                player.Out.SendMessage($"Your {CraftingMgr.GetSkillFriendlyName(eCraftingSkill.Alchemy)} skills are too powerful to gain crafting skill points for enhancing {weapon.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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




            GameInventoryItem ginv = new GameInventoryItem(weapon);


            // unique.SetBonusType(i, (int)propertyToAdd);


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
            if (procType != "")
            {
                player.Out.SendMessage($"You have successfully added a {procType} proc to {weapon.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            return new AlchemyEnhancementResult()
            {
                Proc = procSpell,
                CombinedTier = combinedTier,
                TierDifference  = effectiveTierDifference
            };
        }

		/// <summary>
		/// Get the maximum charge the item will have
		/// </summary>
		/// <param name="item"></param>
		/// <returns></returns>
		public int GetItemMaxCharges(DbInventoryItem item)
		{
			if(item.Quality < 94)
			{
				return 2;
			}
			if(item.Quality >= 100)
			{
				return 10;
			}
			return item.Quality - 92;
		}
	}

    public class AlchemyEnhancementResult
    {
        public eEnhancementError Error
        {
            get;
            set;
        }
        public DbSpell Proc
        {
            get;
            set;
        }
        public int CombinedTier
        {
            get;
            set;
        }
        public int TierDifference
        {
            get;
            set;
        }
    }
}
