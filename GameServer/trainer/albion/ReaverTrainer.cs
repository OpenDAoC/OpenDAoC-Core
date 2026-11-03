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
	/// Reaver Trainer
	/// </summary>
	[NPCGuildScript("Reaver Trainer", eRealm.Albion)]		// this attribute instructs DOL to use this script for all "Reaver Trainer" NPC's in Albion (multiple guilds are possible for one script)
	public class ReaverTrainer : GameTrainer
	{
		public override eCharacterClass TrainedClass
		{
			get { return eCharacterClass.Reaver; }
		}

        public const string WEAPON_ID1 = "reaver_item";

        public ReaverTrainer() : base()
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
			
            // check if class matches.
            if (player.CharacterClass.ID == (int) TrainedClass)
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "ReaverTrainer.Interact.Text2", this.Name,  player.GetName(0, false)), eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            }
            else
            {
                // perhaps player can be promoted
                if (CanPromotePlayer(player))
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "ReaverTrainer.Interact.Text1", this.Name), eChatType.CT_System, eChatLoc.CL_PopupWindow);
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
            
                
                // promote player to other class
                if (CanPromotePlayer(player)) 
                {
                //only 1 weapon per zyfrig  https://docs.google.com/spreadsheets/d/116T-Ao77DLzaaywT0gx_ohWEateHSf9m4_uwyAMexiE/edit?gid=612402066#gid=612402066

                PromotePlayer(player, (int)eCharacterClass.Reaver, LanguageMgr.GetTranslation(player.Client.Account.Language, "ReaverTrainer.WhisperReceive.Text1", player.GetName(0, false)), null);
                player.ReceiveItem(this, WEAPON_ID1);
                /*
                    switch (text)
                    {
                        case "Path of Retribution":
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "ReaverTrainer.WhisperReceive.Text2"), eChatType.CT_Say, eChatLoc.CL_PopupWindow);
                            break;
                        case "slashing weapon":
                            PromotePlayer(player, (int)eCharacterClass.Reaver, LanguageMgr.GetTranslation(player.Client.Account.Language, "ReaverTrainer.WhisperReceive.Text1", player.GetName(0, false)), null);
                            //player.ReceiveItem(this,WEAPON_ID1);
                            break;
                        case "crushing weapon":
                            PromotePlayer(player, (int)eCharacterClass.Reaver, LanguageMgr.GetTranslation(player.Client.Account.Language, "ReaverTrainer.WhisperReceive.Text1", player.GetName(0, false)), null);
                            //player.ReceiveItem(this,WEAPON_ID2);
                            break;
                    }
                */
            }
            return true;
		}
	}
}

