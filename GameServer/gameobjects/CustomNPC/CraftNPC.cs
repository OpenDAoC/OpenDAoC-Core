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
using System.Reflection;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
	public abstract class CraftNPC : GameMerchant
	{
		private const string PrimaryCraftingRespecWarning = "Choosing a primary crafting skill specializes your crafting progress. Changing it later costs ";
		private const string JoinPromptPrefix = "If this is the path you want, say ";
		private const string JoinPromptSuffix = " and I can help you join the order.";

		public abstract string GUILD_ORDER { get; }

		public abstract string ACCEPTED_BY_ORDER_NAME { get; }

		public abstract eCraftingSkill[] TrainedSkills { get; }

		public abstract eCraftingSkill TheCraftingSkill { get; }

		public abstract string InitialEntersentence { get; }

		public static string GetCraftSummary(eCraftingSkill skill)
		{
			return skill switch
			{
				eCraftingSkill.WeaponCrafting => "Weaponsmiths forge swords, axes, hammers, spears, and other melee weapons.",
				eCraftingSkill.ArmorCrafting => "Armorsmiths build the heavier armor pieces that front-line fighters rely on.",
				eCraftingSkill.Tailoring => "Tailors make cloth and leather armor, along with other sewn gear.",
				eCraftingSkill.Fletching => "Fletchers create bows, arrows, staves, and other wood-based weapons.",
				eCraftingSkill.SpellCrafting => "Spellcrafters make gems that add magical bonuses to crafted equipment.",
				eCraftingSkill.Alchemy => "Alchemists brew potions, poisons, dyes, tinctures, and other consumables.",
				eCraftingSkill.SiegeCrafting => "Siegecrafters build and support the weapons used in keep and relic warfare.",
				eCraftingSkill.BasicCrafting => "Basic crafting teaches the fundamentals before you commit to a specialty.",
				_ => "This craft teaches a specialized trade skill."
			};
		}

		public static string GetCraftDetails(eCraftingSkill skill)
		{
			return skill switch
			{
				eCraftingSkill.WeaponCrafting => "Weaponsmiths focus on melee weapons such as swords, axes, hammers, and spears. It is the best path if you want to make the tools fighters swing every day.",
				eCraftingSkill.ArmorCrafting => "Armorsmiths make the heavier armor lines. Choose it if you want to outfit tanks and melee fighters with sturdy protection.",
				eCraftingSkill.Tailoring => "Tailors work with cloth and leather. It is the right path if you want to make caster robes, leather sets, and other stitched gear.",
				eCraftingSkill.Fletching => "Fletchers build bows, arrows, and staves. It suits players who want to support archers, hunters, and other ranged weapon users.",
				eCraftingSkill.SpellCrafting => "Spellcrafters create gems that add magical bonuses to crafted equipment. Choose it if you want to improve gear with custom stat packages.",
				eCraftingSkill.Alchemy => "Alchemists brew potions, poisons, dyes, and tinctures. It is the path for players who want consumables and magical item effects.",
				eCraftingSkill.SiegeCrafting => "Siegecrafters build the engines and ammunition used in keep warfare. Choose it if you want to support realm battles and defenses.",
				eCraftingSkill.BasicCrafting => "Basic crafting covers the fundamentals and opens the way into the specialized crafting orders.",
				_ => "This craft teaches a specialized trade skill."
			};
		}

		public static string GetAllCraftsOverview()
		{
			return "Crafting paths:\n" +
				"[Order of Weaponcrafters] forge melee weapons.\n" +
				"[Order of Armorcrafters] build heavy armor.\n" +
				"[Order of Tailors] make cloth and leather gear.\n" +
				"[Order of Fletchers] create bows, arrows, and staves.\n" +
				"[Order of Spellcrafters] make magical bonus gems.\n" +
				"[Order of Alchemists] brew potions, poisons, dyes, and tinctures.\n" +
				"[Order of Siegecrafters] build weapons for keep warfare.\n\n" +
				"Say one of the orders above if you want the full explanation.";
		}

		public static string GetCurrentPrimaryCraftMessage(GamePlayer player)
		{
			if (player == null || player.CraftingPrimarySkill == eCraftingSkill.NoCrafting)
				return string.Empty;

			return "Your current primary craft is " + CraftingMgr.GetSkillFriendlyName(player.CraftingPrimarySkill) + ".";
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;
			if (player.CharacterClass == null)
				return false;

			TurnTo(player, 5000);

			long respecCost = GetPrimaryCraftingRespecCost(player, TheCraftingSkill);
			string joinPrompt = TheCraftingSkill == eCraftingSkill.BasicCrafting
				? string.Empty
				: JoinPromptPrefix + "[" + GUILD_ORDER + "]" + JoinPromptSuffix;
			string respecText = respecCost > 0
				? PrimaryCraftingRespecWarning + Money.GetString(respecCost) + "."
				: PrimaryCraftingRespecWarning + "nothing for your current setup.";

			string popupText = GetCraftDetails(TheCraftingSkill);
			string currentPrimaryCraftMessage = GetCurrentPrimaryCraftMessage(player);
			if (!string.IsNullOrEmpty(currentPrimaryCraftMessage))
			{
				popupText = currentPrimaryCraftMessage + "\n\n" + popupText;
			}

			if (!string.IsNullOrEmpty(joinPrompt))
			{
				popupText += "\n\n" + joinPrompt;
			}

			if (InitialEntersentence != null || respecCost > 0)
			{
				popupText += "\n\n" + respecText;
			}

			SayTo(player, eChatLoc.CL_PopupWindow, popupText);
            
            		
			return true;
		}

		public override bool WhisperReceive(GameLiving source, string text)
		{
			if (!base.WhisperReceive(source, text))
				return false;
			if (source is GamePlayer == false)
				return true;

			GamePlayer player = (GamePlayer) source;
            if(text == GUILD_ORDER)
			{
				if (player.GetCraftingSkillValue(TheCraftingSkill) < 1)
					return false;

				long respecCost = GetPrimaryCraftingRespecCost(player, TheCraftingSkill);
				string confirmationText = LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_ORDER_NAME);

				if (respecCost > 0)
				{
					confirmationText += "\n\nChanging your primary crafting skill now will cost " + Money.GetString(respecCost) + ".";
				}

				player.Out.SendCustomDialog(confirmationText, new CustomDialogResponse(CraftNpcDialogResponse));
			}
			return true;
		}

		public static long GetPrimaryCraftingRespecCost(GamePlayer player, eCraftingSkill requestedSkill)
		{
			if (player == null)
				return 0;

			return player.GetPrimaryCraftingRespecCost(requestedSkill);
		}

		public static bool TryChangePrimaryCraftingSkill(GamePlayer player, eCraftingSkill requestedSkill, string acceptedOrderName, IEnumerable<eCraftingSkill> trainedSkills = null)
		{
			if (player == null)
				return false;

			if (!player.TryChangePrimaryCraftingSkill(requestedSkill, out string failureMessage, out _))
			{
				player.Out.SendMessage(failureMessage, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				return false;
			}

			if (!string.IsNullOrEmpty(acceptedOrderName))
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", acceptedOrderName), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			if (trainedSkills != null)
			{
				foreach (eCraftingSkill skill in trainedSkills)
				{
					player.AddCraftingSkill(skill, 1);
				}
			}

			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			if (player is BTPlayer btPlayer)
				btPlayer.OnDoAction(EPlayerAction.CraftItem, new ChooseCraftingSkillEventArgs(player.CraftingPrimarySkill));
			return true;
		}

		protected virtual void CraftNpcDialogResponse(GamePlayer p, byte response)
		{
			if (response != 0x01)
				return; //declined

			BTPlayer player = p as BTPlayer;
			if (player == null)
				return;

			TryChangePrimaryCraftingSkill(player, TheCraftingSkill, ACCEPTED_BY_ORDER_NAME, TrainedSkills);
        }
	}
}