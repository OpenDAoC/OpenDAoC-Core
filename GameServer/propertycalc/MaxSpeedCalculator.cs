using System;
using DOL.AI.Brain;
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
            bool hasSpeedOfSound = living.effectListComponent.ContainsEffectForEffectType(eEffect.SpeedOfSound);

            // Hard CC check. Speed of Sound ignores it.
            if (!hasSpeedOfSound && living.IsCrowdControlled)
                return 0;

            double speedIncrease = 1.0;

            // Speed of Sound ignores other movement speed buffs and debuffs (including roots), but doesn't give any speed increase if the entity is stealthed.
            if (!hasSpeedOfSound)
                speedIncrease = living.BuffBonusMultCategory1.Get((int) property);
            else if (!living.IsStealthed)
                speedIncrease = SPEED4;

            // [BT] @Zyfrig/boulderling: not intended to add that, named npcs should have the same speed logic like normal npcs
            //if (living is GameNPC { IsNamed: true })
            //    return (int) Math.Round(GamePlayer.PLAYER_BASE_SPEED * SPRINT * 0.9 * Math.Min(1.0, speedIncrease));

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
                    // GetAbility matches on the exact runtime type, and both 'Mastery of Stealth' and
                    // 'AtlasOF_MasteryOfStealth' are backed by MasteryOfStealthAbility. Asking for a derived
                    // type here returns null and silently drops the bonus.
                    MasteryOfStealthAbility mos = player.GetAbility<MasteryOfStealthAbility>();
                    //GameSpellEffect bloodrage = SpellHandler.FindEffectOnTarget(player, "BloodRage");
                    //VanishEffect vanish = player.EffectList.GetOfType<VanishEffect>();
                    double stealthSpec = player.GetModifiedSpecLevel(Specs.Stealth);

                    if (stealthSpec > player.LevelToUse)
                        stealthSpec = player.LevelToUse;

                    speedIncrease *= 0.3 + (stealthSpec + 10) * 0.3 / (player.LevelToUse + 10);

                    //if (vanish != null)
                    //    speed *= vanish.SpeedBonus;

                    if (mos != null)
                        speedIncrease *= 1 + mos.GetAmountForLevel(mos.Level) / 100.0;

                    //if (bloodrage != null)
                    //    speed *= 1 + (bloodrage.Spell.Value * 0.01); // 25 * 0.01 = 0.25 (a.k 25%) value should be 25.5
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
                        // Increase the pet's speed to match its owner's (using mount speed if applicable) when both are out of combat
                        if (!living.InCombat && !owner.InCombat)
                        {
                            GamePlayer playerOwner = brain.GetPlayerOwner();

                            if (playerOwner != null)
                            {
                                GameNPC steed = playerOwner.Steed;

                                if (steed != null)
                                    owner = steed;
                            }

                            // Only increase the pet's speed, never decrease it, so take the max of the two.
                            // Overwrite whatever speed bonuses the pet has at this point.
                            maxSpeedBase = Math.Max(maxSpeedBase, owner.MaxSpeedBase);
                        }

                        // A pet following its owner moves at sprint speed (+30%),
                        // even in combat (This behavior has been confirmed on Uthgard for Necromancer and Cabalist pets),
                        // even if the catch up mechanic applies (to ensure it stays within the catch up radius).
                        speedIncrease *= SPRINT;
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
