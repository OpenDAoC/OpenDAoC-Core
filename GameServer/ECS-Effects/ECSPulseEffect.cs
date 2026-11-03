using System.Collections.Generic;
using DOL.GS.Effects;
using DOL.GS.Spells;

namespace DOL.GS
{
    public class ECSPulseEffect : ECSGameSpellEffect, IConcentrationEffect, ITickPooledList<ECSPulseEffect>
    {
        /// <summary>
        /// The name of the owner
        /// </summary>
        public override string OwnerName => $"Pulse: {SpellHandler.Spell.Name}";
        public Dictionary<GameLiving, ECSGameSpellEffect> ChildEffects { get; } = []; // May contain effects that were replaced but still marked as active.

        public ECSPulseEffect(in ECSGameEffectInitParams initParams, int pulseFreq)
            : base (initParams)
        {
            PulseFreq = pulseFreq;
            EffectType = eEffect.Pulse;
            StartTick = GameLoop.GameLoopTime;
            NextTick = pulseFreq + GameLoop.GameLoopTime;
        }

        public override void OnStartEffect()
        {
            Spell spell = SpellHandler.Spell;
            Owner.ActivePulseSpells.AddOrUpdate(spell.SpellType, spell, (x, y) => spell);
        }

        public override void OnStopEffect()
        {
            Spell spell = SpellHandler.Spell;

            // [BT] Make pulsing charm spell start their cooldown on cancel instead of when used.
            if (SpellHandler is CharmSpellHandler charmSpellHandler && spell.IsPulsing)
                charmSpellHandler.DisableSpellAndSpellsOfSameGroup();

            Owner.ActivePulseSpells.TryRemove(SpellHandler.Spell.SpellType, out _);

            if (!SpellHandler.Spell.IsFocus)
                return;

            foreach (var pair in ChildEffects)
            {
                ECSGameSpellEffect effect = pair.Value;

                if (effect.EffectType is eEffect.FocusShield)
                    effect.End();
            }
        }
    }
}
