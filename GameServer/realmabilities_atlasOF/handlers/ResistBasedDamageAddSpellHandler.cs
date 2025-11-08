using DOL.AI.Brain;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.Language;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Damage add spell handler that applies target resists (like Triple Wield)
    /// Used for Rain of Fire, Rain of Ice, and Rain of Annihilation
    /// </summary>
    [SpellHandler(eSpellType.ResistBasedDamageAdd)]
    public class ResistBasedDamageAddSpellHandler : DamageAddSpellHandler
    {
        public ResistBasedDamageAddSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine)
            : base(caster, spell, spellLine) { }

        public override string ShortDescription => $"{TargetPronounCapitalized} melee attacks inflict an additional {Spell.Damage} {Spell.DamageType} damage per second (affected by resists).";

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            return ECSGameEffectFactory.Create(initParams, static (in ECSGameEffectInitParams i) => new AtlasOF_RainOfBaseECSEffect(i));
        }

        public override void Handle(AttackData attackData, double effectiveness)
        {
            if (!AreArgumentsValid(attackData, out GameLiving attacker, out GameLiving target))
                return;

            double damage;

            if (Spell.Damage > 0)
            {
                CalculateDamageVariance(target, out double minVariance, out double maxVariance);
                double variance = minVariance + Util.RandomDoubleIncl() * (maxVariance - minVariance);
                effectiveness *= 1 + Caster.GetModified(eProperty.BuffEffectiveness) * 0.01;
                damage = Spell.Damage * variance * effectiveness * attackData.Interval * 0.001;
            }
            else
                damage = attackData.Damage * Spell.Damage / -100.0;

            // Apply resists similar to Triple Wield
            double damageResisted = damage * target.GetResist(Spell.DamageType) * -0.01;

            AttackData ad = new()
            {
                Attacker = attacker,
                Target = target,
                Damage = (int)(damage + damageResisted),
                Modifier = (int)damageResisted,
                DamageType = Spell.DamageType,
                SpellHandler = this,
                AttackType = AttackData.eAttackType.Spell,
                AttackResult = eAttackResult.HitUnstyled
            };

            if (ad.Attacker is GameNPC {Brain: IControlledBrain brain})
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
}
