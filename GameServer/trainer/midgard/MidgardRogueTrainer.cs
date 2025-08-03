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
	/// Midgard Rogue Trainer
	/// </summary>
	[NPCGuildScript("Rogue Trainer", eRealm.Midgard)]		// this attribute instructs DOL to use this script for all "Rogue Trainer" NPC's in Midgard (multiple guilds are possible for one script)
	public class MidgardRogueTrainer : BaseTrainer
    {
		public override eCharacterClass TrainedClass
		{
			get { return eCharacterClass.MidgardRogue; }
		}

		public const string PRACTICE_WEAPON_ID = "training_sword_mid";
		
		public MidgardRogueTrainer() : base(eChampionTrainerType.MidgardRogue)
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
			if (player.CharacterClass.ID == (int)TrainedClass)
			{
				// player can be promoted
				if (player.Level>=5)
				{
					player.Out.SendMessage(this.Name + " says, \"You must now seek your training elsewhere. Which path would you like to follow? [Hunter] or [Shadowblade]?\"", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
				}
				else
				{
					OfferTraining(player);
				}

				// ask for basic equipment if player doesnt own it
				if (player.Inventory.GetFirstItemByID(PRACTICE_WEAPON_ID, eInventorySlot.MinEquipable, eInventorySlot.LastBackpack) == null)
				{
					player.Out.SendMessage(this.Name + " says, \"Do you require a [practice weapon]?\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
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
				case "Hunter":
					if(player.Race == (int) eRace.Dwarf || player.Race == (int) eRace.Kobold || player.Race == (int) eRace.Frostalf || player.Race == (int) eRace.Norseman || player.Race == (int) eRace.Valkyn){
						player.Out.SendMessage(this.Name + " says, \"Hunters are expert marksmen and trackers who combine deadly archery with stealth and cunning. They strike from afar with precision, using traps and patience to outwit their prey. Their bond with the wild is deep, making them unmatched guardians of the wilderness.\n\nThe wild does not wait. The Hunter lives by patience, precision, and primal instinct. In a quiet house northwest of Jordheim, near the ring of hammer and anvil, your training begins. You are never alone. With your beast beside you and your eye fixed on the kill, you strike before your enemies know they’re prey. You are tracker, stalker, and the final silence between heartbeats.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of an Hunter is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					return true;
				case "Shadowblade":
					if(player.Race == (int) eRace.Kobold || player.Race == (int) eRace.Norseman || player.Race == (int) eRace.Valkyn){
						player.Out.SendMessage(this.Name + " says, \"Shadowblades are elusive assassins who blend stealth, subterfuge, and swift blade work. Masters of critical strikes and vanishing without a trace, they excel in striking fear and confusion into the hearts of their enemies. They weave darkness itself to mask their movements.\n\nThere is no honor in shadows. Only purpose. In the still corners northwest of Jordheim, near the forge’s glow, the Shadowblade steps unseen. You are a ghost in wolfskin, a whisper with a dagger. Honor is for those who die clean. You will not. Your path is quick, quiet, and cruel, just as it must be.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Shadowblade is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					return true;
				case "practice weapon":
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
