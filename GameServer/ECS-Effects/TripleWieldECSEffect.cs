using System.Collections.Generic;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public class TripleWieldECSGameEffect : ECSGameAbilityEffect
    {
        public override ushort Icon => 475;
        public override string Name => LanguageMgr.GetTranslation(Owner is GamePlayer playerOwner ? playerOwner.Client : null, "Effects.TripleWieldEffect.Name");
        public override bool HasPositiveEffect => true;

        public override List<string> DelveInfo()
        {
            GamePlayer player = Owner as GamePlayer;
            List<string> delveInfo = new(2)
            {
                LanguageMgr.GetTranslation(player?.Client, "Effects.TripleWieldEffect.InfoEffect")
            };

            int seconds = (int)(GetRemainingTimeForClient() / 1000);
            if (seconds > 0)
            {
                delveInfo.Add(" ");
                if (seconds > 60)
                    delveInfo.Add(LanguageMgr.GetTranslation(player?.Client, "Effects.DelveInfo.MinutesRemaining", seconds / 60, (seconds % 60).ToString("00")));
                else
                    delveInfo.Add(LanguageMgr.GetTranslation(player?.Client, "Effects.DelveInfo.SecondsRemaining", seconds));
            }

            return delveInfo;
        }

        public TripleWieldECSGameEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            EffectType = eEffect.TripleWield;
        }

        public override void OnStartEffect()
        {
            foreach (GamePlayer playerInRadius in Owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                playerInRadius.Out.SendSpellEffectAnimation(Owner, Owner, 7102, 0, false, 1);
                playerInRadius.Out.SendSpellCastAnimation(Owner, Icon, 0);
            }
        }

        public override void OnStopEffect() { }

        public void EventHandler(AttackData attackData)
        {
            if (attackData?.Weapon == null || attackData.AttackResult is not eAttackResult.HitUnstyled and not eAttackResult.HitStyle)
                return;

            GameLiving target = attackData.Target;

            if (target == null || target.ObjectState is not GameObject.eObjectState.Active || !target.IsAlive)
                return;

            GameLiving attacker = Owner;

            if (attacker == null || attacker.ObjectState is not GameObject.eObjectState.Active || !attacker.IsAlive)
                return;

            // Calculate damage with variance like damage adds
            int weaponAttackSpeed = attackData.GetWeaponAttackSpeed();
            double baseDamage = attackData.Attacker.WeaponDamage(attackData.Weapon) * weaponAttackSpeed * 0.0005; // 50% of weapon DPS

            // Apply variance (same as damage adds: 0.8 to 1.33)
            double minVariance = 0.8;
            double maxVariance = minVariance * (5 / 3.0);
            double variance = minVariance + Util.RandomDoubleIncl() * (maxVariance - minVariance);

            double damage = baseDamage * variance;
            double damageResisted = damage * target.GetResist(eDamageType.Energy) * -0.01;

            AttackData ad = new()
            {
                Attacker = attacker,
                Target = target,
                Damage = (int) (damage + damageResisted),
                Modifier = (int) damageResisted,
                DamageType = eDamageType.Energy,
                AttackType = AttackData.eAttackType.Spell,
                AttackResult = eAttackResult.HitUnstyled
            };

            if (attacker is GamePlayer playerAttacker)
            {
                playerAttacker.Out.SendMessage(LanguageMgr.GetTranslation(playerAttacker.Client, "Effects.TripleWieldEffect.MBHitsExtraDamage", target.GetName(0, false), ad.Damage), eChatType.CT_Spell, eChatLoc.CL_SystemWindow);

                if (target is GamePlayer playerTarget)
                    playerTarget.Out.SendMessage(LanguageMgr.GetTranslation(playerTarget.Client, "Effects.TripleWieldEffect.XMBExtraDamageToYou", attacker.GetName(0, false), ad.Damage), eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
            }

            target.OnAttackedByEnemy(ad);
            attacker.DealDamage(ad);

            foreach (GamePlayer playerInRadius in ad.Attacker.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                playerInRadius.Out.SendCombatAnimation(null, target, 0, 0, 0, 0, 0x0A, target.HealthPercent);
        }
    }
}
