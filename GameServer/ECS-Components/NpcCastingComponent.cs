using System.Collections.Generic;
using System.Threading;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.Language;

namespace DOL.GS
{
    public class NpcCastingComponent : CastingComponent, ILosCheckListener
    {
        private readonly GameNPC _npcOwner;
        private readonly Dictionary<GameObject, PendingLosCheck> _spellsWaitingForLosCheck = new();
        private readonly Lock _spellsWaitingForLosCheckLock = new();
        private readonly QueuedCastLosCheckListener _queuedCastLosCheckListener;

        public override SpellHandler QueuedSpellHandler
        {
            get => base.QueuedSpellHandler;
            protected set
            {
                base.QueuedSpellHandler = value;

                if (base.QueuedSpellHandler != null)
                    StartQueuedCastLosCheck();
                else
                    _queuedCastLosCheckListener.StopAndClear();
            }
        }

        public GameLiving LastNegativeLosCheckTarget { get; private set; }
        private bool IsCasterGuardOrImmobile => (_npcOwner is GuardCaster || _npcOwner.MaxSpeedBase == 0)
            && _npcOwner.Brain is not RelicSquadGuardBrain;

        public NpcCastingComponent(GameNPC npcOwner) : base(npcOwner)
        {
            _npcOwner = npcOwner;
            _queuedCastLosCheckListener = new(this);
        }

        protected override bool RequestCastSpellInternal(
            Spell spell,
            SpellLine spellLine,
            ISpellCastingAbilityHandler spellCastingAbilityHandler,
            GameLiving target,
            GamePlayer losChecker,
            bool checkLos)
        {
            if (checkLos && spell.RequiresLosCheck() && target != null && target != Owner && ServerLineOfSight.IsAuthoritative(Owner, target))
            {
                if (ServerLineOfSight.HasLineOfSight(Owner, target))
                    return base.RequestCastSpellInternal(spell, spellLine, spellCastingAbilityHandler, target, losChecker, checkLos);

                OnNoLos(target);
                return false;
            }

            if (losChecker == null)
                return base.RequestCastSpellInternal(spell, spellLine, spellCastingAbilityHandler, target, null, checkLos);

            SpellWaitingForLosCheck spellWaitingForLosCheck = new(spell, spellLine);

            lock (_spellsWaitingForLosCheckLock)
            {
                if (_spellsWaitingForLosCheck.TryGetValue(target, out PendingLosCheck pending))
                    pending.Spells.Add(spellWaitingForLosCheck);
                else
                {
                    // The target can leave the world before the client sends the
                    // response. Observe that lifecycle event so the NPC does not
                    // retain a despawned bot in this dictionary.
                    DOLEventHandler removalHandler = null;
                    removalHandler = (_, sender, _) => RemovePendingLosCheck(sender as GameObject, removalHandler);
                    GameEventMgr.AddHandlerUnique(target, GameObjectEvent.RemoveFromWorld, removalHandler);
                    _spellsWaitingForLosCheck[target] = new PendingLosCheck([spellWaitingForLosCheck], removalHandler);
                }
            }

            // Fake clients cannot answer a client-side LoS packet. Complete that case through
            // the shared handler, but preserve the original packet path for real players.
            if (losChecker is Commands.FakePlayer)
                LosCheckHandler.Request(_npcOwner, target, this, losChecker);
            else
                losChecker.Out.SendLosCheckRequest(_npcOwner, target, this);

            // Consider the NPC is casting until we know it doesn't have LoS against this target.
            // This prevents it from moving while waiting for a LoS check.
            return LastNegativeLosCheckTarget != target;
        }

        protected override GamePlayer GetLosChecker(GameLiving target)
        {
            return _npcOwner.Brain.GetLosChecker(target);
        }

        public override void ClearSpellHandlers()
        {
            // Make sure NPCs don't start casting pending spells after being told to stop.
            List<(GameObject Target, DOLEventHandler Handler)> handlers = null;
            lock (_spellsWaitingForLosCheckLock)
            {
                foreach (KeyValuePair<GameObject, PendingLosCheck> entry in _spellsWaitingForLosCheck)
                    (handlers ??= new()).Add((entry.Key, entry.Value.RemovalHandler));

                _spellsWaitingForLosCheck.Clear();
            }

            if (handlers != null)
                foreach ((GameObject target, DOLEventHandler handler) in handlers)
                    GameEventMgr.RemoveHandler(target, GameObjectEvent.RemoveFromWorld, handler);

            // Don't clear the attack spell queue here.
            if (_npcOwner.Brain is NecromancerPetBrain necromancerPetBrain)
                necromancerPetBrain.ClearSpellQueue();

            LastNegativeLosCheckTarget = null;
            base.ClearSpellHandlers();
        }

        public override void OnOutOfRangeOrNoLos(GameObject target)
        {
            if (QueuedSpellHandler?.Target == target)
                ClearQueuedSpellHandler();

            // Immobile NPCs and caster guards forget about the target.
            if (IsCasterGuardOrImmobile)
            {
                // Keep the target in the aggro list while the NPC is still casting on that target.
                // This ensures that the brain doesn't interfere with spell casting by entering an idle state prematurely.
                if (!_npcOwner.IsCasting || SpellHandler.Target != target)
                    (_npcOwner.Brain as StandardMobBrain)?.RemoveFromAggroList(target as GameLiving);

                return;
            }

            if (_npcOwner.TargetObject == target)
                LastNegativeLosCheckTarget = target as GameLiving;
        }

        public override void OnSpellCast(Spell spell)
        {
            if (!spell.IsHarmful || !spell.IsInstantCast)
                return;

            _npcOwner.ApplyInstantHarmfulSpellDelay();
        }

        public override void PromoteQueuedSpellHandler()
        {
            if (_npcOwner.Brain is StandardMobBrain brain)
            {
                if (brain is NecromancerPetBrain necroBrain)
                    necroBrain.CheckAttackSpellQueue();

                if (QueuedSpellHandler != null)
                {
                   if (!brain.CanSpellStillBeCastOnTarget(QueuedSpellHandler.Spell, QueuedSpellHandler.Target))
                        QueuedSpellHandler = null;
                }
            }

            base.PromoteQueuedSpellHandler();
        }

        protected override void Stop()
        {
            base.Stop();
            _queuedCastLosCheckListener.StopAndClear();
            LastNegativeLosCheckTarget = null;
        }

        public void HandleLosCheckResponse(GamePlayer losChecker, LosCheckResponse response, ushort targetId)
        {
            GameObject target = _npcOwner.CurrentRegion.GetObject(targetId);

            if (target == null)
                return;

            PendingLosCheck pending;
            lock (_spellsWaitingForLosCheckLock)
            {
                if (!_spellsWaitingForLosCheck.Remove(target, out pending))
                    return;
            }

            // The response has consumed this request. Remove the key as well as
            // its values; otherwise every completed check retains its target.
            GameEventMgr.RemoveHandler(target, GameObjectEvent.RemoveFromWorld, pending.RemovalHandler);

            try
            {
                if (response is LosCheckResponse.True)
                {
                    foreach (SpellWaitingForLosCheck spellWaitingForLosCheck in pending.Spells)
                    {
                        Spell spell = spellWaitingForLosCheck.Spell;
                        SpellLine spellLine = spellWaitingForLosCheck.SpellLine;

                        if (spellLine != null && spell != null)
                            base.RequestCastSpellInternal(spell, spellLine, null, target as GameLiving, losChecker, true);
                    }
                }
                else
                    OnNoLos(target);
            }
            finally
            {
                pending.Spells.Clear();
            }
        }

        private void OnNoLos(GameObject target)
        {
            OnOutOfRangeOrNoLos(target);

            if (_npcOwner is NecromancerPet necromancerPet && necromancerPet.Owner is GamePlayer playerOwner)
            {
                string message = LanguageMgr.GetTranslation(playerOwner.Client.Account.Language, "AI.Brain.Necromancer.PetCantSeeTarget", _npcOwner.Name);
                NecromancerPetBrain.MessageToOwner(message, eChatType.CT_SpellResisted, playerOwner);
            }
        }

        private void RemovePendingLosCheck(GameObject target, DOLEventHandler removalHandler)
        {
            if (target == null)
                return;

            lock (_spellsWaitingForLosCheckLock)
            {
                if (!_spellsWaitingForLosCheck.TryGetValue(target, out PendingLosCheck pending) ||
                    pending.RemovalHandler != removalHandler)
                {
                    return;
                }

                _spellsWaitingForLosCheck.Remove(target);
            }

            if (QueuedSpellHandler?.Target == target)
                ClearQueuedSpellHandler();

            if (LastNegativeLosCheckTarget == target)
                LastNegativeLosCheckTarget = null;

            GameEventMgr.RemoveHandler(target, GameObjectEvent.RemoveFromWorld, removalHandler);
        }

        private void StartQueuedCastLosCheck()
        {
            if (_queuedCastLosCheckListener.IsAlive)
            {
                if (_queuedCastLosCheckListener.QueuedSpellHandler == QueuedSpellHandler)
                    return;

                _queuedCastLosCheckListener.StopAndClear();
            }

            if (!QueuedSpellHandler.CheckLos || !QueuedSpellHandler.Spell.RequiresLosCheck())
            {
                QueuedSpellHandler.HasLos = true;
                return;
            }

            GameLiving target = QueuedSpellHandler.Target;

            if (target == null || target == Owner)
            {
                QueuedSpellHandler.HasLos = true;
                return;
            }

            _queuedCastLosCheckListener.QueuedSpellHandler = QueuedSpellHandler;
            _queuedCastLosCheckListener.Start();
        }

        private class QueuedCastLosCheckListener : ECSGameTimerWrapperBase, ILosCheckListener
        {
            public SpellHandler QueuedSpellHandler { get; set; }

            public QueuedCastLosCheckListener(CastingComponent castingComponent) : base(castingComponent.Owner)
            {
                Interval = ServerProperties.Properties.CHECK_LOS_DURING_CAST_MINIMUM_INTERVAL;
            }

            public void HandleLosCheckResponse(GamePlayer player, LosCheckResponse response, ushort targetId)
            {
                if (QueuedSpellHandler == null)
                    return;

                QueuedSpellHandler.HasLos = response is LosCheckResponse.True;
            }

            public void StopAndClear()
            {
                Stop();
                QueuedSpellHandler = null;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (QueuedSpellHandler == null)
                    return 0;

                if (QueuedSpellHandler.Target == null)
                    return 0;

                LosCheckHandler.Request(Owner, QueuedSpellHandler.Target, this, QueuedSpellHandler.LosChecker);
                return Interval;
            }
        }

        private sealed class PendingLosCheck(List<SpellWaitingForLosCheck> spells, DOLEventHandler removalHandler)
        {
            public List<SpellWaitingForLosCheck> Spells { get; } = spells;
            public DOLEventHandler RemovalHandler { get; } = removalHandler;
        }

        private readonly record struct SpellWaitingForLosCheck(Spell Spell, SpellLine SpellLine);
    }
}
