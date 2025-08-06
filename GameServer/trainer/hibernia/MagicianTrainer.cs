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
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Trainer
{
	/// <summary>
	/// Magician Trainer
	/// </summary>
	[NPCGuildScript("Magician Trainer", eRealm.Hibernia)]		// this attribute instructs DOL to use this script for all "Magician Trainer" NPC's in Albion (multiple guilds are possible for one script)
	public class MagicianTrainer : BaseTrainer
    {
		public override eCharacterClass TrainedClass
		{
			get { return eCharacterClass.Magician; }
		}

		public const string PRACTICE_WEAPON_ID = "training_staff";
		
		public MagicianTrainer() : base(eChampionTrainerType.Magician)
		{
		}

		/// <summary>
		/// Interact with trainer
		/// </summary>
		/// <param name="player"></param>
		/// <returns></returns>
		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player)) return false;
			
			// check if class matches
			if (player.CharacterClass.ID == (int) TrainedClass)
			{
				// player can be promoted
				if (player.Level>=5)
				{
					player.Out.SendMessage(this.Name + " says, \"You must now seek your training elsewhere. Which path would you like to follow? [Eldritch], [Enchanter] or [Mentalist]?\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
				}
				else
				{
					OfferTraining(player);
				}

				// ask for basic equipment if player doesnt own it
				if (player.Inventory.GetFirstItemByID(PRACTICE_WEAPON_ID, eInventorySlot.MinEquipable, eInventorySlot.LastBackpack) == null)
				{
					player.Out.SendMessage(this.Name + " says, \"Do you require a [practice staff]?\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
				}
				
			}
			else
			{
				CheckChampionTraining(player);
			}
			return true;
		}

		/// <summary>
		/// Talk to trainer
		/// </summary>
		/// <param name="source"></param>
		/// <param name="text"></param>
		/// <returns></returns>
		public override bool WhisperReceive(GameLiving source, string text)
		{
			if (!base.WhisperReceive(source, text)) return false;
			GamePlayer player = source as GamePlayer;

			switch (text) {
				case "Eldritch":
					if(player.Race == (int) eRace.Elf || player.Race == (int) eRace.Lurikeen){
						player.Out.SendMessage(this.Name + " says, \"The Eldritch is a master of arcane manipulation — twisting reality through void, mana, and energy. With devastating magical force and dark control, they unravel their foes from a distance, warping space and time with ancient power. Theirs is a path of precision and focus, not brute strength.\n\nThe Eldritch do not follow the laws of nature. They rewrite them. In the Chamber of Magic, nestled in the arcane towers of east Tir na Nog, raw power meets forbidden lore. You will peer into the unknown and it will look back. Harness the chaos, or be consumed by it.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Eldritch is not available to your race. Please choose another.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
					}
					return true;
				case "Enchanter":
					if(player.Race == (int) eRace.Elf || player.Race == (int) eRace.Lurikeen){
						player.Out.SendMessage(this.Name + " says, \"The Enchanter commands illusions, light, and the minds of others. With summoned creatures and mesmerization spells, they control the battlefield through cleverness and confusion. Though fragile in body, their mastery over light magic and charm makes them dangerous and unpredictable foes.\n\nBeneath the radiant glyphs of the Chamber of Magic, in the eastern wing of Tir na Nog, the Enchanter begins their craft. To twist power and shape illusions is to toy with the very breath of reality. But beware: the arcane takes as much as it gives. Only those with clarity of mind and strength of spirit survive its grip.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Enchanter is not available to your race. Please choose another.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
					}
					return true;
				case "Mentalist":
					if(player.Race == (int) eRace.Celt || player.Race == (int) eRace.Elf || player.Race == (int) eRace.Lurikeen || player.Race == (int) eRace.Shar)
					{
						player.Out.SendMessage(this.Name + " says, \"The Mentalist bends the forces of mind and nature through raw concentration. Using enchantments that burn, confuse, heal, or sap, they walk a razor's edge between support and destruction. Mentalists are valued in both warbands and solitude, for few understand the mind’s true power.\n\nWhere others wield swords and spells, the Mentalist reaches directly into the soul. The Chamber of Magic, resting in Tir na Nog’s eastern quarter, calls to those with unshakable minds. Thought becomes weapon, will becomes armor. There, your training begins, if your sanity can endure the cost of true understanding.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
					}
					else
					{
						player.Out.SendMessage(this.Name + " says, \"The path of a Mentalist is not available to your race. Please choose another.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
					}
					return true;
				case "practice staff":
					if (player.Inventory.GetFirstItemByID(PRACTICE_WEAPON_ID, eInventorySlot.Min_Inv, eInventorySlot.Max_Inv) == null)
					{
						player.ReceiveItem(this,PRACTICE_WEAPON_ID);
					}
					return true;
					
			}
			return true;
		}
	}
}
