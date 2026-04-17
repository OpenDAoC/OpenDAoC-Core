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
using System;

namespace DOL.GS
{
	[NPCGuildScript("Crafting Master")]
	public class MasterCraftNPC: GameMerchant
	{
		private const string PrimaryRespecMessagePrefix = "Changing your primary crafting skill now will cost ";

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
			string currentPrimaryCraftMessage = CraftNPC.GetCurrentPrimaryCraftMessage(player);
			string _MasterText = $"Hello {player.Name}. I can explain every crafting path and help you choose one.";
			if (!string.IsNullOrEmpty(currentPrimaryCraftMessage))
			{
				_MasterText += "\n\n" + currentPrimaryCraftMessage;
			}

			_MasterText += "\n\n" + CraftNPC.GetAllCraftsOverview();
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
			
			string _wctext = "[Order of Weaponcrafters]:\n" + CraftNPC.GetCraftDetails(eCraftingSkill.WeaponCrafting) + "\n\nIf this sounds right, whisper [Weaponcrafters] to join or ask for [more information].";
			string _actext = "[Order of Armorcrafters]:\n" + CraftNPC.GetCraftDetails(eCraftingSkill.ArmorCrafting) + "\n\nIf this sounds right, whisper [Armorcrafters] to join or ask for [more information].";
			string _tailtext = "[Order of Tailors]:\n" + CraftNPC.GetCraftDetails(eCraftingSkill.Tailoring) + "\n\nIf this sounds right, whisper [Tailors] to join or ask for [more information].";
			string _sctext = "[Order of Spellcrafters]:\n" + CraftNPC.GetCraftDetails(eCraftingSkill.SpellCrafting) + "\n\nIf this sounds right, whisper [Spellcrafters] to join or ask for [more information].";
			string _alchtext = "[Order of Alchemists]:\n" + CraftNPC.GetCraftDetails(eCraftingSkill.Alchemy) + "\n\nIf this sounds right, whisper [Alchemists] to join or ask for [more information].";
			string _siegetext = "[Order of Siegecrafters]:\n" + CraftNPC.GetCraftDetails(eCraftingSkill.SiegeCrafting) + "\n\nIf this sounds right, whisper [Siegecrafters] to join or ask for [more information].";
			string _fletchertext = "[Order of Fletchers]:\n" + CraftNPC.GetCraftDetails(eCraftingSkill.Fletching) + "\n\nIf this sounds right, whisper [Fletchers] to join or ask for [more information].";
			string _infotext = CraftNPC.GetAllCraftsOverview();
			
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
					player.Out.SendCustomDialog(BuildPrimaryCraftSelectionDialog(player, eCraftingSkill.Alchemy, ACCEPTED_BY_Alchemist_ORDER_NAME), new CustomDialogResponse(CraftAlchemistNpcDialogResponse));
					break;
				case "Spellcrafters":
					player.Out.SendCustomDialog(BuildPrimaryCraftSelectionDialog(player, eCraftingSkill.SpellCrafting, ACCEPTED_BY_Spellcraft_ORDER_NAME), new CustomDialogResponse(CraftSpellcraftNpcDialogResponse));
					break;
				case "Weaponcrafters":
					player.Out.SendCustomDialog(BuildPrimaryCraftSelectionDialog(player, eCraftingSkill.WeaponCrafting, ACCEPTED_BY_Weaponcraft_ORDER_NAME), new CustomDialogResponse(CraftWeaponcraftNpcDialogResponse));
					break;
				case "Armorcrafters":
					player.Out.SendCustomDialog(BuildPrimaryCraftSelectionDialog(player, eCraftingSkill.ArmorCrafting, ACCEPTED_BY_Armorcraft_ORDER_NAME), new CustomDialogResponse(CraftArmorcraftNpcDialogResponse));
					break;
				case "Tailors":
					player.Out.SendCustomDialog(BuildPrimaryCraftSelectionDialog(player, eCraftingSkill.Tailoring, ACCEPTED_BY_Tailor_ORDER_NAME), new CustomDialogResponse(CraftTailorNpcDialogResponse));
					break;
				case "Siegecrafters":
					player.Out.SendCustomDialog(BuildPrimaryCraftSelectionDialog(player, eCraftingSkill.SiegeCrafting, ACCEPTED_BY_Siegecrafter_ORDER_NAME), new CustomDialogResponse(CraftSiegecraftNpcDialogResponse));
					break;
				case "Fletchers":
					player.Out.SendCustomDialog(BuildPrimaryCraftSelectionDialog(player, eCraftingSkill.Fletching, ACCEPTED_BY_Fletcher_ORDER_NAME), new CustomDialogResponse(CraftFletcherNpcDialogResponse));
					break;
				default:
					break;
			}
			return true;
		}

		private string BuildPrimaryCraftSelectionDialog(GamePlayer player, eCraftingSkill targetSkill, string orderName)
		{
			string dialog = LanguageMgr.GetTranslation(player.Client.Account.Language, "CraftNPC.WhisperReceive.WishToJoin", orderName);
			long cost = CraftNPC.GetPrimaryCraftingRespecCost(player, targetSkill);
			if (cost > 0)
			{
				dialog += "\n\n" + PrimaryRespecMessagePrefix + Money.GetString(cost) + ".";
			}

			return dialog;
		}

		private bool TryApplyPrimarySkillSelection(GamePlayer player, byte response, eCraftingSkill targetSkill, string acceptedOrderName)
		{
			if (response != 0x01)
				return false;

			return CraftNPC.TryChangePrimaryCraftingSkill(player, targetSkill, acceptedOrderName);
		}
		
		protected virtual void CraftAlchemistNpcDialogResponse(GamePlayer player, byte response)
		{
			TryApplyPrimarySkillSelection(player, response, eCraftingSkill.Alchemy, ACCEPTED_BY_Alchemist_ORDER_NAME);
		}
		protected virtual void CraftSpellcraftNpcDialogResponse(GamePlayer player, byte response)
		{
			TryApplyPrimarySkillSelection(player, response, eCraftingSkill.SpellCrafting, ACCEPTED_BY_Spellcraft_ORDER_NAME);
		}
		protected virtual void CraftWeaponcraftNpcDialogResponse(GamePlayer player, byte response)
		{
			TryApplyPrimarySkillSelection(player, response, eCraftingSkill.WeaponCrafting, ACCEPTED_BY_Weaponcraft_ORDER_NAME);
		}
		protected virtual void CraftArmorcraftNpcDialogResponse(GamePlayer player, byte response)
		{
			TryApplyPrimarySkillSelection(player, response, eCraftingSkill.ArmorCrafting, ACCEPTED_BY_Armorcraft_ORDER_NAME);
		}
		protected virtual void CraftSiegecraftNpcDialogResponse(GamePlayer player, byte response)
		{
			TryApplyPrimarySkillSelection(player, response, eCraftingSkill.SiegeCrafting, ACCEPTED_BY_Siegecrafter_ORDER_NAME);
		}
		protected virtual void CraftFletcherNpcDialogResponse(GamePlayer player, byte response)
		{
			TryApplyPrimarySkillSelection(player, response, eCraftingSkill.Fletching, ACCEPTED_BY_Fletcher_ORDER_NAME);
		}
		protected virtual void CraftTailorNpcDialogResponse(GamePlayer player, byte response)
		{
			TryApplyPrimarySkillSelection(player, response, eCraftingSkill.Tailoring, ACCEPTED_BY_Tailor_ORDER_NAME);
		}
	}
}
