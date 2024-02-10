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
using DOL.GS.API;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;
using System.Numerics;
using System.Reflection;

namespace DOL.GS.Commands
{
    [Cmd(
        "&cast",
        ePrivLevel.Player,
        "Cast a spell by name",
        "Cast a spell by name"
        )]
    public class CastByNameCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer; 
            if (args.Length < 2) return;
            string name = String.Join(" ", args, 1, args.Length - 1);


            List<Tuple<SpellLine, List<Skill>>> snap = player.GetAllUsableListSpells();
            Spell spell = null;
            SpellLine spellLine = null;
            foreach (var tup in snap)
            {
                foreach (var skill in tup.Item2)
                {
                    if (skill.Name.ToLower() == name.ToLower() && skill is Spell)
                    {
                        spell = skill as Spell;
                        spellLine = tup.Item1;
                        break;
                    }
                }
                if (spell != null) break;
            }

            if (spell == null)
            {
                List<Tuple<Skill, Skill>> snap2 = player.GetAllUsableSkills();
                foreach (var tup in snap2)
                {
                    if (tup.Item2 != null)
                    {
                        client.Player.Say(tup.Item2.Name);
                    }
                    if (tup.Item1.Name.ToLower() == name.ToLower() && tup.Item1 is Spell)
                    {
                        spell = tup.Item1 as Spell;
                        spellLine = tup.Item2 as SpellLine;
                        break;
                    }
                    if (tup.Item1 is Spell tupSpell)
                    {

                    }
                }
            }
            if (spell == null || spellLine == null)
            {
                player.Out.SendMessage($"You don't have access to a spell named '{name}'", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }
            player.castingComponent.RequestStartCastSpell(spell, spellLine);
           
        }
    }
}