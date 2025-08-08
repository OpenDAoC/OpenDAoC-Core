using System;
using System.Linq;
using DOL.AI.Brain;
using DOL.GS.Effects;
using DOL.GS.RealmAbilities;

namespace DOL.GS.PropertyCalc
{
    /// <summary>
    /// The Max Speed calculator
    /// BuffBonusCategory1 unused
    /// BuffBonusCategory2 unused
    /// BuffBonusCategory3 unused
    /// BuffBonusCategory4 unused
    /// BuffBonusMultCategory1 used for all multiplicative speed bonuses
    /// </summary>
    [PropertyCalculator(eProperty.MaxSpeed)]
    public class MaxSpeedCalculator : PropertyCalculator
    {
        public const double SPEED1 = 1.44;
        public const double SPEED2 = 1.59;
        public const double SPEED3 = 1.74;
        public const double SPEED4 = 1.89;
        public const double SPEED5 = 2.04;
        private const double SPRINT = 1.3;

        public override int CalcValue(GameLiving living, eProperty property)
        {
            if ((living.IsMezzed || living.IsStunned) && living.effectListComponent.GetEffects().FirstOrDefault(x => x.GetType() == typeof(SpeedOfSoundECSEffect)) == null)
                return 0;

            double speedIncrease = living.BuffBonusMultCategory1.Get((int)property);
            double maxSpeedBase = living.MaxSpeedBase;

            if (living is GamePlayer player)
            {
                // Since Dark Age of Camelot's launch, we have heard continuous feedback from our community about the movement speed in our game. The concerns over how slow
                // our movement is has continued to grow as we have added more and more areas in which to travel. Because we believe these concerns are valid, we have decided
                // to make a long requested change to the game, enhancing the movement speed of all players who are out of combat. This new run state allows the player to move
                // faster than normal run speed, provided that the player is not in any form of combat. Along with this change, we have slightly increased the speed of all
                // secondary speed buffs (see below for details). Both of these changes are noticeable but will not impinge upon the supremacy of the primary speed buffs available
                // to the Bard, Skald and Minstrel.
                // - The new run speed does not work if the player is in any form of combat. All combat timers must also be expired.
                // - The new run speed will not stack with any other run speed spell or ability, except for Sprint.
                // - Pets that are not in combat have also received the new run speed, only when they are following, to allow them to keep up with their owners.

                double horseSpeed = player.IsOnHorse ? player.ActiveHorse.Speed * 0.01 : 1.0;

                if (speedIncrease > horseSpeed)
                    horseSpeed = 1.0;

                if (ServerProperties.Properties.ENABLE_PVE_SPEED)
                {
                    // OF zones technically aren't in a RvR region.
                    if (speedIncrease == 1 && !player.InCombat && !player.IsStealthed && !player.CurrentRegion.IsRvR && !player.CurrentZone.IsRvR)
                        speedIncrease *= 1.25; // New run speed is 125% when no buff.
                }

                if (player.IsEncumbered && player.Client.Account.PrivLevel == 1 && ServerProperties.Properties.ENABLE_ENCUMBERANCE_SPEED_LOSS)
                {
                    speedIncrease *= player.MaxSpeedModifierFromEncumbrance;

                    if (speedIncrease <= 0)
                        speedIncrease = 0;
                }

                if (player.IsStealthed && player.Client.Account.PrivLevel == 1)
                {
                    AtlasOF_MasteryOfStealth mos = player.GetAbility<AtlasOF_MasteryOfStealth>();
                    //GameSpellEffect bloodrage = SpellHandler.FindEffectOnTarget(player, "BloodRage");
                    //VanishEffect vanish = player.EffectList.GetOfType<VanishEffect>();
                    double stealthSpec = player.GetModifiedSpecLevel(Specs.Stealth);

                    if (stealthSpec > player.LevelToUse)
                        stealthSpec = player.LevelToUse;

                    speedIncrease *= 0.3 + (stealthSpec + 10) * 0.3 / (player.Level + 10);

                    //if (vanish != null)
                    //    speed *= vanish.SpeedBonus;

                    if (mos != null)
                        speedIncrease *= 1 + mos.GetAmountForLevel(mos.Level) / 100.0;

                    //if (bloodrage != null)
                    //    speed *= 1 + (bloodrage.Spell.Value * 0.01); // 25 * 0.01 = 0.25 (a.k 25%) value should be 25.5

                    if (player.effectListComponent.ContainsEffectForEffectType(eEffect.ShadowRun))
                        speedIncrease *= 2;
                }

                if (GameRelic.IsPlayerCarryingRelic(player))
                {
                    if (speedIncrease > 1.0)
                        speedIncrease = 1.0;

                    horseSpeed = 1.0;
                }

                if (player.IsSprinting)
                    speedIncrease *= SPRINT;

                speedIncrease *= horseSpeed;
            }
            else if (living is GameNPC npc)
            {
                // Special handling for pets.
                if (npc.Brain is IControlledBrain brain)
                {
                    GameLiving owner = brain.Owner;

                    if (owner != null && owner == brain.Body.FollowTarget)
                    {
                        // A pet following its owner always moves at at least its own sprint speed, even in combat (this should probably ignore Severing the Tether).
                        // This behavior has been confirmed on Uthgard for Necromancer and Cabalist pets.
                        // When out of combat, we use the mount speed if any, or we increase the pet's base speed to match its owner's, multiplied by any speed increase.
                        if (living.InCombat)
                            speedIncrease *= SPRINT;
                        else
                        {
                            GamePlayer playerOwner = brain.GetPlayerOwner();

                            if (playerOwner != null)
                            {
                                owner = playerOwner;
                                GameNPC steed = playerOwner.Steed;

                                if (steed != null)
                                    return steed.MaxSpeed; // Bypasses low health speed reduction.
                            }

                            if (owner.MaxSpeedBase > maxSpeedBase)
                                maxSpeedBase = owner.MaxSpeedBase;

                            double ownerSpeedAdjust = (double) owner.MaxSpeed / owner.MaxSpeedBase;

                            if (ownerSpeedAdjust > 1.0)
                                speedIncrease *= ownerSpeedAdjust;
                        }
                    }
                }

                double healthPercent = living.Health / (double) living.MaxHealth;

                if (healthPercent < 0.33)
                    speedIncrease *= 0.2 + healthPercent * (0.8 / 0.33); // 33% HP = full speed, 0% HP = 20% speed
            }

            return (int) Math.Round(maxSpeedBase * speedIncrease);
        }
    }
}
