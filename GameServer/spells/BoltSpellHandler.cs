using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.Bolt)]
    public class BoltSpellHandler : SpellHandler
    {
        private bool _combatBlock;

        public override string ShortDescription => $"A magical bolt shoots toward the target, exploding on impact for {Spell.Damage} {Spell.DamageTypeToString()} damage{GetFrequencyAndDurationSuffix()}. Can be blocked.";

        public BoltSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public override void FinishSpellCast(GameLiving target)
        {
            Caster.Mana -= PowerCost(target);
            base.FinishSpellCast(target);
        }

        public override bool StartSpell(GameLiving target)
        {
            foreach (GameLiving livingTarget in SelectTargets(target))
            {
                if (Spell.Target is eSpellTarget.CONE || (Spell.Target is eSpellTarget.ENEMY && Spell.IsPBAoE))
                {
                    if (!Caster.castingComponent.StartEndOfCastLosCheck(livingTarget, this))
                        LaunchBolt(target);
                }
                else
                    LaunchBolt(livingTarget);
            }

            return true;
        }

        public override void OnDirectEffect(GameLiving target)
        {
            if (target.CurrentRegionID != Caster.CurrentRegionID)
                return;

            if (target.ObjectState != GameObject.eObjectState.Active)
                return;

            if (!target.IsAlive)
                return;

            AttackData ad = CalculateDamageToTarget(target);

            SendDamageMessages(ad);
            MessageToLiving(target, Spell.Message1, eChatType.CT_Spell); // "A bolt of runic energy hits you!"
            Message.SystemToArea(target, Util.MakeSentence(Spell.Message2, target.GetName(0, true)), eChatType.CT_System, target, Caster); // "{0} is hit by a bolt of runic energy!"

            // Don't send a blocking animation even if the spell gets blocked. Otherwise it will also play a punching animation on the caster.
            DamageTarget(ad, false, 0x14);
            target.StartInterruptTimer(target.SpellInterruptDuration, ad.AttackType, Caster);
        }

        public override double ModifyDamageWithTargetResist(AttackData ad, double damage)
        {
            // Modify half of the damage using magic resists. The other half is modified by the target's armor, or discarded if the target blocks.
            // Resources indicate that resistances aren't applied on the physical part of the damage.
            double halfBaseDamage = damage * 0.5;
            damage = base.ModifyDamageWithTargetResist(ad, halfBaseDamage);

            if (!ad.Target.attackComponent.CheckBlock(null, ad) || ad.Target.attackComponent.CheckGuard(null, ad, false))
            {
                // This is normally set in 'AttackComponent.CalculateEnemyAttackResult', but we don't call it.
                if (ad.Target is GamePlayer playerTarget)
                    ad.ArmorHitLocation = playerTarget.CalculateArmorHitLocation(ad);

                // We need a fake weapon skill for the target's armor to have something to be compared with.
                // Since 'damage' is already modified by intelligence, power relics, spell variance, and everything else; we can use a constant only modified by the caster's level.
                // [BT] Lowered from 2.5 to 1.75.
                double weaponSkill = Caster.LevelToUse * 1.75;
                double targetArmor = AttackComponent.CalculateTargetArmor(ad.Target, ad.ArmorHitLocation, out _, out _);
                damage += weaponSkill / targetArmor * halfBaseDamage;
            }
            else
            {
                ad.AttackResult = eAttackResult.Blocked;
                MessageToLiving(ad.Target, $"You partially block {Caster.GetName(0, false)}'s spell!", eChatType.CT_Action);
                MessageToCaster($"{ad.Target.GetName(0, true)} blocks!", eChatType.CT_YouHit);
            }

            return damage;
        }

        public override double CalculateToHitChance(GameLiving target)
        {
            double hitChance = base.CalculateToHitChance(target);
            int distance = Caster.GetDistanceTo(target);

            // [BT] hit more reliably at long range.
            // Adds 1 hit chance every 25 above 1375.
            if (distance > 1375)
                hitChance += (distance - 1375) / 25.0;

            if (Caster is GamePlayer && target is GamePlayer && target.InCombat)
            {
                // 200 unit range restriction added in 1.84.
                // Kept for OpenDAoC to make bolts a little friendlier.
                // However, instead of filtering the attackers by distance, we use the melee attacker count.
                // Each attacker removes 20% chance to hit.
                int meleeAttackerCount = target.attackComponent.AttackerTracker.MeleeCount;

                if (meleeAttackerCount > 0)
                {
                    _combatBlock = true;
                    hitChance -= 20 * meleeAttackerCount;
                }
            }

            // Use defense bonus from last executed style if any.
            AttackData targetAD = target.attackComponent.attackAction.LastAttackData;

            if (targetAD?.AttackResult == eAttackResult.HitStyle && targetAD.Style != null)
                hitChance -= targetAD.Style.BonusToDefense;

            return hitChance;
        }

        public override void SendSpellResistAnimation(GameLiving target)
        {
            // Allowing an animation to be played here would show a second bolt.
            return;
        }

        public override void SendSpellResistMessages(GameLiving target)
        {
            if (_combatBlock)
            {
                MessageToCaster($"{target.Name} is in combat and your bolt misses!", eChatType.CT_YouHit);
                _combatBlock = false; // One spell handler can launch multiple bolts, so it needs to be reset (checked one at a time).
            }
            else
                MessageToCaster($"You miss!", eChatType.CT_YouHit);

            MessageToLiving(target, Caster.GetName(0, false) + " missed!", eChatType.CT_Action);
        }

        public void BaseStartSpell(GameLiving target)
        {
            base.StartSpell(target);
        }

        public override List<GameLiving> SelectTargets(GameObject castTarget)
        {
            // A bolt can remain in-flight after the caster dies. Bypass IsAllowedToAttack, which blocks
            // attacks from dead entities, so the in-flight bolt can still deal damage to a valid target.
            if (!Caster.IsAlive)
            {
                List<GameLiving> list = GameLoop.GetListForTick<GameLiving>();

                if (castTarget is GameLiving target && target.IsAlive && target.ObjectState is GameObject.eObjectState.Active && !target.HasAbility("DamageImmunity"))
                    list.Add(target);

                return list;
            }

            return base.SelectTargets(castTarget);
        }

        public override void OnEndOfCastLosCheck(GameLiving target, LosCheckResponse response)
        {
            if (response is LosCheckResponse.True)
                LaunchBolt(target);
        }

        private void LaunchBolt(GameLiving target)
        {
            int ticksToTarget = Caster.GetDistanceTo(target) * 1000 / 850; // 850 units per second.
            int delay = 1 + ticksToTarget / 100;

            foreach (GamePlayer playerInRadius in target.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                playerInRadius.Out.SendSpellEffectAnimation(Caster, target, m_spell.ClientEffect, (ushort) delay, false, 1);

            _ = new BoltOnTargetTimer(target, this, ticksToTarget);
        }

        protected class BoltOnTargetTimer
        {
            private GameLiving _target;
            private BoltSpellHandler _spellHandler;

            public BoltOnTargetTimer(GameLiving target, BoltSpellHandler spellHandler, int ticksToTarget)
            {
                _target = target;
                _spellHandler = spellHandler;
                new ECSGameTimer(_spellHandler.Caster, new ECSGameTimer.ECSTimerCallback(Tick), ticksToTarget);
            }

            private int Tick(ECSGameTimer timer)
            {
                _spellHandler.BaseStartSpell(_target);
                return 0;
            }
        }
    }
}
