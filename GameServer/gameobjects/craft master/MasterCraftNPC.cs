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

using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
	[NPCGuildScript("Crafting Master")]
	public class MasterCraftNPC: GameMerchant
	{
		private static readonly eCraftingSkill[] m_trainedAlchSkills = 
		{
			eCraftingSkill.SpellCrafting,
			eCraftingSkill.Alchemy,
			eCraftingSkill.GemCutting,
			eCraftingSkill.HerbalCrafting,
			eCraftingSkill.SiegeCrafting,
		};

		private static readonly eCraftingSkill[] m_trainedArmorcraftSkills = 
		{
			eCraftingSkill.ArmorCrafting,
			eCraftingSkill.ClothWorking,
			eCraftingSkill.Fletching,
			eCraftingSkill.LeatherCrafting,
			eCraftingSkill.SiegeCrafting,
			eCraftingSkill.Tailoring,
			eCraftingSkill.WeaponCrafting,
			eCraftingSkill.MetalWorking,
			eCraftingSkill.WoodWorking
		};
		
		private static readonly eCraftingSkill[] m_trainedFletchingSkills = 
		{
			eCraftingSkill.ArmorCrafting,
			eCraftingSkill.ClothWorking,
			eCraftingSkill.Fletching,
			eCraftingSkill.LeatherCrafting,
			eCraftingSkill.SiegeCrafting,
			eCraftingSkill.Tailoring,
			eCraftingSkill.WeaponCrafting,
			eCraftingSkill.MetalWorking,
			eCraftingSkill.WoodWorking,
		};
		
		private static readonly eCraftingSkill[] m_trainedSiegecraftSkills = 
		{
			eCraftingSkill.MetalWorking,
			eCraftingSkill.WoodWorking,
			eCraftingSkill.SiegeCrafting,
		};

		private static readonly eCraftingSkill[] m_trainedSpellcraftSkills = 
		{
			eCraftingSkill.SpellCrafting,
			eCraftingSkill.Alchemy,
			eCraftingSkill.GemCutting,
			eCraftingSkill.HerbalCrafting,
			eCraftingSkill.SiegeCrafting,
		};

		private static readonly eCraftingSkill[] m_trainedTailorSkills = 
		{
			eCraftingSkill.ArmorCrafting,
			eCraftingSkill.ClothWorking,
			eCraftingSkill.Fletching,
			eCraftingSkill.LeatherCrafting,
			eCraftingSkill.SiegeCrafting,
			eCraftingSkill.Tailoring,
			eCraftingSkill.WeaponCrafting,
			eCraftingSkill.MetalWorking,
			eCraftingSkill.WoodWorking
		};
		
		private static readonly eCraftingSkill[] m_trainedWeaponcraftSkills = 
		{
			eCraftingSkill.ArmorCrafting,
			eCraftingSkill.ClothWorking,
			eCraftingSkill.Fletching,
			eCraftingSkill.LeatherCrafting,
			eCraftingSkill.SiegeCrafting,
			eCraftingSkill.Tailoring,
			eCraftingSkill.WeaponCrafting,
			eCraftingSkill.MetalWorking,
			eCraftingSkill.WoodWorking,
		};

		private eCraftingSkill[] TrainedWeaponcraftSkills
		{
			get { return m_trainedWeaponcraftSkills; }
		}
		
		private eCraftingSkill[] TrainedTailorSkills
		{
			get { return m_trainedTailorSkills; }
		}
		
		private eCraftingSkill[] TrainedSpellcraftSkills
		{
			get { return m_trainedSpellcraftSkills; }
		}
		
		private eCraftingSkill[] TrainedSiegecraftSkills
		{
			get { return m_trainedSiegecraftSkills; }
		}
		
		private eCraftingSkill[] TrainedFletchingSkills
		{
			get { return m_trainedFletchingSkills; }
		}
		
		private eCraftingSkill[] TrainedAlchemistSkills
		{
			get { return m_trainedAlchSkills; }
		}
		
		private eCraftingSkill[] TrainedArmorcraftSkills
		{
			get { return m_trainedArmorcraftSkills; }
		}

		private string ACCEPTED_BY_Alchemist_ORDER_NAME
		{
            get { return LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "AlchemistsMaster.AcceptedByOrderName"); }
		}
		private string ACCEPTED_BY_Armorcraft_ORDER_NAME
		{
			get { return LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "ArmorCraftingMaster.AcceptedByOrderName"); }
		}
		private string ACCEPTED_BY_Weaponcraft_ORDER_NAME
		{
			get { return LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "WeaponCraftingMaster.AcceptedByOrderName"); }
		}
		private string ACCEPTED_BY_Fletcher_ORDER_NAME
		{
			get { return LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "FletchingMaster.AcceptedByOrderName"); }
		}
		private string ACCEPTED_BY_Spellcraft_ORDER_NAME
		{
			get { return LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "SpellCraftingMaster.AcceptedByOrderName"); }
		}
		private string ACCEPTED_BY_Siegecrafter_ORDER_NAME
		{
			get { return LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "SiegecraftingMaster.AcceptedByOrderName"); }
		}
		private string ACCEPTED_BY_Tailor_ORDER_NAME
		{
			get { return LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "TailorsMaster.AcceptedByOrderName"); }
		}

		
		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;
			if (player.CharacterClass == null)
				return false;

			TurnTo(player, 5000);
			string _MasterText = $"Hello {player.Name}, do you like to get more information about Crafting and choose your interest?\n\n[Order of Weaponcrafters]\n[Order of Armorcrafters]\n[Order of Tailors]\n[Order of Spellcrafters]\n[Order of Alchemists]\n[Order of Siegecrafters]\n[Order of Fletchers]";
			player.Out.SendMessage(_MasterText, eChatType.CT_Say, eChatLoc.CL_PopupWindow);

			return true;
		}
		
		public override bool WhisperReceive(GameLiving source, string text)
		{
			if (!base.WhisperReceive(source, text))
				return false;
			if (source is GamePlayer == false)
				return true;

			GamePlayer player = (GamePlayer) source;
			
			var playerSkills = player.GetCraftingSkillValue(eCraftingSkill.BasicCrafting);
			
			string _wctext = "[Order of Weaponcrafters]:\n" +
			                 "Would you like to join the Order of [Weaponcrafters]? As a crafter of weapons, you can expect to forge swords, axes, hammers and spears. While you will excel in weapon crafting and have good skills in armor crafting, you can expect great difficulty in tailoring and fletching. A well-trained weapon crafter also has a great bit of skill to perform siege crafting should it be of need.\n"
							+"\nWant to have [more information] about other crafting categories?\n";
			string _actext = "\n[Order of Armorcrafters]:\n" +
			                 "Would you like to join the Order of [Armorcrafters]? As a crafter of armor, you can expect to create armor of various types, from studded leather to chain mail armor. While you will excel in armor crafting and have good skills in tailoring and weapon craft, you can expect great difficulty in fletching. A well-trained armor crafter also has a small bit of skill to perform siege crafting should it be of need.\n"
			                 +"\nWant to have [more information] about other crafting categories?\n";
			string _tailtext = "\n[Order of Tailors]:\n" +
			                   "Would you like to join the Order of [Tailors]? As a Tailor, you can expect to sew cloth and leather armor. While you will excel in tailoring and have good skills in fletching, you can expect great difficulty in weapon crafting and armor crafting. A well-trained Tailor also has a small bit of skill to perform siege crafting should it be of need.\n"
			                   +"\nWant to have [more information] about other crafting categories?\n";
			string _sctext = "\n[Order of Spellcrafters]:\n" +
			                 "Would you like to join the Order of [Spellcrafters]? As a Spellcrafter, you have the ability to create gems that can be imbued onto crafted items to give them new amazing magical properties.  You also have some skill in Alchemy, as well as being able to Jewelcraft with great skill.\n"
			                 +"\nWant to have [more information] about other crafting categories?\n";
			string _alchtext = "\n[Order of Alchemists]:\n" +
			                   "Would you like to join the Order of [Alchemists]? As a Alchemist, you have the ability to make dyes, poisons, and various magical potions.  You also have the ability to make magical tinctures that can add both offensive and defensive magical effects to crafted items.  You have some skill in Spellcraft, as well as being able to perform Gemcutting with great skill.\n"
			                   +"\nWant to have [more information] about other crafting categories?\n";
			string _siegetext = "\n[Order of Siegecrafters]:\n" +
			                    "Would you like to join the Order of [Siegecrafters]? As an siegecrafter, you can expect to construct elaborate instruments of war to aid in the defense of our realm!\n"
			                    +"\nWant to have [more information] about other crafting categories?\n";
			string _fletchertext = "\n[Order of Fletchers]:\n" +
			                       "Would you like to join the Order of [Fletchers]? As a Fletcher, you can expect to create bows, arrows and staves. While you will excel in fletching and have good skills in weapon crafting, you can expect great difficulty in armor crafting and tailoring. A well-trained Fletcher also has a great bit of skill to perform siege crafting should it be of need."
			                       +"\nWant to have [more information] about other crafting categories?\n";
			string _infotext = $"\n[Order of Weaponcrafters]\n[Order of Armorcrafters]\n[Order of Tailors]\n[Order of Spellcrafters]\n[Order of Alchemists]\n[Order of Siegecrafters]\n[Order of Fletchers]";

			
			
			//if (playerSkills >= 1 && text is "Fletchers" or "Alchemists" or "Weaponcrafters" or "Armorcrafters" or "Tailors" or "Siegecrafters" or "Spellcrafters")
			//	return false;
			
			switch (text)
			{
				case "Order of Alchemists":
					player.Out.SendMessage(_alchtext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "Order of Spellcrafters":
					player.Out.SendMessage(_sctext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "Order of Weaponcrafters":
					player.Out.SendMessage(_wctext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "Order of Armorcrafters":
					player.Out.SendMessage(_actext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "Order of Fletchers":
					player.Out.SendMessage(_fletchertext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "Order of Siegecrafters":
					player.Out.SendMessage(_siegetext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "Order of Tailors":
					player.Out.SendMessage(_tailtext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "more information":
					player.Out.SendMessage(_infotext, eChatType.CT_Say, eChatLoc.CL_PopupWindow);
					break;
				case "Alchemists":
					player.Out.SendCustomDialog(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_Alchemist_ORDER_NAME), new CustomDialogResponse(CraftAlchemistNpcDialogResponse));
					break;
				case "Spellcrafters":
					player.Out.SendCustomDialog(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_Spellcraft_ORDER_NAME), new CustomDialogResponse(CraftSpellcraftNpcDialogResponse));
					break;
				case "Weaponcrafters":
					player.Out.SendCustomDialog(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_Weaponcraft_ORDER_NAME), new CustomDialogResponse(CraftWeaponcraftNpcDialogResponse));
					break;
				case "Armorcrafters":
					player.Out.SendCustomDialog(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_Armorcraft_ORDER_NAME), new CustomDialogResponse(CraftArmorcraftNpcDialogResponse));
					break;
				case "Tailors":
					player.Out.SendCustomDialog(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_Tailor_ORDER_NAME), new CustomDialogResponse(CraftTailorNpcDialogResponse));
					break;
				case "Siegecrafters":
					player.Out.SendCustomDialog(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_Siegecrafter_ORDER_NAME), new CustomDialogResponse(CraftSiegecraftNpcDialogResponse));
					break;
				case "Fletchers":
					player.Out.SendCustomDialog(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", ACCEPTED_BY_Fletcher_ORDER_NAME), new CustomDialogResponse(CraftFletcherNpcDialogResponse));
					break;
				default:
					break;
			}
			return true;
		}
		
		protected virtual void CraftAlchemistNpcDialogResponse(GamePlayer player, byte response)
		{
			if (response != 0x01)
				return; //declined

			player.CraftingPrimarySkill = eCraftingSkill.Alchemy;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_Alchemist_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedAlchemistSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			
		}
		protected virtual void CraftSpellcraftNpcDialogResponse(GamePlayer player, byte response)
		{
			if (response != 0x01)
				return; //declined

			player.CraftingPrimarySkill = eCraftingSkill.SpellCrafting;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_Spellcraft_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedSpellcraftSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			
		}
		protected virtual void CraftWeaponcraftNpcDialogResponse(GamePlayer player, byte response)
		{
			if (response != 0x01)
				return; //declined

			player.CraftingPrimarySkill = eCraftingSkill.WeaponCrafting;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_Weaponcraft_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedWeaponcraftSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			
		}
		protected virtual void CraftArmorcraftNpcDialogResponse(GamePlayer player, byte response)
		{
			if (response != 0x01)
				return; //declined

			player.CraftingPrimarySkill = eCraftingSkill.ArmorCrafting;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_Armorcraft_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedArmorcraftSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			
		}
		protected virtual void CraftSiegecraftNpcDialogResponse(GamePlayer player, byte response)
		{
			if (response != 0x01)
				return; //declined

			player.CraftingPrimarySkill = eCraftingSkill.SiegeCrafting;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_Siegecrafter_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedSiegecraftSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			
		}
		protected virtual void CraftFletcherNpcDialogResponse(GamePlayer player, byte response)
		{
			if (response != 0x01)
				return; //declined

			player.CraftingPrimarySkill = eCraftingSkill.Fletching;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_Fletcher_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedFletchingSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			
		}
		protected virtual void CraftTailorNpcDialogResponse(GamePlayer player, byte response)
		{
			if (response != 0x01)
				return; //declined

			player.CraftingPrimarySkill = eCraftingSkill.Tailoring;

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.CraftNpcDialogResponse.Accepted", ACCEPTED_BY_Tailor_ORDER_NAME), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				
			foreach (eCraftingSkill skill in TrainedTailorSkills)
			{
				player.AddCraftingSkill(skill, 1);
			}
			player.Out.SendUpdatePlayer();
			player.Out.SendUpdateCraftingSkills();
			
		}
	}
}
