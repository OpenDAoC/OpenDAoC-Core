using System;
using DOL.GS.Spells;

namespace DOL.GS
{
    public class DamageOverTimeECSGameEffect : ECSGameSpellEffect
    {
        public DamageOverTimeECSGameEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            // Tick here if the effect hasn't ticked yet.
            // This allows two poisons to do damage when being applied during the same server tick.
            // Otherwise, only one will call `OnEffectPulse`.
            if (SpellHandler is not DoTSpellHandler dotHandler || !dotHandler.IsFirstTick(Owner))
                return;

            OnEffectPulse();
            NextTick += PulseFreq;
        }

        public override void OnStopEffect()
        {
            // "Your mental agony fades."
            // "{0}'s mental agony fades."
            OnEffectExpiresMsg(true, false, true);
        }

        public override void OnEffectPulse()
        {
            if (!Owner.IsAlive)
                Stop();

            if (SpellHandler is not DoTSpellHandler dotHandler)
                return;

            // "Searing pain fills your mind!"
            // "{0} is wracked with pain!"
            if (OwnerPlayer != null)
                OnEffectStartsMsg(true, false, true);

            dotHandler.OnDirectEffect(Owner);
            FinalizeEffectPulse();
        }

        protected void FinalizeEffectPulse()
        {
            // DoTs subsequent ticks set `AttackData.CausesCombat` to false, but we need them to keep the victim (and only the victim) in combat.
            // The only exception is if the attacker is dead or died during this effect. This will allow restealthing.
            // This won't work as intended if the attacker is a NPC that respawned.
            if (SpellHandler.Caster is GamePlayer playerCaster)
            {
                if (StartTick < playerCaster.DeathTick)
                    return;
            }
            else if (!SpellHandler.Caster.IsAlive)
                return;

            if (Owner.Realm == 0 || SpellHandler.Caster.Realm == 0)
                Owner.LastAttackTickPvE = GameLoop.GameLoopTime;
            else
                Owner.LastAttackTickPvP = GameLoop.GameLoopTime;

            // NPCs interrupt with every DoT tick.
            // Corporeal Disintegration also interrupts on every tick regardless of caster type.
            if (SpellHandler.Caster is GameNPC || SpellHandler.Spell.Name == "Corporeal Disintegration")
                Owner.StartInterruptTimer(SpellHandler.Caster.SpellInterruptDuration, AttackData.eAttackType.Spell, SpellHandler.Caster);
        }
    }
}
