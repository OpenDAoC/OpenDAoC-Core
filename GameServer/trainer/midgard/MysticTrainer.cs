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
	/// Mystic Trainer
	/// </summary>
	[NPCGuildScript("Mystic Trainer", eRealm.Midgard)]		// this attribute instructs DOL to use this script for all "Mystic Trainer" NPC's in Albion (multiple guilds are possible for one script)
	public class MysticTrainer : BaseTrainer
    {
		public override eCharacterClass TrainedClass
		{
			get { return eCharacterClass.Mystic; }
		}

		public const string PRACTICE_WEAPON_ID = "trimmed_branch";
		
		public MysticTrainer() : base(eChampionTrainerType.Mystic)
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
					player.Out.SendMessage(this.Name + " says, \"You must now seek your training elsewhere. Which path would you like to follow? [Runemaster], [Spiritmaster] or [Bonedancer]?\"", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
				}
				else
				{
					OfferTraining(player);
				}

				// ask for basic equipment if player doesnt own it
				if (player.Inventory.GetFirstItemByID(PRACTICE_WEAPON_ID, eInventorySlot.MinEquipable, eInventorySlot.LastBackpack) == null)
				{
					player.Out.SendMessage(this.Name + " says, \"Do you require a [practice branch]?\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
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
				case "Runemaster":
					if(player.Race == (int) eRace.Frostalf || player.Race == (int) eRace.Kobold || player.Race == (int) eRace.Norseman || player.Race == (int) eRace.Dwarf){
						player.Out.SendMessage(this.Name + " says, \"Runemasters wield the elemental forces of fire and earth through the magic of runes. They call forth devastating spells that scorch their foes or bolster their allies with warding symbols. Their mastery of rune magic makes them fearsome combatants and invaluable in battle.\n\nThe runes are more than marks. They are the language of the gods, etched into the bones of the world. Far northwest of Jordheim, in a quiet house near the smith’s flames, the path of the Runemaster begins. You do not simply cast spells. You carve power into reality itself. Let no mortal or monster defy the ancient signs you wield.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Runemaster is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					return true;
				case "Spiritmaster":
					if(player.Race == (int) eRace.Kobold || player.Race == (int) eRace.Frostalf || player.Race == (int) eRace.Norseman){
						player.Out.SendMessage(this.Name + " says, \"Spiritmasters call upon spirits and ethereal allies to fight alongside them, binding otherworldly forces to their will. Through spirit magic, they drain life from enemies and shield their allies with protective wards. Their connection to the spirit realm is both mysterious and powerful.\n\nBeyond the veil lies a realm few dare to touch. Fewer still can command it. Near the smith’s home in the northwest of Jordheim, the Spiritmaster is called. You will walk with spirits, bind them to your cause, and unleash forces unseen by common eyes. Your strength lies not in form, but in the fear you summon.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Spiritmaster is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					return true;
                case "Bonedancer":
                    if (player.Race == (int)eRace.Kobold || player.Race == (int)eRace.Troll || player.Race == (int)eRace.Valkyn)
                    {
                        player.Out.SendMessage(this.Name + " says, \"Bonedancers command the restless dead, summoning skeletal minions and lost spirits to do their bidding. Drawing from ancient necromantic arts, they overwhelm enemies with relentless pressure, directing their servants in battle while striking from a distance. Their power lies not in brute strength, but in control, commanding the battlefield through fear, attrition, and the endless march of the unliving.\n\nThe dead do not rest. Not for you. In the northwest shadows of Jordheim, in a small house where steel and silence meet, the Bonedancer awakens old bones and forgotten fury. Raise your minions. Break the living. Your will binds them all, flesh or ghost. But every command echoes into the underworld.\"", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
                    }
                    else
                    {
                        player.Out.SendMessage(this.Name + " says, \"The path of a Bonedancer is not available to your race. Please choose another.\"", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
                    }
                    return true;
                case "practice branch":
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
