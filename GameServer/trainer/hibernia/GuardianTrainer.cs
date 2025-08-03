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
	/// Guardian Trainer
	/// </summary>
	[NPCGuildScript("Guardian Trainer", eRealm.Hibernia)]		// this attribute instructs DOL to use this script for all "Guardian Trainer" NPC's in Albion (multiple guilds are possible for one script)
	public class GuardianTrainer : BaseTrainer
    {
		public override eCharacterClass TrainedClass
		{
			get { return eCharacterClass.Guardian; }
		}

		public const string PRACTICE_WEAPON_ID = "training_sword_hib";
		public const string PRACTICE_SHIELD_ID = "training_shield";

		public GuardianTrainer() : base(eChampionTrainerType.Guardian)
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
					player.Out.SendMessage(this.Name + " says, \"You must now seek your training elsewhere. Which path would you like to follow? [Hero], [Champion] or [Blademaster]?\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
				}
				else
				{
					OfferTraining (player);
				}

				// ask for basic equipment if player doesnt own it
				if (player.Inventory.GetFirstItemByID(PRACTICE_WEAPON_ID, eInventorySlot.MinEquipable, eInventorySlot.LastBackpack) == null)
				{
					player.Out.SendMessage(this.Name + " says, \"Do you require a [practice weapon]?\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
				}
				if (player.Inventory.GetFirstItemByID(PRACTICE_SHIELD_ID, eInventorySlot.MinEquipable, eInventorySlot.LastBackpack) == null)
				{
					player.Out.SendMessage(this.Name + " says, \"Do you require a [training shield]?\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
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
                case "Hero":
                    if (player.Race == (int)eRace.Celt || player.Race == (int)eRace.Firbolg || player.Race == (int)eRace.Lurikeen || player.Race == (int)eRace.Shar || player.Race == (int)eRace.Sylvan || player.Race == (int)eRace.HiberniaMinotaur)
                    {
                        player.Out.SendMessage(this.Name + " says, \"The Hero is the iron will of Hibernia made flesh. A master of arms, a stalwart defender, and the first to charge into the heart of battle. With unmatched endurance and the ability to wield massive weapons or shields, Heroes anchor the front lines and inspire those who follow.\n\nYou will not find this path written in scrolls or sung by bards. Those called to be Heroes must prove themselves to the Defenders of Hibernia, stationed at the Chamber of Arms, near the great training circles in the southern quarter of Tir na Nog. Only there will your training begin, should your heart prove as unbreakable as your blade.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                    else
                    {
                        player.Out.SendMessage(this.Name + " says, \"The path of a Hero is not available to your race. Please choose another.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                    return true;
                case "Champion":
                    if (player.Race == (int)eRace.Celt || player.Race == (int)eRace.Elf || player.Race == (int)eRace.Lurikeen || player.Race == (int)eRace.Shar)
                    {
                        player.Out.SendMessage(this.Name + " says, \"Champions are noble warriors, chosen not only for their martial might but also for their wisdom and presence. Drawing on ancient rites of the land, they weaken their foes’ will with debuffs while fighting with unmatched precision and purpose. Champions lead not by command, but by example standing tall even when the light fades.\n\nNot all heroes fight for glory. Some carry the weight of kingdoms with every strike. Within the Chamber of Arms, beneath the southern walls of Tir na Nog, Champions are forged, not in fire, but in resolve. You will learn to break the will of your foes, not just their bones. To lead is to suffer. To stand unyielding is to conquer.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                    else
                    {
                        player.Out.SendMessage(this.Name + " says, \"The path of a Champion is not available to your race. Please choose another.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                    return true;
                case "Blademaster":
                    if (player.Race == (int)eRace.Celt || player.Race == (int)eRace.Elf || player.Race == (int)eRace.Firbolg || player.Race == (int)eRace.Shar || player.Race == (int)eRace.HiberniaMinotaur)
                    {
                        player.Out.SendMessage(this.Name + " says, \"Blademasters are agile dual-wielding warriors who overwhelm their foes through relentless offense and unshakable rhythm in battle. They trade brute force for speed and grace, cutting down enemies with flurries of blades and perfectly timed strikes. Though lightly armored, their strength lies in momentum and precision.\n\nSpeed, precision, and unrelenting fury, these are the hallmarks of the Blademaster. South of Tir na Nog, in the heart of the Chamber of Arms, the blades do not rest. There, your path begins with blood and discipline. Only those who dance through the storm of steel, faster than sight and sharper than doubt, will earn the title.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                    else
                    {
                        player.Out.SendMessage(this.Name + " says, \"The path of a Blademaster is not available to your race. Please choose another.\"", eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                    return true;
                case "practice weapon":
					if (player.Inventory.GetFirstItemByID(PRACTICE_WEAPON_ID, eInventorySlot.Min_Inv, eInventorySlot.Max_Inv) == null)
					{
						player.ReceiveItem(this,PRACTICE_WEAPON_ID);
					}
					return true;
				case "training shield":
					if (player.Inventory.GetFirstItemByID(PRACTICE_SHIELD_ID, eInventorySlot.Min_Inv, eInventorySlot.Max_Inv) == null)
					{
						player.ReceiveItem(this,PRACTICE_SHIELD_ID);
					}
					return true;
			}
			return true;
		}
	}
}
