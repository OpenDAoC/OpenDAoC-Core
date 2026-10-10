using System;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.DamageAdd)]
    public class DamageAddSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : AbstractDamageAddSpellHandler(caster, spell, spellLine)
    {
        public override string ShortDescription => $"{TargetPronounCapitalized} melee attacks inflict an additional {FormatDamage()}{GetFrequencyAndDurationSuffix()}.";

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            // Use zone-restricted effect for Lost Soul spells
            if (SpellLine.KeyName == GlobalSpellsLines.Lost_Soul)
                return ECSGameEffectFactory.Create(initParams, static (in i) => new ZoneRestrictedDamageAddECSEffect(i));

            return ECSGameEffectFactory.Create(initParams, static (in i) => new DamageAddECSEffect(i));
        }

        public override void Handle(AttackData attackData, double effectiveness)
        {
            if (!AreArgumentsValid(attackData, out GameLiving attacker, out GameLiving target))
                return;

            double damage = Math.Max(1, CalculateDamage(attackData, target, effectiveness));
            AttackData ad = CreateAttackData(damage, attacker, target);
            attackData.DamageAddDamage += ad.Damage;

            if (ad.Attacker is GameNPC npcAttacker && npcAttacker.Brain is IControlledBrain brain)
            {
                GamePlayer owner = brain.GetPlayerOwner();

                if (owner != null)
                    MessageToLiving(owner, string.Format(LanguageMgr.GetTranslation(owner.Client, "DamageAddAndShield.EventHandlerDA.YourHitFor"), ad.Attacker.Name, target.GetName(0, false), ad.Damage), eChatType.CT_Spell);
            }
            else if (attacker is GamePlayer attackerPlayer)
                MessageToLiving(attacker, string.Format(LanguageMgr.GetTranslation(attackerPlayer.Client, "DamageAddAndShield.EventHandlerDA.YouHitExtra"), target.GetName(0, false), ad.Damage), eChatType.CT_Spell);

            if (target is GamePlayer targetPlayer)
                MessageToLiving(target, string.Format(LanguageMgr.GetTranslation(targetPlayer.Client, "DamageAddAndShield.EventHandlerDA.DamageToYou"), attacker.GetName(0, false), ad.Damage), eChatType.CT_Spell);

            target.OnAttackedByEnemy(ad);
            attacker.DealDamage(ad);

            foreach (GamePlayer player in ad.Attacker.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                player.Out.SendCombatAnimation(null, target, 0, 0, 0, 0, 0x0A, target.HealthPercent);
        }
    }

    [SpellHandler(eSpellType.DamageShield)]
    public class DamageShieldSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : AbstractDamageAddSpellHandler(caster, spell, spellLine)
    {
        public override string ShortDescription => $"{TargetPronounCapitalized} melee attackers receive {FormatDamage()}{GetFrequencyAndDurationSuffix()}.";

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            // Use zone-restricted effect for Lost Soul spells
            if (SpellLine.KeyName == GlobalSpellsLines.Lost_Soul)
                return ECSGameEffectFactory.Create(initParams, static (in i) => new ZoneRestrictedDamageShieldECSEffect(i));

            return ECSGameEffectFactory.Create(initParams, static (in i) => new DamageShieldECSEffect(i));
        }

        public override void Handle(AttackData attackData, double effectiveness)
        {
            // Damage shields only work on melee attacks.
            if (!attackData.IsMeleeAttack)
                return;

            // Swap attacker and target.
            if (!AreArgumentsValid(attackData, out GameLiving target, out GameLiving attacker))
                return;

            double damage = Math.Max(1, CalculateDamage(attackData, target, effectiveness));
            AttackData ad = CreateAttackData(damage, attacker, target);

            if (attacker is GamePlayer playerAttacker)
                MessageToLiving(attacker, string.Format(LanguageMgr.GetTranslation(playerAttacker.Client, "DamageAddAndShield.EventHandlerDS.YouHitFor"), target.GetName(0, false), ad.Damage), eChatType.CT_Spell);
            else if (attacker is GameNPC attackerNpc && attackerNpc.Brain is IControlledBrain brain)
            {
                GamePlayer owner = brain.GetPlayerOwner();

                if (owner != null)
                    MessageToLiving(owner, string.Format(LanguageMgr.GetTranslation(owner.Client, "DamageAddAndShield.EventHandlerDS.YourHitFor"), ad.Attacker.Name, target.GetName(0, false), ad.Damage ), eChatType.CT_Spell);
            }

            target.OnAttackedByEnemy(ad);
            attacker.DealDamage(ad);

            foreach (GamePlayer player in attacker.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                player.Out.SendCombatAnimation(null, target, 0, 0, 0, 0, 0x14, target.HealthPercent);
        }
    }

    public abstract class AbstractDamageAddSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : SingleStatBuff(caster, spell, spellLine)
    {
        public override bool BuffReceivesSpecBonus => true;
        public override eProperty Property1 => eProperty.Undefined; // Not a real property, SingleStatBuff is only implemented to apply buff spec bonus.

        public abstract void Handle(AttackData attackData, double effectiveness);

        public virtual double GetSortDamage(GameLiving attacker)
        {
            return Spell.Damage;
        }

        public override void CalculateDamageVariance(GameLiving target, out double min, out double max)
        {
            min = 0.75;
            max = 1.25;
        }

        protected double CalculateDamage(AttackData attackData, GameLiving target, double effectiveness)
        {
            // How percent-based damage adds should scale isn't very well documented.
            // Based on a couple of logs, it isn't x% of the damage inflicted, nor it is x% of the weapon's DPS.
            // We're doing x% of the base damage inflicted (ignores styles, critical hit, but includes resists).
            // They're also affected by variance.

            double damage;

            if (Spell.Damage > 0)
                damage = Spell.Damage * attackData.GetWeaponAttackSpeed() * 0.001;
            else
                damage = attackData.BaseDamage * (1 * -Spell.Damage * 0.01);

            CalculateDamageVariance(target, out double minVariance, out double maxVariance);
            double variance = minVariance + Util.RandomDoubleIncl() * (maxVariance - minVariance);
            damage *= variance * effectiveness;

            /*
             * 1.58:
             * Damage adds are now clamped to be the maximum possible damage you could have done in a swing
             * rather than the actual damage done (which was subject to randomness).
             * This will allow those classes that have damage-adds but cannot spec in weapons (i.e. clerical classes)
             * to once again be able to use damage-adds to help them solo monsters.
             */

            // To my knowledge, the game doesn't keep track of the maximum possible damage for styled hits,
            // and so the patch notes probably refer to the unstyled damage cap.
            // This mechanic was confirmed to still be used on Live (Jan 2026).
            // Whether it should affect damage shields too is unknown.

            return Math.Min(damage, attackData.BaseDamageCap);
        }

        protected static bool AreArgumentsValid(AttackData attackData, out GameLiving attacker, out GameLiving target)
        {
            attacker = null;
            target = null;

            if (attackData.AttackResult is not eAttackResult.HitUnstyled and not eAttackResult.HitStyle)
                return false;

            target = attackData.Target;

            if (target == null ||
                target.ObjectState is not GameObject.eObjectState.Active ||
                !target.IsAlive ||
                target is GameKeepComponent or GameKeepDoor)
            {
                return false;
            }

            attacker = attackData.Attacker;

            if (attacker == null ||
                attacker.ObjectState is not GameObject.eObjectState.Active ||
                !attacker.IsAlive)
            {
                return false;
            }

            return true;
        }

        protected AttackData CreateAttackData(double damage, GameLiving attacker, GameLiving target)
        {
            return new()
            {
                Attacker = attacker,
                Target = target,
                Damage = (int) damage,
                DamageType = Spell.DamageType,
                SpellHandler = this,
                AttackType = AttackData.eAttackType.Spell,
                AttackResult = eAttackResult.HitUnstyled
            };
        }

        public override void FinishSpellCast(GameLiving target)
        {
            m_caster.Mana -= PowerCost(target);
            base.FinishSpellCast(target);
        }

        protected override int CalculateEffectDuration(GameLiving target)
        {
            double duration = Spell.Duration;
            duration *= 1.0 + m_caster.GetModified(eProperty.SpellDuration) * 0.01;
            return ApplyPotionDurationBonus((int) duration);
        }

        public override void OnEffectStart(GameSpellEffect effect)
        {
            base.OnEffectStart(effect);

            // "Your weapon is blessed by the gods!"
            // "{0}'s weapon glows with the power of the gods!"
            eChatType chatType = eChatType.CT_SpellPulse;

            if (Spell.Pulse == 0)
                chatType = eChatType.CT_Spell;

            bool upperCase = Spell.Message2.StartsWith("{0}");
            MessageToLiving(effect.Owner, Spell.Message1, chatType);
            Message.SystemToArea(effect.Owner, Util.MakeSentence(Spell.Message2, effect.Owner.GetName(0, upperCase)), chatType, effect.Owner);
        }

        public override int OnEffectExpires(GameSpellEffect effect, bool noMessages)
        {
            if (!noMessages && Spell.Pulse == 0)
            {
                // "Your weapon returns to normal."
                // "{0}'s weapon returns to normal."
                bool upperCase = Spell.Message4.StartsWith("{0}");
                MessageToLiving(effect.Owner, Spell.Message3, eChatType.CT_SpellExpires);
                Message.SystemToArea(effect.Owner, Util.MakeSentence(Spell.Message4, effect.Owner.GetName(0, upperCase)), eChatType.CT_SpellExpires, effect.Owner);
            }

            return 0;
        }

        public override int OnRestoredEffectExpires(GameSpellEffect effect, int[] vars, bool noMessages)
        {
            return OnEffectExpires(effect, noMessages);
        }

        public override DbPlayerXEffect GetSavedEffect(GameSpellEffect e)
        {
            DbPlayerXEffect eff = new()
            {
                Var1 = Spell.ID,
                Duration = e.RemainingTime,
                IsHandler = true,
                SpellLine = SpellLine.KeyName
            };

            return eff;
        }

        protected string FormatDamage()
        {
            return Spell.Damage < 0 ? $"{-Spell.Damage}% damage" : $"{Spell.Damage} damage per second";
        }
    }
}
