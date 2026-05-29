using System.Collections.Generic;
using System.Threading;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.PropertyCalc;

public sealed class MultiplicativePropertiesHybrid : IMultiplicativeProperties
{
    private readonly Lock _lock = new();
    private readonly Dictionary<int, PropertyEntry> _properties = new();

    public void Set(int index, ECSGameEffect effect, double value)
    {
        EffectKey key = GetKey(effect);

        lock (_lock)
        {
            if (!_properties.TryGetValue(index, out PropertyEntry entry))
                _properties[index] = entry = new();

            entry.Values[key] = value;
            entry.CalculateCachedValue();
        }
    }

    public void Set(int index, IGameEffect effect, double value)
    {
        EffectKey key = GetKey(effect);

        lock (_lock)
        {
            if (!_properties.TryGetValue(index, out PropertyEntry entry))
                _properties[index] = entry = new();

            entry.Values[key] = value;
            entry.CalculateCachedValue();
        }
    }

    public void Remove(int index, ECSGameEffect effect)
    {
        EffectKey key = GetKey(effect);

        lock (_lock)
        {
            if (!_properties.TryGetValue(index, out PropertyEntry entry))
                return;

            if (!entry.Values.Remove(key))
                return;

            if (entry.Values.Count == 0)
                _properties.Remove(index);
            else
                entry.CalculateCachedValue();
        }
    }

    public void Remove(int index, IGameEffect effect)
    {
        EffectKey key = GetKey(effect);

        lock (_lock)
        {
            if (!_properties.TryGetValue(index, out PropertyEntry entry))
                return;

            if (!entry.Values.Remove(key))
                return;

            if (entry.Values.Count == 0)
                _properties.Remove(index);
            else
                entry.CalculateCachedValue();
        }
    }

    public void SetWithFixedKey(int index, int fixedKeyId, double value)
    {
        EffectKey key = new(EffectKeyType.Fixed, fixedKeyId);

        lock (_lock)
        {
            if (!_properties.TryGetValue(index, out PropertyEntry entry))
                _properties[index] = entry = new();

            entry.Values[key] = value;
            entry.CalculateCachedValue();
        }
    }

    public void RemoveWithFixedKey(int index, int fixedKeyId)
    {
        EffectKey key = new(EffectKeyType.Fixed, fixedKeyId);

        lock (_lock)
        {
            if (!_properties.TryGetValue(index, out PropertyEntry entry))
                return;

            if (!entry.Values.Remove(key))
                return;

            if (entry.Values.Count == 0)
                _properties.Remove(index);
            else
                entry.CalculateCachedValue();
        }
    }

    public double Get(int index)
    {
        lock (_lock)
        {
            return _properties.TryGetValue(index, out PropertyEntry entry) ? entry.CachedValue : 1.0;
        }
    }

    private static EffectKey GetKey(ECSGameEffect effect)
    {
        if (effect.SpellHandler != null)
            return new(EffectKeyType.Spell, effect.SpellHandler.Spell.ID);
        else
            return new(EffectKeyType.Ability, effect.Icon);
    }

    private static EffectKey GetKey(IGameEffect effect)
    {
        return new EffectKey(EffectKeyType.Legacy, effect.Icon);
    }

    private sealed class PropertyEntry
    {
        public double CachedValue { get; private set; } = 1.0;
        public Dictionary<EffectKey, double> Values { get; private set; } = new();

        public void CalculateCachedValue()
        {
            if (Values.Count == 0)
            {
                CachedValue = 1.0;
                return;
            }

            double result = 1.0;

            foreach (double value in Values.Values)
                result *= value;

            CachedValue = result;
        }
    }

    private readonly record struct EffectKey(EffectKeyType Tag, int Id);

    private enum EffectKeyType
    {
        Spell,
        Ability,
        Legacy,
        Fixed
    }
} 
