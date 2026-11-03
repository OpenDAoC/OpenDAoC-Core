using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Spells;
using DOL.GS.Styles;

namespace DOL.GS
{
    public class AttackData
    {
        public GameLiving Attacker { get; set; }
        public GameLiving Target { get; set; }
        public GameLiving OriginalTarget { get; set; } // Non-null if the attack was redirected to a different target.
        public eDamageType DamageType { get; set; }
        public eAttackType AttackType { get; set; } = eAttackType.Unknown;
        public eAttackResult AttackResult { get; set; } = eAttackResult.Any;
        public int Damage { get; set; } // Final damage, already modified by resists and style damage.
        public double BaseDamage { get; set; } // For percent-based damage adds and shields, modified by resists.
        public int StyleDamage { get; set; } // This is for display purpose, it's already added to Damage.
        public double BaseDamageCap { get; set; } // For damage adds and shields.
        public int CriticalDamage { get; set; }
        public int DamageAddDamage { get; set; } // Sum of every damage add this swing triggered. Display only, dealt separately.
        public int CriticalChance { get; set; }
        public DbInventoryItem Weapon { get; set; }
        public int Interval { get; set; }
        public int WeaponAttackSpeed { get; set; } // Attack speed of the weapon used for this attack, snapshotted when the attack was created.
        public Style Style { get; set; }
        public List<ISpellHandler> StyleEffects { get; set; }
        public bool CausesCombat { get; set; } = true;
        public double ParryChance { get; set; }
        public double EvadeChance { get; set; }
        public double BlockChance { get; set; }
        public double MissChance { get; set; }
        public double DefensePenetration { get; set; }
        public eArmorSlot ArmorHitLocation { get; set; } = eArmorSlot.NOTSET;
        public ISpellHandler SpellHandler { get; set; }
        public bool IsSpellResisted { get; set; }
        public int Modifier { get; set; } // Resisted damage.
        public int AnimationId { get; set; }

        // Temporary property set by `AttackComponent.BroadcastAttackMessageToOtherPlayers`.
        // Used by pets in `GameNPC.OnAttackedByEnemy` for convenience.
        public string BroadcastMessage { get; set; }

        public bool IsMeleeAttack => AttackType is eAttackType.MeleeOneHand or eAttackType.MeleeTwoHand or eAttackType.MeleeDualWield or eAttackType.MeleeHandToHand;

        public bool IsHit => AttackResult switch
        {
            eAttackResult.HitUnstyled or
            eAttackResult.HitStyle or
            eAttackResult.Missed or
            eAttackResult.Blocked or
            eAttackResult.Evaded or
            eAttackResult.Fumbled or
            eAttackResult.Parried => true,
            _ => false
        };

        public bool GeneratesAggro => SpellHandler == null || SpellHandler.Spell.SpellType is not eSpellType.Amnesia || IsSpellResisted;

        public AttackData() { }

        public int GetWeaponAttackSpeed()
        {
            // Used by damage adds and shields to calculate the damage based on the weapon's attack speed.
            // The value is snapshotted when the attack is created, so that delayed ranged attacks use the
            // attack speed at the time the projectile was released (which may be affected by Rapid Fire or Critical Shot).
            return WeaponAttackSpeed > 0 ? WeaponAttackSpeed : Attacker.attackComponent.AttackSpeed(Weapon);
        }

        public static eAttackType GetAttackType(DbInventoryItem weapon, WeaponAction action, GameLiving attacker)
        {
            if (action != null)
            {
                if (action.DualWieldMechanic is DualWieldMechanic.Classic)
                    return eAttackType.MeleeDualWield;
                else if (action.DualWieldMechanic is DualWieldMechanic.HandToHand)
                    return eAttackType.MeleeHandToHand;
            }

            if (weapon == null)
                return eAttackType.MeleeOneHand;

            eAttackType attackType = weapon.SlotPosition switch
            {
                Slot.TWOHAND => eAttackType.MeleeTwoHand,
                Slot.RANGED => eAttackType.Ranged,
                _ => eAttackType.MeleeOneHand,
            };

            if (attacker is GamePlayer)
            {
                // This should the only important ones to check.
                if (attackType is eAttackType.MeleeTwoHand)
                {
                    if (weapon.Item_Type is not Slot.TWOHAND)
                        attackType = eAttackType.MeleeOneHand;
                }
                else if (attackType is eAttackType.Ranged)
                {
                    if (weapon.Item_Type is not Slot.RANGED)
                        attackType = eAttackType.MeleeOneHand;
                }
            }

            return attackType;
        }

        public enum eAttackType : byte
        {
            Unknown,
            MeleeOneHand,
            MeleeDualWield,
            MeleeHandToHand,
            MeleeTwoHand,
            Ranged,
            Spell,
            Siege
        }
    }
}
