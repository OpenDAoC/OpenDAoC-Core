using System.Collections.Generic;

namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        private readonly List<(Spell Spell, SpellLine Line)> _travelSpeeds = new();
        private long _nextTravelSpeedCheck;

        // Run before travel/following can consume the think. Songs and concentration speed
        // deliberately bypass the ordinary long-duration buff filter.
        private bool TryTravelSpeed(long now)
        {
            if (_travelSpeeds.Count == 0 || now < _nextTravelSpeedCheck || _bot.InCombat
                || Fighting || _bot.IsCasting || _bot.IsStealthed)
                return false;
            _nextTravelSpeedCheck = now + BuffCheckMilliseconds;

            // Pressing an active pulsing spell again cancels it. Keep its source running
            // even when combat has temporarily suppressed the speed effect on recipients.
            if (_bot.ActivePulseSpells.ContainsKey(eSpellType.SpeedEnhancement))
                return false;

            (Spell Spell, SpellLine Line)? best = null;
            foreach ((Spell spell, SpellLine line) in _travelSpeeds)
            {
                if (spell.Value <= 0 || !CanAfford(spell) || spell.IsFocus
                    || (best.HasValue && spell.Value <= best.Value.Spell.Value))
                    continue;
                // Instrument songs still require the appropriate instrument to be wielded.
                if (spell.InstrumentRequirement != 0
                    && (_bot.ActiveWeapon is not { Object_Type: (int) eObjectType.Instrument } instrument
                        || (instrument.DPS_AF != 4 && instrument.DPS_AF != spell.InstrumentRequirement)))
                    continue;
                best = (spell, line);
            }
            if (!best.HasValue)
                return false;

            foreach (ECSGameSpellEffect effect in _bot.effectListComponent.GetSpellEffects(eEffect.MovementSpeedBuff))
            {
                // A stopped chant can leave its last pulse on us for a few seconds.
                // That lingering child effect must not prevent restarting the source.
                if (best.Value.Spell.IsPulsing && effect.SpellHandler?.Caster == _bot
                    && effect.SpellHandler.Spell.IsPulsing)
                    continue;
                if (effect.IsActive && effect.SpellHandler?.Spell.Value >= best.Value.Spell.Value)
                    return false;
            }

            StopMoving();
            Cast(best.Value.Spell, best.Value.Line, _bot);
            LastTactic = $"using {best.Value.Spell.Name} for travel speed";
            return true;
        }
    }
}
