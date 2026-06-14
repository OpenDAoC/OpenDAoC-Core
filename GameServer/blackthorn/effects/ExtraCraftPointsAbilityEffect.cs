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
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    /// <summary>
    /// ECS Ability Effect for Extra Craft Points
    /// </summary>
    public class ExtraCraftPointsECSAbilityEffect : ECSGameAbilityEffect
    {
        /// <summary>
        /// The crafting skill this effect enhances
        /// </summary>
        public eCraftingSkill CraftingSkill { get; private set; }

        /// <summary>
        /// The number of charges (crafts) remaining for this effect
        /// </summary>
        public int RemainingCharges { get; set; }

        /// <summary>
        /// The icon ID for this effect
        /// </summary>
        public ushort IconId { get; private set; }

        public ExtraCraftPointsECSAbilityEffect(ECSGameEffectInitParams initParams, eCraftingSkill craftingSkill, int charges, ushort iconId)
            : base(initParams)
        {
            EffectType = eEffect.ExtraCraftPoints;
            CraftingSkill = craftingSkill;
            RemainingCharges = charges;
            IconId = iconId;
        }

        public override ushort Icon => IconId;
        public override string Name => $"{RemainingCharges} Extra {GetCraftingSkillName(CraftingSkill)} Points";
        public override bool HasPositiveEffect => true;

        /// <summary>
        /// Gets a friendly name for the crafting skill
        /// </summary>
        /// <param name="skill">The crafting skill</param>
        /// <returns>Friendly name of the skill</returns>
        public static string GetCraftingSkillName(eCraftingSkill skill)
        {
            return skill switch
            {
                eCraftingSkill.WeaponCrafting => "Weapon Crafting",
                eCraftingSkill.ArmorCrafting => "Armor Crafting",
                eCraftingSkill.SiegeCrafting => "Siege Crafting",
                eCraftingSkill.Alchemy => "Alchemy",
                eCraftingSkill.MetalWorking => "Metal Working",
                eCraftingSkill.LeatherCrafting => "Leather Crafting",
                eCraftingSkill.ClothWorking => "Cloth Working",
                eCraftingSkill.GemCutting => "Gem Cutting",
                eCraftingSkill.HerbalCrafting => "Herbal Crafting",
                eCraftingSkill.Tailoring => "Tailoring",
                eCraftingSkill.Fletching => "Fletching",
                eCraftingSkill.SpellCrafting => "Spell Crafting",
                eCraftingSkill.WoodWorking => "Wood Working",
                eCraftingSkill.BasicCrafting => "Basic Crafting",
                _ => skill.ToString()
            };
        }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            
            if (OwnerPlayer != null)
            {
                string skillName = GetCraftingSkillName(CraftingSkill);
                OwnerPlayer.Out.SendMessage($"You feel your {skillName} skills enhanced! You will receive an extra craft point for the next {RemainingCharges} successful {skillName} crafts.", 
                    eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();
            
            if (OwnerPlayer != null)
            {
                string skillName = GetCraftingSkillName(CraftingSkill);
                
                // Only show duration expiry message if there are charges remaining
                if (RemainingCharges > 0)
                {
                    OwnerPlayer.Out.SendMessage($"Your enhanced {skillName} skills have worn off with {RemainingCharges} charges remaining.", 
                        eChatType.CT_SpellExpires, eChatLoc.CL_SystemWindow);
                }
                // If RemainingCharges is 0, the exhaustion message was already shown in TryGrantExtraCraftPoints
            }
        }

        public override List<string> DelveInfo()
        {
            if (OwnerPlayer == null)
                return null;

            var list = new List<string>
            {
                $"Enhanced {GetCraftingSkillName(CraftingSkill)}",
                $"For your next {RemainingCharges} crafts, you will gain an extra craft skill point."
            };

            return list;
        }

        /// <summary>
        /// Checks if the player has the extra craft points effect active for a specific crafting skill
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <param name="skill">The crafting skill to check for</param>
        /// <returns>1 if the player has charges remaining, 0 if not</returns>
        public static int GetExtraCraftPoints(GamePlayer player, eCraftingSkill skill)
        {
            if (player?.effectListComponent == null)
                return 0;

            var effects = player.effectListComponent.GetAbilityEffects(eEffect.ExtraCraftPoints);
            
            foreach (var effect in effects)
            {
                if (effect is ExtraCraftPointsECSAbilityEffect craftEffect && craftEffect.CraftingSkill == skill)
                {
                    // Check if we have remaining charges
                    if (craftEffect.RemainingCharges > 0)
                    {
                        return 1; // Return 1 extra craft point if charges remain
                    }
                }
            }

            return 0;
        }

        /// <summary>
        /// Grants extra craft points to the player if they have the effect active for the specific skill
        /// </summary>
        /// <param name="player">The player to grant points to</param>
        /// <param name="skill">The crafting skill to grant points for</param>
        /// <returns>True if extra points were granted, false otherwise</returns>
        public static bool TryGrantExtraCraftPoints(GamePlayer player, eCraftingSkill skill)
        {
            if (player?.effectListComponent == null)
                return false;

            var effects = player.effectListComponent.GetAbilityEffects(eEffect.ExtraCraftPoints);
            
            foreach (var effect in effects)
            {
                if (effect is ExtraCraftPointsECSAbilityEffect craftEffect && craftEffect.CraftingSkill == skill)
                {
                    if (craftEffect.RemainingCharges > 0)
                    {
                        // Grant the extra craft point
                        player.GainCraftingSkill(skill, 1);
                        
                        // Decrement charges
                        craftEffect.RemainingCharges--;
                        craftEffect.NeedsClientUpdate = true;
                        
                        string skillName = GetCraftingSkillName(skill);
                        player.Out.SendMessage($"Your enhanced {skillName} grants you an additional craft point! ({craftEffect.RemainingCharges} charges remaining)", 
                            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        
                        // If no charges left, remove the effect
                        if (craftEffect.RemainingCharges <= 0)
                        {
                            craftEffect.End(false);
                            player.Out.SendMessage($"Your {skillName} enhancement has been exhausted.", 
                                eChatType.CT_SpellExpires, eChatLoc.CL_SystemWindow);
                        }

                        player.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Icons);
                        return true;
                    }
                }
            }

            return false;
        }
    }
} 