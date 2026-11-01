using DOL.GS.API.Realtime;
using DOL.GS.Spells;

namespace DOL.GS
{
    public static class FloatingUiDamageSources
    {
        public static FloatingUiDamageSource FromAttackData(AttackData ad)
        {
            if (ad is null)
                return FloatingUiDamageSource.Unknown;

            switch (ad.AttackType)
            {
                case AttackData.eAttackType.MeleeOneHand:
                case AttackData.eAttackType.MeleeTwoHand:
                case AttackData.eAttackType.Ranged:
                    return FloatingUiDamageSource.Weapon;
                case AttackData.eAttackType.MeleeDualWield:
                case AttackData.eAttackType.MeleeHandToHand:
                    return IsOffHandAttack(ad) ? FloatingUiDamageSource.OffHandWeapon : FloatingUiDamageSource.Weapon;
                case AttackData.eAttackType.Siege:
                    return FloatingUiDamageSource.Siege;
                case AttackData.eAttackType.Spell:
                    break;
                default:
                    return FloatingUiDamageSource.Unknown;
            }

            ISpellHandler handler = ad.SpellHandler;

            if (handler?.Spell is null)
                return FloatingUiDamageSource.Spell;

            switch (handler.Spell.SpellType)
            {
                case eSpellType.DamageAdd:
                case eSpellType.ResistBasedDamageAdd:
                    return FloatingUiDamageSource.DamageAdd;
                case eSpellType.DamageShield:
                case eSpellType.ABSDamageShield:
                    return FloatingUiDamageSource.DamageShield;
                case eSpellType.DamageOverTime:
                case eSpellType.DamageOverTimeNoVariance:
                case eSpellType.HereticDamageOverTime:
                case eSpellType.StyleBleeding:
                    return FloatingUiDamageSource.DamageOverTime;
            }

            if (handler.SpellLine?.KeyName is GlobalSpellsLines.Item_Effects)
                return FloatingUiDamageSource.Proc;

            return FloatingUiDamageSource.Spell;
        }

        private static bool IsOffHandAttack(AttackData ad)
        {
            return ad.Weapon is not null && ad.Attacker is not null && ad.Weapon == ad.Attacker.ActiveLeftWeapon;
        }
    }
}
