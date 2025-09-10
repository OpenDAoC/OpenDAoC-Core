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

namespace DOL.GS.Spells
{
    /// <summary>
    /// Shears strength buff 
    /// </summary>
    [SpellHandlerAttribute(eSpellType.Macro)]
    public class Macro : SpellHandler
    {
        public Macro(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine)
        {
        }


        public override bool CanCastWhileSitting
        {
            get
            {
                return true;
            }
        }
        public override void OnDirectEffect(GameLiving target)
        {
            Console.WriteLine($"Macro OnDirectEffect");

            base.OnDirectEffect(target);
        }
        public override bool StartSpell(GameLiving target)
        {
            Console.WriteLine($"Macro StartSpell id: " + this.Spell.ID);

            MacroSpell macroSpell = Spell as MacroSpell;

            DBMacro macro = macroSpell.Macro;
            if (macro == null)
            {
                Console.WriteLine($"Macor no exist " + this.Spell.CustomParamsDictionary.Count);
                return true;
            }
            Console.WriteLine($"Exists " + macro.ObjectId + " - " + macro.Command);


            if (Caster is BTPlayer player)
            {
                if (string.IsNullOrEmpty(macro.Command) || macro.Command.Length < 3)
                {
                    player.Out.SendMessage($"'{macro.Command}' is not a valid macro", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    return true;
                }
                foreach (string line in macro.Command.Split('\n'))
                {
                    Console.WriteLine($"Line: {line}");
                    try
                    {
                        ScriptMgr.HandleCommand(player.Client, line.Replace("/", "&"));
                    }
                    catch (Exception ex)
                    {
                        player.Out.SendMessage($"Something went wrong executing the command: '{line}'", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    }
                }

            }
            return true;
        }
    }
}