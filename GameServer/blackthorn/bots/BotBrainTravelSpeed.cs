using System.Collections.Generic;

namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        private readonly List<(Spell Spell, SpellLine Line)> _travelSpeeds = new();
        private long _nextTravelSpeedCheck;

        private bool HasInstrumentSpeedSong => _bot.ActivePulseSpells.TryGetValue(eSpellType.SpeedEnhancement, out Spell song)
            && song.InstrumentRequirement != 0;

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
                if (spell.InstrumentRequirement != 0 && _bot.FindInstrument(spell.InstrumentRequirement) == null)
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
            if (best.Value.Spell.InstrumentRequirement != 0 && !EquipInstrument(best.Value.Spell.InstrumentRequirement))
                return false;
            Cast(best.Value.Spell, best.Value.Line, _bot);
            LastTactic = $"using {best.Value.Spell.Name} for travel speed";
            return true;
        }

        private bool EquipInstrument(int requirement)
        {
            DOL.Database.DbInventoryItem instrument = _bot.FindInstrument(requirement);
            if (instrument == null)
                return false;
            if (instrument.SlotPosition != (int) eInventorySlot.DistanceWeapon
                && !_bot.Inventory.MoveItem((eInventorySlot) instrument.SlotPosition, eInventorySlot.DistanceWeapon, 1))
                return false;
            if (_bot.ActiveWeaponSlot != eActiveWeaponSlot.Distance)
                _bot.SwitchWeapon(eActiveWeaponSlot.Distance);
            // Combat must be able to draw a weapon immediately, even after a recent idle switch.
            _nextWeaponSwitch = 0;
            return _bot.ActiveWeapon == instrument;
        }
    }
}
