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

namespace DOL.GS.Commands
{
    [Cmd(
        "&iconview",
        ePrivLevel.Admin,
        "iconview.",
        "iconview"
        )]
    public class iconviewhandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            int start = player.TempProperties.GetProperty<int>("iconview");
            player.Out.SendMessage($"Start {start}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            int index = 0;
            foreach (var f in player.effectListComponent.GetEffects())
            {
                f.Stop(false);
            }
            if (args.Length >= 2)
            {
                start = start - 80;

                player.Say(args[0]);
            }
            //7080 ish, also around 10720
            foreach (eSpellType type in Enum.GetValues(typeof(eSpellType)))
            {

                var spellTemplate = new DbSpell();
                spellTemplate.Name = start + index + " Extra Craft Points";
                spellTemplate.SpellID = 99999 + index; // Temporary ID for dynamic spell
                spellTemplate.Icon = start + index; //3092 was cool
                spellTemplate.ClientEffect = 2666;
                spellTemplate.TooltipId = 44444;

                spellTemplate.Type = type.ToString();// eSpellType.ExtraCraftPoints.ToString();
                spellTemplate.Target = eSpellTarget.REALM.ToString();
                spellTemplate.Value = 5; // Number of charges
                spellTemplate.Duration = 3600; // 1 hour duration in seconds
                spellTemplate.CastTime = 3; // Instant cast
                spellTemplate.Range = 0;
                spellTemplate.Power = 0;
                spellTemplate.LifeDrainReturn = (int)eCraftingSkill.WeaponCrafting; // Set the crafting skill type
                spellTemplate.Description = $"Grants extra craft points"; 

                var spell = new Spell(spellTemplate, 1);
                var spellLine = new SpellLine("TownSupplyMerchant", "Town Supply Merchant", "", false);

                // Create and cast the spell
                var spellHandler = ScriptMgr.CreateSpellHandler(player, spell, spellLine);
                if (spellHandler != null)
                {
                    spellHandler.StartSpell(player);
                }
                index += 1;
                if (index >= 40) break;
            }
            player.TempProperties.SetProperty("iconview", start + index);

        }
    }
}