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
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using BlackthornLauncher;
using DOL.GS.API;
using Newtonsoft.Json;
using WebSocketSharp.Server;
using DOL.AI.Brain;
using Discord;

namespace DOL.GS.Commands
{
    [Cmd(
        "&downlevel",
        ePrivLevel.Player,
        "downlevel.",
        "downlevel"
        )]
    public class DownLevelCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            if (player == null)
                return;

            if (client.Player.CurrentRegionID == 238)
            {
                client.Player.Out.SendMessage("This command is disabled in Thidranki", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (client.Player.IsCasting)
            {
                client.Player.Out.SendMessage("You can't downlevel whilst casting!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }

            if (!client.Player.IsAlive)
            {
                client.Player.Out.SendMessage("You're dead!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }

            if (client.Player.Group == null)
            {
                client.Player.Out.SendMessage("You must be in a group to use /downlevel.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (args.Length >= 2 && args[1].Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(player, eEffect.DownLevel);
                if (bolsterEffect != null)
                    bolsterEffect.End();

                player.DownLevelTo = 0;
                client.Player.Out.SendMessage("Effect stopped", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            GamePlayer targetPlayer = player.TargetObject as GamePlayer;
            if (targetPlayer == null)
            {
                client.Player.Out.SendMessage("You must target a group member to use /downlevel.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (targetPlayer == player)
            {
                client.Player.Out.SendMessage("Target another group member to match their level.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (targetPlayer.Group != player.Group)
            {
                client.Player.Out.SendMessage("Your target must be in your group.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            byte level = targetPlayer.Level;
            if (level >= client.Player.Level || level <= 0)
            {
                client.Player.Out.SendMessage("Your target must be a lower level than you.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (level < 10)
            {
                client.Player.Out.SendMessage("You can't downlevel to a level under 10", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (player.InCombatInLast(1000 * 60 * 2))
            {
                client.Player.Out.SendMessage("You can not use this command whilst in combat.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            player.EffectList.CancelAll();
            if (player.ControlledBrain != null)
                player.CommandNpcRelease(true);

            ECSGameEffect existingEffect = EffectListService.GetEffectOnTarget(player, eEffect.DownLevel);
            if (existingEffect != null)
                existingEffect.End();

            foreach (GameNPC npc in player.GetNPCsInRadius(50000))
            {
                if (npc.Brain is ControlledMobBrain brain && brain.GetPlayerOwner() == player)
                    npc.Die(npc);
            }

            player.DownLevelTo = level;
            player.StartDownLevelEffect();

            foreach (GamePlayer groupMember in player.Group.GetPlayersInTheGroup())
            {
                if (!groupMember.GainXP)
                {
                    groupMember.GainXP = true;
                    groupMember.Out.SendMessage("XP gain has been enabled because a group member is using /downlevel.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                }
            }

            client.Player.Out.SendMessage($"Effect started. You are now downleveled to {level} (matching {targetPlayer.Name}).", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
        }
    }
}