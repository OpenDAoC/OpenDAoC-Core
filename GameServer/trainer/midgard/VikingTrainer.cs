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
	/// Viking Trainer
	/// </summary>
	[NPCGuildScript("Viking Trainer", eRealm.Midgard)]		// this attribute instructs DOL to use this script for all "Acolyte Trainer" NPC's in Albion (multiple guilds are possible for one script)
	public class VikingTrainer : BaseTrainer
    {
		public const string PRACTICE_WEAPON_ID = "training_axe";

		public override eCharacterClass TrainedClass
		{
			get { return eCharacterClass.Viking; }
		}

		public VikingTrainer() : base(eChampionTrainerType.Viking)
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
					player.Out.SendMessage(this.Name + " says, \"You must now seek your training elsewhere. Which path would you like to follow? [Warrior], [Berserker], [Savage], [Skald] or [Thane]?\"", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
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
				case "Warrior":
					if(player.Race == (int) eRace.Dwarf || player.Race == (int) eRace.Kobold || player.Race == (int) eRace.Norseman || player.Race == (int) eRace.Troll || player.Race == (int) eRace.Valkyn || player.Race == (int)eRace.MidgardMinotaur){
						player.Out.SendMessage(this.Name + " says, \"Warriors are provided strength by Tyr, the Norse god of battle. Warriors have no magical abilities; instead they are the masters of weapons and armor. Able to use one and two handed weapons equally well, Warriors are also skilled with shield and parry.\n\nSteel is not given. It is earned. In the northeastern stronghold of Jordheim, near the great Temple of the Aesir and the bustling market, the Warrior is tested. Blood, grit, and frost shape your training. You do not rely on tricks or blessings. You rely on the weight of your weapon and the strength of your oath.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Warrior is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					return true;
				case "Berserker":
					if(player.Race == (int)eRace.Dwarf || player.Race == (int)eRace.Troll || player.Race == (int)eRace.Norseman || player.Race == (int)eRace.Valkyn || player.Race == (int)eRace.MidgardMinotaur)
					{
						player.Out.SendMessage(this.Name + " says, \"Patrons of Modi, the Norse god of battle-rage, Berserkers are light tanks who eschew heavy armor and rely on wielding two weapons at once. Their heavy training in weapons helps them deal powerful amounts of damage when in battle.\n\nTo be a Berserker is to abandon restraint. North of Jordheim, where battle songs echo from temple to forge, your rage becomes your rite. Armor means nothing when the blood sings. Fear cannot stand before your howl. You do not fight for glory. You fight because nothing else burns as bright.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Berserker is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					return true;
                case "Savage":
                    if (player.Race == (int)eRace.Dwarf || player.Race == (int)eRace.Troll || player.Race == (int)eRace.Norseman || player.Race == (int)eRace.Kobold || player.Race == (int)eRace.Valkyn)
                    {
                        player.Out.SendMessage(this.Name + " says, \"Patrons of Modi, the Norse god of battle-rage, Berserkers are light tanks who eschew heavy armor and rely on wielding two weapons at once. Their heavy training in weapons helps them deal powerful amounts of damage when in battle.\n\nThe beast within cannot be tamed. It can only be harnessed. In the hard stone quarters northeast of Jordheim, near the footsteps of gods and the whispers of trade, the Savage learns to turn fury into power. Your fists are teeth. Your roars shake the sky. You are not trained. You are unleashed.\"", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
                    }
                    else
                    {
                        player.Out.SendMessage(this.Name + " says, \"The path of a Savage is not available to your race. Please choose another.\"", eChatType.CT_Say, eChatLoc.CL_PopupWindow);
                    }
                    return true;
                case "Skald":
					if(player.Race == (int) eRace.Dwarf || player.Race == (int) eRace.Kobold || player.Race == (int) eRace.Norseman || player.Race == (int) eRace.Troll){
						player.Out.SendMessage(this.Name + " says, \"Bragi, the god of poetry and song bestows his blessings on the class called Skalds. With Bragi's blessings, the Skald is infused with the ability to deliver his party swiftly into battle. During the battle the Skald may call upon Bragi to enhance the party's battle prowess by chanting Bragi's poetry. The chants will either inspire the party to do better within the battle, or they may allow the party to be more aware of certain magic, allowing them to avoid such damage.\n\nWords can wound as deep as steel. In the echoing stone ways northeast of Jordheim, the Skald learns to turn song into strength. You will carry stories into war, ignite hearts, and shatter morale. Your voice lifts legions and breaks the spirits of kings. Every verse is a weapon. Every note is a warning.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else{
						player.Out.SendMessage(this.Name + " says, \"The path of a Skald is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					return true;
				case "Thane":
					if(player.Race == (int) eRace.Dwarf || player.Race == (int) eRace.Frostalf || player.Race == (int) eRace.Norseman || player.Race == (int) eRace.Troll)
					{
						player.Out.SendMessage(this.Name + " says, \"A Thane is a worshiper of the Norse God of Thunder and Lightning. Thor is probably the most famous of all the Norse gods know for his protection of Midgard using Mjolnir his mighty hammer, and the power of the storms rage to defeat any danger to Midgard.\n\nThe Thane walks with thunder at their side. Among the sacred halls and northern markets of Jordheim, lightning is more than weather. It is judgment. Command the skies, wield hammer and rune, and let your enemies taste the fury of the gods you serve.\"", eChatType.CT_Say,eChatLoc.CL_PopupWindow);
					}
					else
					{
						player.Out.SendMessage(this.Name + " says, \"The path of a Thane is not available to your race. Please choose another.\"",eChatType.CT_Say,eChatLoc.CL_PopupWindow);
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
