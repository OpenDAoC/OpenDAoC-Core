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
using System.Collections.Generic;
using DOL.GS.SalvageCalc;
using System.Linq;
using System.Collections;
using DOL.Events;

namespace DOL.GS
{
	public class ArmorCrafting : AdvancedCraftingSkill
	{
		public ArmorCrafting()
		{
			Icon = 0x02;
			Name = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, 
                "Crafting.Name.Armorcraft");
			eSkill = eCraftingSkill.ArmorCrafting;
		}

        protected override String Profession
        {
            get
            {
                return "CraftersProfession.Armorer";
            }
        }

		protected override bool CheckForTools(GamePlayer player, Recipe recipe)
		{
			foreach (GameStaticItem item in player.GetItemsInRadius(CRAFT_DISTANCE))
			{
				if (item.Name.ToLower() == "forge" || item.Model == 478) // Forge
					return true;
			}

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Crafting.CheckTool.NotHaveTools", recipe.Product.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage(LanguageMgr.GetTranslation(ServerProperties.Properties.DB_LANGUAGE, "Crafting.CheckTool.FindForge"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (player.Client.Account.PrivLevel > 1)
				return true;

			return false;
		}

		public override int GetSecondaryCraftingSkillMinimumLevel(Recipe recipe)
		{
			switch(recipe.Product.Object_Type)
			{
				case (int)eObjectType.Studded:
				case (int)eObjectType.Chain:
				case (int)eObjectType.Plate:
				case (int)eObjectType.Reinforced:
				case (int)eObjectType.Scale:
					return recipe.Level - 60;
			}

			return base.GetSecondaryCraftingSkillMinimumLevel(recipe);
		}

		public override void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			if (Util.Chance( CalculateChanceToGainPoint(player, recipe.Level)))
			{
				player.GainCraftingSkill(eCraftingSkill.ArmorCrafting, 1);
                base.GainCraftingSkillPoints(player, recipe);
				player.Out.SendUpdateCraftingSkills();
			}
		}

		public override bool CombineItems(GamePlayer player)
        {
			return false;
			/*
            if (player.TradeWindow.PartnerTradeItems == null || player.TradeWindow.PartnerItemsCount != 1)
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.CombineItems.OnlyCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            DbInventoryItem weapon = (DbInventoryItem)player.TradeWindow.PartnerTradeItems[0];
            List<eCraftingSkill> secondary = new List<eCraftingSkill>();
            secondary.Add(eCraftingSkill.MetalWorking);
            secondary.Add(eCraftingSkill.WoodWorking);
            secondary.Add(eCraftingSkill.ClothWorking);

            return EnhancementManager.HandleGenericEnhancement(player, weapon, eSkill, secondary);*/
        }

		protected override void ApplyMagicalEffect(GamePlayer player, DbInventoryItem item)
		{
		}

		public override EnhancementPreviewResponse PreviewEnhancement(BTPlayer player, GameInventoryItem weapon, bool inclBars, bool silent = false)
		{
            EnhancementPreviewResponse response = base.PreviewEnhancement(player, weapon, inclBars, silent);
            if (!string.IsNullOrEmpty(response.Error)) return response;
            foreach (var preview in response.Previews)
			{
                int qualLevelBuff = (5 - preview.EffectiveTierDifference);
                if (qualLevelBuff > 5) qualLevelBuff = 5;
				preview.QualityIncrease = qualLevelBuff;
                preview.LevelIncrease = qualLevelBuff;
            }
			return response;
		}
        public override EnhancementResult EnhanceItem(GamePlayer player, EnhancementPreview preview, DbItemUnique unique, GameInventoryItem originalItem)
        {
            if (preview.QualityIncrease > 0)
            {
                unique.Quality += preview.QualityIncrease;
                if (unique.Quality > 100) unique.Quality = 100;
            }
            if (preview.LevelIncrease > 0)
            {
                unique.Level += preview.LevelIncrease;
                if (unique.Level > 50) unique.Level = 50;
            }
			return new EnhancementResult();
        }

        public override List<string> EnhancementCompletionMessages(GamePlayer player, EnhancementPreview preview, DbItemUnique unique)
        {
			List<string> msgs = new List<string>();
            if (preview.QualityIncrease > 0)
            {
				msgs.Add($"You have successfully improved the quality of the {unique.Name} by {preview.QualityIncrease}%.");
            }
            if (preview.LevelIncrease > 0)
            {
                msgs.Add($"You have successfully improved the power of the {unique.Name} by {preview.LevelIncrease} levels."); 
            }
			return msgs;
        }
    }
}
