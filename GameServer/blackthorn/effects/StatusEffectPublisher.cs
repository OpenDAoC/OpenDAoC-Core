using System.Collections.Generic;
using DOL.GS.API.Realtime;

namespace DOL.GS
{
    // Mirrors the effect icon list the game client already receives, but keyed by an id that is stable for the life
    // of an effect instead of by list position, so the launcher can add and drop single icons. This is a read-only
    // observer: it never touches the state the icon packet depends on (NeedsClientUpdate, LastClientIndex).
    public class StatusEffectPublisher
    {
        private readonly Dictionary<ECSGameEffect, TrackedEffect> _tracked = new();
        private readonly List<ECSGameEffect> _removedScratch = new();
        private readonly BTPlayer _owner;
        private int _nextId;
        private int _seq;
        private int _stamp;
        private bool _needsSnapshot = true;

        public StatusEffectPublisher(BTPlayer owner)
        {
            _owner = owner;
        }

        // Called on the game loop whenever the effect list asks for an icon refresh, which covers effects starting,
        // ending, being disabled by a stronger one, and being renewed.
        public void Publish()
        {
            if (!LauncherHubConnectionStore.HasConnectionsForAccount(_owner.Client?.Account?.Name))
            {
                // No launcher listening. Forget what it was told so the next connected publish starts from a snapshot.
                _tracked.Clear();
                _needsSnapshot = true;
                return;
            }

            if (_needsSnapshot)
            {
                SendSnapshot();
                return;
            }

            List<StatusEffectMessage> added = null;
            List<StatusEffectMessage> updated = null;
            List<int> removed = null;

            _stamp++;

            foreach (ECSGameEffect effect in _owner.effectListComponent.GetSortedEffects(static e => e.EffectType is not eEffect.Pulse))
            {
                if (effect.Icon == 0)
                    continue;

                bool isImmunity = IsImmunity(effect);

                if (_tracked.TryGetValue(effect, out TrackedEffect trackedEffect))
                {
                    trackedEffect.Stamp = _stamp;

                    // The launcher counts the remaining time down on its own, so only a renewed effect (new expire
                    // tick) or a changed immunity state is worth a message.
                    if (trackedEffect.ExpireTick == effect.ExpireTick && trackedEffect.IsImmunity == isImmunity)
                        continue;

                    trackedEffect.ExpireTick = effect.ExpireTick;
                    trackedEffect.IsImmunity = isImmunity;

                    updated ??= new List<StatusEffectMessage>();
                    updated.Add(BuildMessage(effect, trackedEffect.Id, isImmunity));
                    continue;
                }

                trackedEffect = new TrackedEffect
                {
                    Id = ++_nextId,
                    ExpireTick = effect.ExpireTick,
                    IsImmunity = isImmunity,
                    Stamp = _stamp
                };
                _tracked[effect] = trackedEffect;

                added ??= new List<StatusEffectMessage>();
                added.Add(BuildMessage(effect, trackedEffect.Id, isImmunity));
            }

            foreach (var pair in _tracked)
            {
                if (pair.Value.Stamp != _stamp)
                    _removedScratch.Add(pair.Key);
            }

            if (_removedScratch.Count > 0)
            {
                removed = new List<int>(_removedScratch.Count);

                for (int i = 0; i < _removedScratch.Count; i++)
                {
                    ECSGameEffect effect = _removedScratch[i];
                    removed.Add(_tracked[effect].Id);
                    _tracked.Remove(effect);
                }

                _removedScratch.Clear();
            }

            if (added == null && updated == null && removed == null)
                return;

            _owner.WebSocket?.SendStatusEffectsChanged(new StatusEffectsChangeMessage
            {
                Seq = ++_seq,
                Added = added,
                Updated = updated,
                Removed = removed
            });
        }

        // Rebuilds tracking from the current effect list and returns the message describing it. Used both for the
        // pushed snapshot and for the resync route, so a client that fetches always lands on a known sequence.
        public StatusEffectsUpdateMessage BuildSnapshot()
        {
            List<StatusEffectMessage> effects = new();

            _stamp++;
            _needsSnapshot = false;

            foreach (ECSGameEffect effect in _owner.effectListComponent.GetSortedEffects(static e => e.EffectType is not eEffect.Pulse))
            {
                if (effect.Icon == 0)
                    continue;

                bool isImmunity = IsImmunity(effect);

                // Keep the id an already tracked effect was sent under, so a resync doesn't renumber live icons.
                if (!_tracked.TryGetValue(effect, out TrackedEffect trackedEffect))
                {
                    trackedEffect = new TrackedEffect { Id = ++_nextId };
                    _tracked[effect] = trackedEffect;
                }

                trackedEffect.ExpireTick = effect.ExpireTick;
                trackedEffect.IsImmunity = isImmunity;
                trackedEffect.Stamp = _stamp;

                effects.Add(BuildMessage(effect, trackedEffect.Id, isImmunity));
            }

            foreach (var pair in _tracked)
            {
                if (pair.Value.Stamp != _stamp)
                    _removedScratch.Add(pair.Key);
            }

            for (int i = 0; i < _removedScratch.Count; i++)
                _tracked.Remove(_removedScratch[i]);

            _removedScratch.Clear();

            return new StatusEffectsUpdateMessage
            {
                Seq = ++_seq,
                Effects = effects
            };
        }

        public void RequestSnapshot()
        {
            _needsSnapshot = true;
        }

        // Resolves an id the launcher was given back to the effect it belongs to. Linear over a list that holds a
        // couple of dozen entries at most, which beats keeping a second dictionary in sync on every change.
        public bool TryGetEffect(int id, out ECSGameEffect effect)
        {
            foreach (var pair in _tracked)
            {
                if (pair.Value.Id == id)
                {
                    effect = pair.Key;
                    return true;
                }
            }

            effect = null;
            return false;
        }

        private void SendSnapshot()
        {
            StatusEffectsUpdateMessage message = BuildSnapshot();
            _owner.WebSocket?.SendStatusEffects(message);
        }

        // Same rule the icon packet uses for its "protected by" flag: a real immunity effect, or an effect suppressed
        // by a stronger one of the same type.
        private static bool IsImmunity(ECSGameEffect effect)
        {
            return effect is ECSImmunityEffect || effect.IsDisabled;
        }

        private static StatusEffectMessage BuildMessage(ECSGameEffect effect, int id, bool isImmunity)
        {
            long remaining = effect.GetRemainingTimeForClient();

            return new StatusEffectMessage
            {
                Id = id,
                Icon = effect.Icon,
                Kind = IconKind.ForEffect(effect),
                Secs = remaining > 0 ? (int) (remaining / 1000) : 0,
                Imm = isImmunity,
                Pos = effect.HasPositiveEffect,
                Tip = effect.TooltipId,
                Name = effect.Name
            };
        }

        private sealed class TrackedEffect
        {
            public int Id;
            public long ExpireTick;
            public bool IsImmunity;
            public int Stamp;
        }
    }
}
