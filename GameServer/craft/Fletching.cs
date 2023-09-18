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
using DOL.Language;
using DOL.GS.PacketHandler;
using System;
using System.Linq;
using System.Collections.Generic;
using DOL.GS.SalvageCalc;
using System.Collections;
using DOL.Events;

namespace DOL.GS
{
	public class Fletching : AdvancedCraftingSkill
	{
        protected override String Profession
        {
            get
            {
                return "CraftersProfession.Fletcher";
            }
        }

		public Fletching()
		{
			Icon = 0x0C;
			Name = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, 
                "Crafting.Name.Fletching");
			eSkill = eCraftingSkill.Fletching;
		}

		protected override bool CheckForTools(GamePlayer player, Recipe recipe)
		{
			if (recipe.Product.Object_Type != (int)eObjectType.Arrow &&
				recipe.Product.Object_Type != (int)eObjectType.Bolt)
			{
				foreach (GameStaticItem item in player.GetItemsInRadius(CRAFT_DISTANCE))
				{
					if (item.Name.ToLower() == "lathe" || item.Model == 481) // Lathe
						return true;
				}

				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Crafting.CheckTool.NotHaveTools", recipe.Product.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage(LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "Crafting.CheckTool.FindLathe"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

				if (player.Client.Account.PrivLevel > 1)
					return true;

				return false;
			}

			return true;
		}

		public override int GetSecondaryCraftingSkillMinimumLevel(Recipe recipe)
		{
			switch (recipe.Product.Object_Type)
			{
				case (int)eObjectType.Fired:  //tested
				case (int)eObjectType.Longbow: //tested
				case (int)eObjectType.Crossbow: //tested
				case (int)eObjectType.Instrument: //tested
				case (int)eObjectType.RecurvedBow:
				case (int)eObjectType.CompositeBow:
					return recipe.Level - 20;

				case (int)eObjectType.Arrow: //tested
				case (int)eObjectType.Bolt: //tested
				case (int)eObjectType.Thrown:
					return recipe.Level - 15;

				case (int)eObjectType.Staff: //tested
					return recipe.Level - 35;
			}

			return base.GetSecondaryCraftingSkillMinimumLevel(recipe);
		}

		public override void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			if (Util.Chance(CalculateChanceToGainPoint(player, recipe.Level)))
			{
				player.GainCraftingSkill(eCraftingSkill.Fletching, 1);
				base.GainCraftingSkillPoints(player, recipe);
				player.Out.SendUpdateCraftingSkills();
			}
		}

		public override bool CombineItems(GamePlayer player)
        {
            if (player.TradeWindow.PartnerTradeItems == null || player.TradeWindow.PartnerItemsCount != 1)
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.CombineItems.OnlyCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }


            InventoryItem weapon = (InventoryItem)player.TradeWindow.PartnerTradeItems[0];
			SalvageCalculator calc = new SalvageCalculator();
			SalvageReturn salvage = calc.GetSalvage(player.Realm, weapon);

			List<InventoryItem> tradeItems = new List<InventoryItem>();
			foreach (InventoryItem item in (ArrayList)player.TradeWindow.TradeItems.Clone())
            {
                tradeItems.Add(item);
            }

			InventoryItem bars = tradeItems.Where(a => a.Id_nb == salvage.ID && a.Count >= salvage.Count).FirstOrDefault();
			if (bars == null)
			{
				Console.WriteLine($"Missing {salvage.ID}");
                player.Out.SendMessage($"You are missing:\n({salvage.Count}) {salvage.Material}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }
			Console.WriteLine($"upgradnig item!!");

            player.Inventory.RemoveItem(weapon);
			player.Inventory.RemoveCountFromStack(bars, salvage.Count);
            ItemUnique unique = new ItemUnique(weapon.Template);

            int points = 10;
            if (player.CraftingPrimarySkill != eSkill)
            {
                points = 5;
            }
            int maxPointsForItem = weapon.Level * 20;
            if (player.GetCraftingSkillValue(player.CraftingPrimarySkill) > maxPointsForItem)
            {
                player.Out.SendMessage($"Your Fletching skills are too powerful to gain crafting skill points for enhancing {weapon.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.GainCraftingSkill(player.CraftingPrimarySkill, points);

                List<eCraftingSkill> secondary = new List<eCraftingSkill>();
                secondary.Add(eCraftingSkill.MetalWorking);
                secondary.Add(eCraftingSkill.WoodWorking);
                foreach (eCraftingSkill skill in secondary)
                {
                    int secondaryPoints = (int)(points / 2);
                    player.GainCraftingSkill(skill, secondaryPoints);
                }
                player.Out.SendUpdateCraftingSkills();
            }

            if (unique.Description == null){
				unique.Description = "";
			}
			unique.Description += "\nUpgraded by " + player.Name;

            long xp = CraftingMgr.GetXPGainForRecipe(weapon.Level * 20, player.Level);
            int mult = 3;
            if (weapon.Level <= 5)
            {
                mult = 4;
            }
            else if (weapon.Level <= 10)
            {
                mult = 5;
            }
            else if (weapon.Level <= 20)
            {
                mult = 7;
            }
            else if (weapon.Level <= 50)
            {
                mult = 10;
            }

            xp *= mult;
            if (player.CraftingPrimarySkill != eSkill)
            {
                xp = xp / 2;
            }

            if (player.Group == null) {
				player.GainExperience(eXPSource.Crafting, xp);
			} else {
				xp = xp / player.Group.GetPlayersInTheGroup().Count;
				foreach (GamePlayer p in player.Group.GetPlayersInTheGroup()) {
					p.GainExperience(eXPSource.Crafting, xp);
				}
			}

			//unique.Level = Math.Min(51, unique.Level + 5);

			int rand = Util.Random(1, 100);
			int skillValue = player.GetCraftingSkillValue(eCraftingSkill.Fletching);

            if (rand <= 20)
			{
				unique.Quality += 1;
				unique.Level += 2;
			}
            else if (rand <= 80)
            {
                unique.Quality += 2;
				unique.Level += 3;
            }
            else
            {
                unique.Quality += 3;
				unique.Level += 5;
            }

			if (unique.Quality > 99)
			{
				unique.Quality = 99;
			}
			int qualIncrease = unique.Quality - weapon.Quality;
			int levelIncrease = unique.Level - weapon.Level;

            GameServer.Database.AddObject(unique);
            InventoryItem newInventoryItem = GameInventoryItem.Create(unique as ItemTemplate);
            if (weapon.IsCrafted)
                newInventoryItem.IsCrafted = true;
            if (weapon.Creator != "")
                newInventoryItem.Creator = weapon.Creator;
            newInventoryItem.Count = 1;

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);
            player.Out.SendInventoryItemsUpdate(new InventoryItem[] { newInventoryItem });

            player.Notify(GamePlayerEvent.EnhanceItem, player, new EnhanceEventArgs(weapon));
            player.SaveIntoDatabase();
			if (qualIncrease > 0)
            {
                player.Out.SendMessage($"You have successfully improved the quality of the {weapon.Name} by {qualIncrease}%.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            } 
			if (levelIncrease > 0)
            {
                player.Out.SendMessage($"You have successfully improved the power of the {weapon.Name} by {levelIncrease} levels.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            } 



            return true;
        }

		protected override void ApplyMagicalEffect(GamePlayer player, InventoryItem item)
		{
		}
	}
}
