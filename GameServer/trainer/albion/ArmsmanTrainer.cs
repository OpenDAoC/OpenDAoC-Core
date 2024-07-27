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
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Trainer
{
	/// <summary>
	/// Armsman Trainer
	/// </summary>
	[NPCGuildScript("Armsman Trainer", eRealm.Albion)]		// this attribute instructs DOL to use this script for all "Fighter Trainer" NPC's in Albion (multiple guilds are possible for one script)
	public class ArmsmanTrainer : GameTrainer
	{
		public override eCharacterClass TrainedClass
		{
			get { return eCharacterClass.Armsman; }
		}
		/// <summary>
		/// The slash sword item template ID
		/// </summary>
		public const string WEAPON_ID1 = "slash_sword_item";
		/// <summary>
		/// The crush sword item template ID
		/// </summary>
		public const string WEAPON_ID2 = "crush_sword_item";
		/// <summary>
		/// The thrust sword item template ID
		/// </summary>
		public const string WEAPON_ID3 = "thrust_sword_item";
		/// <summary>
		/// The pike polearm item template ID
		/// </summary>
		public const string WEAPON_ID4 = "pike_polearm_item";

		/// <summary>
		/// Interact with trainer
		/// </summary>
		/// <param name="player"></param>
		/// <returns></returns>
		public override bool Interact(GamePlayer player)
		{
            if (!base.Interact(player)) return false;
			
            // check if class matches.
            if (player.CharacterClass.ID == (int) TrainedClass)
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.Interact.Text2", this.Name,  player.GetName(0, false)), eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            }
            else
            {
                // perhaps player can be promoted
                if (CanPromotePlayer(player))
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.Interact.Text1", this.Name), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    if (!player.IsLevelRespecUsed)
                    {
                        OfferRespecialize(player);
                    }
                }
                else
                {
                    CheckChampionTraining(player);
                }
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
            String lowerCase = text.ToLower();
            
            if (lowerCase == LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.WhisperReceiveCase.Text1"))
            {	
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.WhisperReceive.Text2"), eChatType.CT_System, eChatLoc.CL_PopupWindow);
                
                // promote player to other class
                if (CanPromotePlayer(player)) 
                {
                    switch (text)
                    {
                        case "slashing weapon":
                            PromotePlayer(player, (int)eCharacterClass.Armsman, LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.WhisperReceive.Text1", player.GetName(0, false)), null);
                            player.ReceiveItem(this,WEAPON_ID1);
                            break;
                        case "thrusting weapon":
                            PromotePlayer(player, (int)eCharacterClass.Armsman, LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.WhisperReceive.Text1", player.GetName(0, false)), null);
                            player.ReceiveItem(this,WEAPON_ID3);
                            break;
                        case "crushing weapon":
                            PromotePlayer(player, (int)eCharacterClass.Armsman, LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.WhisperReceive.Text1", player.GetName(0, false)), null);
                            player.ReceiveItem(this,WEAPON_ID2);
                            break;
                        case "polearm weapon":
                            PromotePlayer(player, (int)eCharacterClass.Armsman, LanguageMgr.GetTranslation(player.Client.Account.Language, "ArmsmanTrainer.WhisperReceive.Text1", player.GetName(0, false)), null);
                            player.ReceiveItem(this,WEAPON_ID4);
                            break;
                    }
                }
            }
			return true;
		}
	}
}
