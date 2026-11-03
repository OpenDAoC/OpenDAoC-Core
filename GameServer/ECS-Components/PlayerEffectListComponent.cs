using System.Collections.Generic;
using System.Threading;

namespace DOL.GS
{
    public class PlayerEffectListComponent : EffectListComponent
    {
        private GamePlayer _owner;

        private readonly Dictionary<int, ECSGameEffect> _tooltipIdToEffect = new();  // Dictionary of effects by their tooltip ID.
        private EffectHelper.PlayerUpdate _requestedPlayerUpdates;                   // Player updates requested by the effects, to be sent in the next tick.
        private int _lastUpdateEffectsCount;                                         // Number of effects sent in the last player update, used externally.
        private readonly Lock _playerUpdatesLock = new();

        public PlayerEffectListComponent(GamePlayer owner) : base(owner)
        {
            _owner = owner;
        }

        public override void BeginTick()
        {
            base.BeginTick();
            SendPlayerUpdates();
        }

        public override void RequestPlayerUpdate(EffectHelper.PlayerUpdate playerUpdate)
        {
            lock (_playerUpdatesLock)
            {
                _requestedPlayerUpdates |= playerUpdate;
                ServiceObjectStore.Add(this as EffectListComponent);
            }
        }

        public override ECSGameEffect TryGetEffectByTooltipId(int tooltipId)
        {
            ECSGameEffect effect;

            lock (_effectsLock)
            {
                _tooltipIdToEffect.TryGetValue(tooltipId, out effect);
            }

            return effect;
        }

        protected override void MapTooltipIdToEffect(ECSGameEffect effect)
        {
            // `_effectsLock` is expected to be acquired already.
            _tooltipIdToEffect[effect.TooltipId] = effect;
        }

        protected override void UnmapTooltipIdToEffect(ECSGameEffect effect)
        {
            // `_effectsLock` is expected to be acquired already.
            _tooltipIdToEffect.Remove(effect.TooltipId);
        }

        // Clears every game effect icon currently shown on the client. Used when the player disables the buff bar.
        public void ClearClientIcons()
        {
            _owner.Out.SendClearAllIcons(ref _lastUpdateEffectsCount);
        }

        // Re-sends every active effect to the client, catching it up on anything missed while suppressed. Used when
        // the player re-enables the buff bar, so `HideGameEffectIcons` must already be cleared - the packet layer
        // drops icon updates while it is set.
        public void RefreshClientIcons()
        {
            _owner.Out.SendUpdateIcons(ref _lastUpdateEffectsCount, forced: true);
        }

        private void SendPlayerUpdates()
        {
            if (_requestedPlayerUpdates is EffectHelper.PlayerUpdate.None)
                return;

            EffectHelper.PlayerUpdate requestedUpdates;

            lock (_playerUpdatesLock)
            {
                if (_requestedPlayerUpdates is EffectHelper.PlayerUpdate.None)
                    return;

                requestedUpdates = _requestedPlayerUpdates;
                _requestedPlayerUpdates = EffectHelper.PlayerUpdate.None;
            }

            if (_owner.ObjectState is GameObject.eObjectState.Deleted)
                return;

            if ((requestedUpdates & EffectHelper.PlayerUpdate.Icons) != 0)
            {
                _owner.Group?.UpdateMemberIcons(_owner, false);

                // The packet layer drops this when the player has suppressed the buff bar; the launcher mirror below
                // is unaffected.
                _owner.Out.SendUpdateIcons(ref _lastUpdateEffectsCount);

                // Mirrors the same icon list to the launcher. Runs after the packet so it can never affect it.
                if (_owner is BTPlayer btPlayer)
                    btPlayer.StatusEffectPublisher.Publish();
            }

            if ((requestedUpdates & EffectHelper.PlayerUpdate.Stats) != 0)
                _owner.Out.SendCharStatsUpdate();

            if ((requestedUpdates & EffectHelper.PlayerUpdate.Resists) != 0)
                _owner.Out.SendCharResistsUpdate();

            if ((requestedUpdates & EffectHelper.PlayerUpdate.WeaponArmor) != 0)
                _owner.Out.SendUpdateWeaponAndArmorStats();

            if ((requestedUpdates & EffectHelper.PlayerUpdate.Encumbrance) != 0)
                _owner.UpdateEncumbrance();

            if ((requestedUpdates & EffectHelper.PlayerUpdate.Concentration) != 0)
                _owner.Out.SendConcentrationList();

            if ((requestedUpdates & EffectHelper.PlayerUpdate.PetWindow) != 0)
                _owner.ControlledBrain?.UpdatePetWindow();

            if ((requestedUpdates & EffectHelper.PlayerUpdate.GroupWindow) != 0)
                _owner.Group?.UpdateMember(_owner, false);
        }
    }
}
