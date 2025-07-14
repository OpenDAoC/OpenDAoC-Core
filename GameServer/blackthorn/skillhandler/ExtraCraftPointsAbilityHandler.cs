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
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.GS.Effects;
using log4net;
using DOL.Language;

namespace DOL.GS.SkillHandler
{
    /// <summary>
    /// Handler for Extra Craft Points Ability
    /// </summary>
    [SkillHandlerAttribute("ExtraCraftPoints")]
    public class ExtraCraftPointsAbilityHandler : IAbilityActionHandler
    {
        /// <summary>
        /// Defines a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// The effect duration in milliseconds (1 hour)
        /// </summary>
        public const int DURATION = 3600 * 1000 * 10;

        /// <summary>
        /// Execute the ability
        /// </summary>
        /// <param name="ab">The ability executed</param>
        /// <param name="player">The player that used the ability</param>
        public void Execute(Ability ab, GamePlayer player)
        {
            if (player == null)
            {
                if (log.IsWarnEnabled)
                    log.Warn("Could not retrieve player in ExtraCraftPointsAbilityHandler.");
                return;
            }

            // This method is not intended to be called directly by players
            // It should only be called by NPCs or systems that want to grant the effect
            log.Warn($"ExtraCraftPointsAbilityHandler.Execute called directly by player {player.Name}. This should not happen.");
        }

        /// <summary>
        /// Grants extra craft points effect to a player for a specific skill
        /// </summary>
        /// <param name="player">The player to grant the effect to</param>
        /// <param name="skill">The crafting skill to enhance</param>
        /// <param name="charges">Number of charges (crafts) to grant</param>
        /// <param name="iconId">Icon ID for the effect</param>
        /// <param name="duration">Duration of the effect in milliseconds</param>
        public static void GrantExtraCraftPoints(GamePlayer player, eCraftingSkill skill, int charges, ushort iconId, int duration = DURATION)
        {
            if (player == null)
            {
                log.Warn("Could not retrieve player in GrantExtraCraftPoin ts.");
                return;
            }

            // Check for existing extra craft points effect for this skill
            var existingEffects = player.effectListComponent.GetAbilityEffects(eEffect.ExtraCraftPoints);
            foreach (var effect in existingEffects)
            {
                if (effect is ExtraCraftPointsECSAbilityEffect craftEffect && craftEffect.CraftingSkill == skill)
                {
                    // Add charges to existing effect
                    craftEffect.RemainingCharges += charges;
                    
                    // Refresh the duration if the new duration is longer
                    long newExpireTick = GameLoop.GameLoopTime + duration;
                    if (newExpireTick > craftEffect.ExpireTick)
                    {
                        craftEffect.ExpireTick = newExpireTick;
                    }
                    
                    // Update the effect display
                    player.effectListComponent.RequestPlayerUpdate(EffectService.PlayerUpdate.ICONS);
                    
                    string skillName = ExtraCraftPointsECSAbilityEffect.GetCraftingSkillName(skill);
                    player.Out.SendMessage($"Your {skillName} enhancement has been refreshed! You now have {craftEffect.RemainingCharges} charges remaining.", 
                        eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
                    return;
                }
            }

            // No existing effect found, create a new one
            new ExtraCraftPointsECSAbilityEffect(
                new ECSGameEffectInitParams(player, duration, 1, null),
                skill,
                charges,
                iconId
            );
        }
    }
} 