using System;
using System.Collections.Generic;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.Language;

namespace DOL.GS
{
    public abstract class ECSGameEffect : IShardedServiceObject<ECSGameEffect>, ITickPooledList<ECSGameEffect>
    {
        private State _state;
        private TransitionalState _transitionalState;
        private Lock _stateLock = new();

        public long ExpireTick;
        public long StartTick;
        public long Duration;
        public long PulseFreq;
        public double Effectiveness;
        public bool Critical;
        public eEffect EffectType;
        public GameLiving Owner;
        public GamePlayer OwnerPlayer;
        public ServiceObjectId ServiceObjectId { get; }
        public long NextTick
        {
            get => ServiceObjectId.NextTickMs;
            set => ServiceObjectId.NextTickMs = value;
        }

        public ISpellHandler SpellHandler { get; protected set; }
        public virtual ushort Icon => SpellHandler != null ? SpellHandler.Spell.Icon : (ushort) 0;
        public virtual ushort TooltipId
        {
            get
            {
                // Workaround for abilities that don't define a tooltip ID.
                // Get it from SpellHandler or default to Icon.
                // Needed for cancel via shift + right click to work. Can cause collisions.

                ushort tooltipId = 0;

                if (SpellHandler != null)
                    tooltipId = (ushort) SpellHandler.Spell.InternalID;

                if (tooltipId == 0)
                    tooltipId = Icon;

                return tooltipId;
            }
        }
        public virtual string Name => "Default Effect Name";
        public virtual string OwnerName => Owner != null ? Owner.Name : string.Empty;
        public virtual bool HasPositiveEffect => false;
        public ImmunityType AppliedImmunityType => !TriggersImmunity ? ImmunityType.None : (Owner is GamePlayer or NecromancerPet ? ImmunityType.Player : ImmunityType.Npc);
        public bool TriggersImmunity { get; set; }
        public int ImmunityDuration { get; protected set; } = 60000;
        public bool IsBeingReplaced { get; set; }       // Used externally to force an effect to be silent (no message, no immunity) when being refreshed.
        public int LastClientIndex { get; set; } = -1;  // Used externally for effect list updates.
        public bool NeedsClientUpdate { get; set; }     // Used externally for effect list updates.
        public bool ShouldBeRegistered => Duration > 0 || PulseFreq > 0;

        // State properties.
        public bool IsActive => _state is State.Active;
        public bool IsDisabled => _state is State.Disabled;
        public bool IsEnded => _state is State.Ended;

        // Transitional state properties.
        public bool CanChangeState => _transitionalState is TransitionalState.None;
        public bool IsStarting => _transitionalState is TransitionalState.Starting;
        public bool IsEnabling => _transitionalState is TransitionalState.Enabling;
        public bool IsDisabling => _transitionalState is TransitionalState.Disabling;
        public bool IsEnding => _transitionalState is TransitionalState.Ending;

        // Actionability properties.
        public bool CanStart => _state is State.None && CanChangeState;
        public virtual bool AllowWhileDead => false;
        public bool CanBeDisabled => IsActive && CanChangeState;
        public bool CanBeEnabled => IsDisabled && CanChangeState;
        public bool CanBeEnded => (IsActive || IsDisabled) && CanChangeState;
        public virtual bool CanBePlayerCanceled => true;

        public ECSGameEffect(in ECSGameEffectInitParams initParams)
        {
            Owner = initParams.Target;
            OwnerPlayer = Owner as GamePlayer;
            ServiceObjectId = ServiceObjectFactory.CreateId(this);
            Duration = initParams.Duration;
            Effectiveness = initParams.Effectiveness;
            EffectType = eEffect.Unknown; // Should be overridden in subclasses.
            ExpireTick = Duration + GameLoop.GameLoopTime;
            StartTick = GameLoop.GameLoopTime;
            SpellHandler = initParams.SpellHandler;
            ImmunityDuration = 60000;
        }

        public virtual long GetNextTick()
        {
            return ExpireTick;
        }

        public bool Start()
        {
            if (!CanStart || (!Owner.IsAlive && !AllowWhileDead))
                return false;

            lock (_stateLock)
            {
                if (!CanStart)
                    return false;

                _transitionalState = TransitionalState.Starting;
            }

            Owner.effectListComponent.ProcessEffect(this);
            return true;
        }

        public virtual bool Enable()
        {
            if (!CanBeEnabled)
                return false;

            lock (_stateLock)
            {
                if (!CanBeEnabled)
                    return false;

                _transitionalState = TransitionalState.Enabling;
            }

            Owner.effectListComponent.ProcessEffect(this);
            return true;
        }

        public bool Disable()
        {
            if (!CanBeDisabled)
                return false;

            lock (_stateLock)
            {
                if (!CanBeDisabled)
                    return false;

                _transitionalState = TransitionalState.Disabling;
            }

            Owner.effectListComponent.ProcessEffect(this);
            return true;
        }

        public bool End(bool playerCanceled = false)
        {
            if (!CanBeEnded)
                return false;

            lock (_stateLock)
            {
                if (!CanBeEnded)
                    return false;

                // Player can't remove negative or immunity effects.
                if (playerCanceled && (!HasPositiveEffect || !CanBePlayerCanceled || this is ECSImmunityEffect))
                {
                    if (Owner is GamePlayer player)
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client, "Effects.GameSpellEffect.CantRemoveEffect"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    return false;
                }

                _transitionalState = TransitionalState.Ending;
            }

            Owner.effectListComponent.ProcessEffect(this);
            return true;
        }

        /// <summary>
        /// Sends Spell messages to all nearby/associated players when an ability/spell/style effect becomes active on a target.
        /// </summary>
        /// <param name="msgTarget">If 'true', the system sends a first-person spell message to the target/owner of the effect.</param>
        /// <param name="msgSelf">If 'true', the system sends a third-person spell message to the caster triggering the effect, regardless of their proximity to the target.</param>
        /// <param name="msgArea">If 'true', the system sends a third-person message to all players within range of the target.</param>
        public void OnEffectStartsMsg(bool msgTarget, bool msgSelf, bool msgArea)
        {
            if (!IsBeingReplaced)
                SendMessages(msgTarget, msgSelf, msgArea, SpellHandler.Spell.Message1, SpellHandler.Spell.Message2, eChatType.CT_Spell);
        }

        /// <summary>
        /// Sends Spell messages to all nearby/associated players when an ability/spell/style effect ends on a target.
        /// </summary>
        /// <param name="msgTarget">If 'true', the system sends a first-person spell message to the target/owner of the effect.</param>
        /// <param name="msgSelf">If 'true', the system sends a third-person spell message to the caster triggering the effect, regardless of their proximity to the target.</param>
        /// <param name="msgArea">If 'true', the system sends a third-person message to all players within range of the target.</param>
        public void OnEffectExpiresMsg(bool msgTarget, bool msgSelf, bool msgArea)
        {
            if (!IsBeingReplaced)
                SendMessages(msgTarget, msgSelf, msgArea, SpellHandler.Spell.Message3, SpellHandler.Spell.Message4, eChatType.CT_SpellExpires);
        }

        public virtual long GetRemainingTimeForClient()
        {
            return Duration > 0 ? ExpireTick - GameLoop.GameLoopTime : 0;
        }

        public virtual bool IsBetterThan(ECSGameEffect effect)
        {
            // Compare spell values first if non 0. This handles DD+snare and DD+debuff spells correctly.
            // This wouldn't handle ablative effects correctly, but those are pre-handled by EffectListComponent.

            double thisSpellValue = SpellHandler.Spell.Value;
            double otherSpellValue = effect.SpellHandler.Spell.Value;

            if (thisSpellValue > 0 && otherSpellValue > 0)
                return thisSpellValue * Effectiveness >= otherSpellValue* effect.Effectiveness;

            double thisSpellDamage = SpellHandler.Spell.Damage;
            double otherSpellDamage = effect.SpellHandler.Spell.Damage;

            return thisSpellDamage * Effectiveness >= otherSpellDamage * effect.Effectiveness;
        }

        public virtual bool IsConcentrationEffect() { return false; }
        public virtual bool ShouldBeAddedToConcentrationList() { return false; }
        public virtual bool ShouldBeRemovedFromConcentrationList() { return false; }
        public virtual void TryApplyImmunity() { }
        public virtual void OnStartEffect() { }
        public virtual void OnStopEffect() { }
        public virtual void OnEffectPulse() { }
        public virtual DbPlayerXEffect GetSavedEffect() { return null; }

        // [BT]
        public virtual List<string> DelveInfo()
        {
            return null;
        }

        public virtual bool FinalizeState(EffectListComponent.AddEffectResult result)
        {
            // Returns true if the effect needs to be started.
            try
            {
                switch (result)
                {
                    case EffectListComponent.AddEffectResult.Added:
                    {
                        _state = State.Active;
                        return true;
                    }
                    case EffectListComponent.AddEffectResult.RenewedActive:
                    {
                        _state = State.Active;
                        return false;
                    }
                    case EffectListComponent.AddEffectResult.Disabled:
                    {
                        _state = State.Disabled;
                        return false;
                    }
                    case EffectListComponent.AddEffectResult.RenewedDisabled:
                    {
                        if (IsDisabled)
                        {
                            _state = State.Active;
                            return true;
                        }
                        else
                        {
                            _state = State.Disabled;
                            return false;
                        }
                    }
                    case EffectListComponent.AddEffectResult.Failed:
                    default:
                        throw new InvalidOperationException($"Unhandled result: {result}.");
                }
            }
            finally
            {
                _transitionalState = TransitionalState.None;
            }
        }

        public bool FinalizeState(EffectListComponent.RemoveEffectResult result)
        {
            // Returns true if the effect needs to be stopped.
            try
            {
                switch (result)
                {
                    case EffectListComponent.RemoveEffectResult.Removed:
                    {
                        bool shouldBeStopped = IsActive;
                        _state = State.Ended;
                        return shouldBeStopped;
                    }
                    case EffectListComponent.RemoveEffectResult.Disabled:
                    {
                        bool shouldBeStopped = IsActive;
                        _state = State.Disabled;
                        return shouldBeStopped;
                    }
                    case EffectListComponent.RemoveEffectResult.Failed:
                    default:
                        throw new InvalidOperationException($"Unhandled result: {result}.");
                }
            }
            finally
            {
                _transitionalState = TransitionalState.None;
            }
        }

        private void SendMessages(bool msgTarget, bool msgSelf, bool msgArea, string firstPersonMessage, string thirdPersonMessage, eChatType chatType)
        {
            // Sends a first-person message directly to the caster's target, if they are a player.
            if (msgTarget && Owner is GamePlayer playerTarget)
                // "You feel more dexterous!"
                ((SpellHandler) SpellHandler).MessageToLiving(playerTarget, firstPersonMessage, chatType);

            GameLiving toExclude = null; // Either the caster or the owner if it's a pet.

            // Sends a third-person message directly to the caster to indicate the spell had landed, regardless of range.
            if (msgSelf && SpellHandler.Caster != Owner)
            {
                ((SpellHandler) SpellHandler).MessageToCaster(Util.MakeSentence(thirdPersonMessage, Owner.GetName(0, true)), chatType);

                if (SpellHandler.Caster is GamePlayer)
                    toExclude = SpellHandler.Caster;
                else if (SpellHandler.Caster is GameNPC pet && pet.Brain is ControlledMobBrain petBrain)
                {
                    GamePlayer playerOwner = petBrain.GetPlayerOwner();

                    if (playerOwner != null)
                        toExclude = playerOwner;
                }
            }

            // Sends a third-person message to all players surrounding the target.
            if (msgArea)
            {
                if (SpellHandler.Caster == Owner && SpellHandler.Caster is GamePlayer)
                    toExclude = SpellHandler.Caster;

                // "{0} looks more agile!"
                Message.SystemToArea(Owner, Util.MakeSentence(thirdPersonMessage, Owner.GetName(0, thirdPersonMessage.StartsWith("{0}"))), chatType, Owner, toExclude);
            }
        }

        public override string ToString()
        {
            return $"Name={Name} Type={EffectType} Start={StartTick} End={ExpireTick} State={_state}|{_transitionalState}";
        }

        public enum ImmunityType
        {
            None,
            Player,     // Player-style immunity. Effects triggering this immunity should not be allowed to be refreshed.
            Npc         // NPC-style immunity, on which diminishing returns may apply.
        }

        private enum State
        {
            None,
            Active,     // Effect is active and applying its benefits/penalties.
            Disabled,   // Effect is temporarily disabled, not applying its benefits/penalties.
            Ended       // Effect has ended and is to be removed.
        }

        private enum TransitionalState
        {
            None,
            Starting,   // Effect is being started.
            Enabling,   // Effect is being enabled, resuming its benefits/penalties and transitioning from disabled to active.
            Disabling,  // Effect is being disabled, pausing its benefits/penalties.
            Ending      // Effect is being ended.
        }
    }
}
