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
using System.Collections;
using System;
using System.Reflection;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
	public abstract class CraftNPC : GameMerchant
	{
		private const string PrimaryCraftingRespecWarning = "Choosing a primary crafting skill specializes your crafting progress. Changing it later costs ";

		public abstract string GUILD_ORDER { get; }

		public abstract string ACCEPTED_BY_ORDER_NAME { get; }

		public abstract eCraftingSkill[] TrainedSkills { get; }

		public abstract eCraftingSkill TheCraftingSkill { get; }

		public abstract string InitialEntersentence { get; }

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;
			if (player.CharacterClass == null)
				return false;

			TurnTo(player, 5000);
			
			// Dunnerholl : Basic Crafting Master does not give the option to rejoin this craft
			if (InitialEntersentence != null)
			{
				long respecCost = GetPrimaryCraftingRespecCost(player, TheCraftingSkill);
				if (respecCost > 0)
				{
					SayTo(player, eChatLoc.CL_PopupWindow, InitialEntersentence + "\n\n" + PrimaryCraftingRespecWarning + Money.GetString(respecCost) + ".");
				}
				else
				{
					SayTo(player, eChatLoc.CL_PopupWindow, InitialEntersentence + "\n\n" + PrimaryCraftingRespecWarning + "nothing for your current setup.");
				}
			}
            
            		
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

		protected virtual long GetPrimaryCraftingRespecCost(GamePlayer player, eCraftingSkill requestedSkill)
		{
			if (player == null)
				return 0;

			eCraftingSkill currentPrimarySkill = player.CraftingPrimarySkill;
			if (currentPrimarySkill == eCraftingSkill.NoCrafting || currentPrimarySkill == eCraftingSkill.BasicCrafting || currentPrimarySkill == requestedSkill)
				return 0;

			int currentSkillValue = Math.Max(0, player.GetCraftingSkillValue(currentPrimarySkill));
			return currentSkillValue * (currentSkillValue / 10L);
		}

		protected virtual void CraftNpcDialogResponse(GamePlayer p, byte response)
		{
			if (response != 0x01)
				return; //declined

			BTPlayer player = p as BTPlayer;
			if (player == null)
				return;

			if (player.CraftingPrimarySkill == TheCraftingSkill)
			{
				player.Out.SendMessage("Your primary crafting skill is already set to " + TheCraftingSkill + ".", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			long respecCost = GetPrimaryCraftingRespecCost(player, TheCraftingSkill);
			if (respecCost > 0)
			{
				if (player.GetCurrentMoney() < respecCost)
				{
					player.Out.SendMessage("You need " + Money.GetString(respecCost) + " to change your primary crafting skill.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					return;
				}

				if (!player.RemoveMoney(respecCost))
				{
					player.Out.SendMessage("Unable to take the respec fee right now. Please try again.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
					return;
				}
			}

			player.CraftingPrimarySkill = TheCraftingSkill;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
            player.OnDoAction(EPlayerAction.CraftItem, new ChooseCraftingSkillEventArgs(player.CraftingPrimarySkill));

        }
	}
}