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
        public override bool HasItemCraftSkillCheck
        {
            get
            {
                return false;
            }
        }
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
					GameInventoryObjectExtensions.SaveItem(item);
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

        public override EnhancementPreviewResponse PreviewEnhancement(BTPlayer player, GameInventoryItem weapon, bool inclBars, bool silent = false)
        {
            EnhancementPreviewResponse response = base.PreviewEnhancement(player, weapon, inclBars, silent);
            if (!string.IsNullOrEmpty(response.Error)) return response;
            foreach (var preview in response.Previews)
            {
                if (preview.EffectiveTierDifference < -4)
                {
                    preview.EffectiveTierDifference = -4;
                }

                preview.procValues = new Dictionary<string, int>();
                if (weapon.Object_Type >= (int)eObjectType._FirstArmor && weapon.Object_Type <= (int)eObjectType._LastArmor)
                {
                    preview.procValues.Add("Melee Health Buffer", (int)((double)weapon.Level * 1.5));
                    preview.procValues.Add("Heal", (int)((double)weapon.Level * 1.25));
                    preview.procValues.Add("DoT", (int)((double)weapon.Level * 1.1));
                    preview.procValues.Add("Lifedrain", (int)((double)weapon.Level * 1.1));
                }
                else if ((weapon.Object_Type >= (int)eObjectType._FirstWeapon && weapon.Object_Type <= (int)eObjectType._LastWeapon) || weapon.Object_Type == (int)eObjectType.Shield)
                {

                    preview.procValues.Add("Cold DD", (int)((double)weapon.Level * 1.5));
                    preview.procValues.Add("Heat DD", (int)((double)weapon.Level * 1.5));
                    preview.procValues.Add("Spirit DD", (int)((double)weapon.Level * 1.5));
                    preview.procValues.Add("Energy DD", (int)((double)weapon.Level * 1.5));
                    preview.procValues.Add("DoT", (int)((double)weapon.Level * 1.1));
                    preview.procValues.Add("Lifedrain", (int)((double)weapon.Level * 1.1));
                }
                foreach (var kvp in preview.procValues.ToList())
                {
                    int newValue = (int)((double)kvp.Value * (Math.Pow(0.85d, preview.EffectiveTierDifference)));
                    preview.procValues.Remove(kvp.Key);
                    preview.procValues.Add(kvp.Key, newValue);

                }





            }
            return response;
        }

        public override EnhancementResult EnhanceItem(GamePlayer player, EnhancementPreview preview, DbItemUnique weapon, GameInventoryItem originalItem)
        {
            if (EnhancementSpells.Count == 0)
            {
                EnhancementSpells = GameServer.Database.SelectObjects<DbSpell>(DB.Column("PackageID").IsEqualTo("ENHANCEMENT_PROCS")).ToList();
            }
            int procValue = -1;
            string procType = "";
            int rnd = Util.Random(1, 100);
            if (weapon.Object_Type >= (int)eObjectType._FirstArmor && weapon.Object_Type <= (int)eObjectType._LastArmor)
            {
                if (rnd < 45)
                {
                    procType = "Melee Health Buffer";
                }
                else if (rnd < 70)
                {
                    procType = "Heal";
                }
                else if (rnd < 90)
                {
                    procType = "DoT";
                }
                else
                {
                    procType = "Lifedrain";
                }
            }
            else if ((weapon.Object_Type >= (int)eObjectType._FirstWeapon && weapon.Object_Type <= (int)eObjectType._LastWeapon) || weapon.Object_Type == (int)eObjectType.Shield)
            {
                if (rnd <= 15)
                {
                    procType = "Cold DD";
                }
                else if (rnd <= 30)
                {
                    procType = "Heat DD";
                }
                else if (rnd <= 45)
                {
                    procType = "Spirit DD";
                }
                else if (rnd <= 60)
                {
                    procType = "Energy DD";
                }
                else if (rnd <= 80)
                {
                    procType = "DoT";
                }
                else
                {
                    procType = "Lifedrain";
                }
            }

            if (!preview.procValues.ContainsKey(procType))
            {
                player.Out.SendMessage($"Something went wrong getting proc values for {procType}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return null;
            }
            procValue = preview.procValues[procType];
            Console.WriteLine($"ProcValue was {procValue}");
            if (preview.EffectiveTierDifference < 0)
            {
                procValue = (int)((double)procValue * (Math.Pow(0.85d, Math.Abs((double)preview.EffectiveTierDifference))));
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
            }
            weapon.ProcSpellID = procSpell.SpellID;
            weapon.LevelRequirement = weapon.Level - 4; 

            return new AlchemyEnhancementResult()
            {
                procType = procType
            };

        }
        public override List<string> EnhancementCompletionMessages(GamePlayer player, EnhancementPreview preview, DbItemUnique unique)
        {
            List<string> msgs = new List<string>();

            msgs.Add($"You have successfully added a proc to {unique.Name}!");
            return msgs;
        }
    }
    public class EnhancementResult
    {
        
    }

    public class AlchemyEnhancementResult : EnhancementResult
    {
        public string procType
        {
            get;
            set;
        }
    }
}
