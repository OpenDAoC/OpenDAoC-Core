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
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Styles;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Executes a macro: a recorded sequence of spells, styles, abilities, item charges, and commands.
    /// </summary>
    [SpellHandlerAttribute(eSpellType.Macro)]
    public class Macro : SpellHandler
    {
        public Macro(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine)
        {
        }


        public override bool CanCastWhileSitting => true;

        // The sequence container itself must not unstealth the caster.
        // Each individual step (e.g. Crit Shot, melee attack) handles its own stealth logic.
        public override bool UnstealthCasterOnStart => false;
        public override bool UnstealthCasterOnFinish => false;

        public override string ShortDescription
        {
            get
            {
                MacroSpell macroSpell = Spell as MacroSpell;
                if (macroSpell?.Macro == null || string.IsNullOrWhiteSpace(macroSpell.Macro.Command))
                    return "Empty sequence."; 

                var sb = new System.Text.StringBuilder();
                int i = 1;
                foreach (string line in macroSpell.Macro.Command.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string name = ResolveStepName(line.Trim());
                    sb.Append($"{i++}. {name}\n");
                }
                return sb.ToString().TrimEnd();
            }
        }

        private string ResolveStepName(string step)
        {
            string[] parts = step.Split('|');

            if (parts.Length >= 3 && parts[0] == "spell" && int.TryParse(parts[2], out int spellId))
            {
                if (Caster is BTPlayer player)
                {
                    // List-caster spell lines.
                    foreach (var pair in player.GetAllUsableListSpells())
                    {
                        if (pair.Item1.KeyName != parts[1]) continue;
                        foreach (Skill sk in pair.Item2)
                            if (sk is Spell sp && sp.ID == spellId)
                                return sp.Name;
                    }

                    // Hybrid-caster spell lines (Cleric, Friar, etc.).
                    foreach (var (skill, related) in player.GetAllUsableSkills())
                    {
                        if (skill is Spell sp && sp.ID == spellId && related is SpellLine sl && sl.KeyName == parts[1])
                            return sp.Name;
                    }
                }
                return $"Spell (line '{parts[1]}', ID {spellId})";
            }

            if (parts.Length == 2 && parts[0] == "style" && int.TryParse(parts[1], out int styleId))
            {
                if (Caster is BTPlayer player)
                {
                    Style style = player.styleComponent.GetStyleList().Find(s => s.ID == styleId);
                    if (style != null) return style.Name;
                }
                return $"Style (ID {styleId})";
            }

            if (parts.Length == 2 && parts[0] == "ability")
            {
                if (Caster is BTPlayer player)
                    return player.GetAbility(parts[1])?.Name ?? parts[1];
                return parts[1];
            }

            if (parts.Length == 2 && parts[0] == "spec")
                return parts[1];

            if (parts.Length == 2 && parts[0] == "useitem")
            {
                return parts[1] switch
                {
                    "righthand" => "Use RightHand",
                    "lefthand"  => "Use LeftHand",
                    "twohand"   => "Use TwoHanded",
                    "ranged"    => "Use Ranged",
                    "distance"  => "Use Ranged",
                    _           => $"Use '{parts[1]}'"
                };
            }

            if (parts.Length == 3 && parts[0] == "itemcharge" && int.TryParse(parts[2], out int chargeType))
            {
                if (Caster is BTPlayer player)
                {
                    var item = player.Inventory.EquippedItems.FirstOrDefault(i => i.Id_nb == parts[1])
                        ?? player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).FirstOrDefault(i => i.Id_nb == parts[1]);
                    if (item != null)
                    {
                        int chargeSpellId = chargeType == 2 ? item.SpellID1 : item.SpellID;
                        Spell chargeSpell = chargeSpellId > 0 ? SkillBase.GetSpellByID(chargeSpellId) : null;
                        return $"Use {chargeSpell?.Name ?? item.Name}";
                    }
                }
                return $"Use charge '{parts[1]}'";
            }

            if (parts.Length == 2 && parts[0] == "pet")
            {
                return parts[1] switch
                {
                    "attack"     => "Pet: Attack",
                    "follow"     => "Pet: Follow",
                    "stay"       => "Pet: Stay",
                    "comehere"   => "Pet: Come Here",
                    "gotarget"   => "Pet: Go to Target",
                    "passive"    => "Pet: Passive",
                    "aggressive" => "Pet: Aggressive",
                    "defensive"  => "Pet: Defensive",
                    "release"    => "Pet: Release",
                    _            => $"Pet: {parts[1]}"
                };
            }

            if (step.StartsWith("cmd|", StringComparison.Ordinal))
                return step[4..];

            return step;
        }
        public override bool StartSpell(GameLiving target)
        {
            if (Caster is GamePlayer p)
                p.Out.SendMessage("Macros are currently disabled. Use /castsequence for doublebinds.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;

            MacroSpell macroSpell = Spell as MacroSpell;
            DBMacro macro = macroSpell?.Macro;
            if (macro == null) return true;

            if (Caster is not BTPlayer player) return true;

            if (string.IsNullOrWhiteSpace(macro.Command))
            {
                    player.Out.SendMessage($"Sequence '{macro.Name}' has no recorded steps.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            foreach (string line in macro.Command.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string step = line.Trim();
                string[] parts = step.Split('|');

                if (parts.Length >= 3 && parts[0] == "spell" && int.TryParse(parts[2], out int spellId))
                    ExecuteSpellStep(player, parts[1], spellId);
                else if (parts.Length == 2 && parts[0] == "style" && int.TryParse(parts[1], out int styleId))
                    ExecuteStyleStep(player, styleId);
                else if (parts.Length == 2 && parts[0] == "ability")
                    ExecuteAbilityStep(player, parts[1]);
                else if (parts.Length == 2 && parts[0] == "spec")
                    ExecuteSpecStep(player, parts[1]);
                else if (parts.Length == 2 && parts[0] == "useitem")
                    ExecuteItemUseStep(player, parts[1]);
                else if (parts.Length == 3 && parts[0] == "itemcharge" && int.TryParse(parts[2], out int chargeType))
                    ExecuteItemChargeStep(player, parts[1], chargeType);
                else if (parts.Length == 2 && parts[0] == "pet")
                    ExecutePetCommandStep(player, parts[1]);
                else if (step.StartsWith("cmd|", StringComparison.Ordinal))
                    ExecuteCommandStep(player, step[4..]);
                else if (parts.Length == 2 && int.TryParse(parts[1], out int legacyLevel))
                    ExecuteSpellStep(player, parts[0], legacyLevel); // legacy format: lineKey|spellLevel
                else
                {
                    // Arbitrary slash-command step
                    string toSend = step.Length > 0 && step[0] == '/' ? "&" + step[1..] : step;
                    try { ScriptMgr.HandleCommand(player.Client, toSend); }
                    catch { player.Out.SendMessage($"Sequence error on step: '{step}'", eChatType.CT_System, eChatLoc.CL_SystemWindow); }
                }
            }
            return true;
        }

        private static void ExecuteSpellStep(BTPlayer player, string lineKey, int spellId)
        {
            // List-caster spell lines.
            foreach (var pair in player.GetAllUsableListSpells())
            {
                if (pair.Item1.KeyName != lineKey) continue;
                foreach (Skill sk in pair.Item2)
                {
                    if (sk is Spell spell && spell.ID == spellId)
                    {
                        player.CastSpell(spell, pair.Item1);
                        return;
                    }
                }
            }

            // Hybrid-caster spell lines (Cleric, Friar, etc.).
            foreach (var (skill, related) in player.GetAllUsableSkills())
            {
                if (skill is Spell spell && spell.ID == spellId && related is SpellLine sl && sl.KeyName == lineKey)
                {
                    player.CastSpell(spell, sl);
                    return;
                }
            }

            player.Out.SendMessage($"Sequence: spell (ID {spellId}) not found in line '{lineKey}'.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void ExecuteStyleStep(BTPlayer player, int styleId)
        {
            Style style = player.styleComponent.GetStyleList().Find(s => s.ID == styleId);
            if (style == null)
            {
                player.Out.SendMessage($"Sequence: style (ID {styleId}) not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            player.styleComponent.ExecuteWeaponStyle(style);
        }

        private static void ExecuteAbilityStep(BTPlayer player, string keyName)
        {
            Ability ability = player.GetAbility(keyName);
            if (ability == null)
            {
                player.Out.SendMessage($"Sequence: ability '{keyName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            player.castingComponent.RequestUseAbility(ability);
        }

        private static void ExecuteSpecStep(BTPlayer player, string keyName)
        {
            ISpecActionHandler handler = SkillBase.GetSpecActionHandler(keyName);
            if (handler == null)
            {
                player.Out.SendMessage($"Sequence: spec handler '{keyName}' not found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            handler.Execute(null, player);
        }

        private static void ExecuteItemUseStep(BTPlayer player, string slotKey)
        {
            switch (slotKey)
            {
                case "righthand":
                case "lefthand":
                    if (player.ActiveWeaponSlot == eActiveWeaponSlot.Standard) return;
                    if (player.Inventory.GetItem(eInventorySlot.RightHandWeapon) == null) return;
                    player.SwitchWeapon(eActiveWeaponSlot.Standard);
                    break;
                case "twohand":
                    if (player.ActiveWeaponSlot == eActiveWeaponSlot.TwoHanded) return;
                    if (player.Inventory.GetItem(eInventorySlot.TwoHandWeapon) == null) return;
                    player.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                    break;
                case "ranged":
                case "distance":
                    if (player.ActiveWeaponSlot == eActiveWeaponSlot.Distance) return;
                    if (player.Inventory.GetItem(eInventorySlot.DistanceWeapon) == null) return;
                    player.SwitchWeapon(eActiveWeaponSlot.Distance);
                    break;
                default:
                    player.Out.SendMessage($"Sequence: unknown weapon slot '{slotKey}'.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;
            }
        }

        private static void ExecuteItemChargeStep(BTPlayer player, string idNb, int chargeType)
        {
            DbInventoryItem found = player.Inventory.EquippedItems.FirstOrDefault(i => i.Id_nb == idNb)
                ?? player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).FirstOrDefault(i => i.Id_nb == idNb);

            if (found == null) { player.Out.SendMessage($"Sequence: item '{idNb}' not found in inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }

            player.UseSlot(found.SlotPosition, chargeType);
        }

        private static void ExecutePetCommandStep(BTPlayer player, string subCommand)
        {
            switch (subCommand)
            {
                case "attack":     player.CommandNpcAttack(); break;
                case "follow":     player.CommandNpcFollow(); break;
                case "stay":       player.CommandNpcStay(); break;
                case "comehere":   player.CommandNpcComeHere(); break;
                case "gotarget":   player.CommandNpcGoTarget(); break;
                case "passive":    player.CommandNpcPassive(); break;
                case "aggressive": player.CommandNpcAgressive(); break;
                case "defensive":  player.CommandNpcDefensive(); break;
                case "release":    player.CommandNpcRelease(); break;
                default:
                    player.Out.SendMessage($"Sequence: unknown pet command '{subCommand}'.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    break;
            }
        }

        private static void ExecuteCommandStep(BTPlayer player, string cmd)
        {
            // Commands are stored with a leading '/' but ScriptMgr.HandleCommand expects '&'.
            // Only swap the leading character to avoid corrupting '/' inside the command text.
            string toSend = cmd.Length > 0 && cmd[0] == '/' ? "&" + cmd[1..] : cmd;
            try { ScriptMgr.HandleCommand(player.Client, toSend); }
            catch { player.Out.SendMessage($"Sequence error on command: '{cmd}'", eChatType.CT_System, eChatLoc.CL_SystemWindow); }
        }
    }
}