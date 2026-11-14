using System;
using System.Reflection;
using System.Threading;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.Logging;
using ECS.Debug;

namespace DOL.GS
{
    public sealed class EffectService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private ServiceObjectView<ECSGameEffect> _view;

        public static EffectService Instance { get; }

        static EffectService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            ProcessPostedActionsParallel();

            try
            {
                _view = ServiceObjectStore.UpdateAndGetView<ECSGameEffect>(GameLoop.GameLoopTime);
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{nameof(ServiceObjectStore.UpdateAndGetView)} failed. Skipping this tick.", e);

                return;
            }

            GameLoop.ExecuteView(_view, TickInternal);

            if (Diagnostics.CheckServiceObjectCount)
                Diagnostics.PrintServiceObjectCount(ServiceName, ref EntityCount, _view.TotalValidCount);
        }

        private static void TickInternal(ECSGameEffect effect)
        {
            try
            {
                if (Diagnostics.CheckServiceObjectCount)
                    Interlocked.Increment(ref Instance.EntityCount);

                if (!GameServiceUtils.ShouldTick(effect.GetNextTick()))
                    return;

                TickMonitor monitor = new();
                TickEffect(effect);

                if (monitor.IsLongTick(out long elapsedMs))
                {
                    Diagnostics.RecordLongOperation("effect", effect.EffectType.ToString(), elapsedMs, $"{effect.Owner.Name}({effect.Owner.ObjectID})");

                    if (log.IsWarnEnabled)
                        log.Warn($"Long {Instance.ServiceName}.{nameof(TickInternal)} for {effect.Owner.Name}({effect.Owner.ObjectID}) Effect: {effect.EffectType} Time: {elapsedMs}ms");
                }
            }
            catch (Exception e)
            {
                GameServiceUtils.HandleServiceException(e, Instance.ServiceName, effect, effect.Owner);
            }
        }

        private static void TickEffect(ECSGameEffect effect)
        {
            if (effect.IsEnded)
            {
                // When an effect is requested to end, it's removed immediately from the component and marked as ended,
                // but it's only removed from ServiceObjectStore on the next tick.

                // Because EffectService ticks before EffectListComponent,
                // we need to check its state to ensure it wasn't requested to end.
                // Otherwise, pulsing effects may tick on entities that just died (causing them to die again if the effect is a DoT).

                // Removing effects from the store as soon as they're requested to end was attempted, but caused other issues,
                // such as double poison application keeping both effect instances alive, and doesn't exempt from performing this check.
                // See commit 3104fc40059361fcc96d29c4b189770bc6094dad

                effect.ServiceObjectId.Unregister();
                return;
            }

            if (effect.Owner.ObjectState is GameObject.eObjectState.Deleted)
            {
                if (log.IsDebugEnabled)
                    log.Debug($"Discarding effect on deleted owner (Effect: {effect}) (Owner: {effect.Owner})");

                // Attempt to end the effect normally, but always remove it from the store.
                effect.End();
                effect.ServiceObjectId.Unregister();
                return;
            }

            if (effect is ECSGameAbilityEffect abilityEffect)
                TickAbilityEffect(abilityEffect);
            else if (effect is ECSGameSpellEffect spellEffect)
                TickSpellEffect(spellEffect);
        }

        static void TickAbilityEffect(ECSGameAbilityEffect abilityEffect)
        {
            if (abilityEffect.NextTick != 0 && GameServiceUtils.ShouldTick(abilityEffect.NextTick))
            {
                abilityEffect.OnEffectPulse();
                abilityEffect.NextTick += abilityEffect.PulseFreq;
            }

            if (abilityEffect.Duration > 0 && GameServiceUtils.ShouldTick(abilityEffect.ExpireTick))
                abilityEffect.End();
        }

        static void TickSpellEffect(ECSGameSpellEffect spellEffect)
        {
            ISpellHandler spellHandler = spellEffect.SpellHandler;
            Spell spell = spellHandler.Spell;
            GameLiving caster = spellHandler.Caster;
            bool isConcentrationEffect = spellEffect.IsConcentrationEffect() && !spell.IsFocus;

            if (isConcentrationEffect && spellEffect.IsAllowedToPulse)
            {
                TickConcentrationEffect(spellEffect);
                return;
            }

            if (GameServiceUtils.ShouldTick(spellEffect.ExpireTick))
            {
                // A pulse effect cancels its own child effects to prevent them from being cancelled and immediately reapplied.
                // So only cancel them if their source is no longer active.
                if (spellHandler.PulseEffect?.IsActive != true)
                {
                    spellEffect.End();
                    return;
                }
            }

            // Make sure the effect actually has a next tick scheduled since some spells are marked as pulsing but actually don't.
            if (spellEffect.IsAllowedToPulse)
                TickPulsingEffect(spellEffect, spell, spellHandler, caster);
        }

        static void TickConcentrationEffect(ECSGameSpellEffect spellEffect)
        {
            if (!GameServiceUtils.ShouldTick(spellEffect.NextTick))
                return;

            ISpellHandler spellHandler = spellEffect.SpellHandler;
            GameLiving caster = spellHandler.Caster;

            // We normally keep effects active on paused NPCs and let them expire naturally.
            // Concentration effects however should probably be stopped since they keep the effect list component permanently active for no good reason.
            // Checking `IsVisibleToPlayers` should be enough for this purpose.
            if (caster is GameNPC npcCaster && !npcCaster.IsVisibleToPlayers)
            {
                spellEffect.End();
                return;
            }

            spellEffect.Owner.effectListComponent.HandleConcentrationEffectRangeCheck(spellEffect);
            spellEffect.NextTick += spellEffect.PulseFreq;
        }

        static void TickPulsingEffect(ECSGameSpellEffect spellEffect, Spell spell, ISpellHandler spellHandler, GameLiving caster)
        {
            if (!GameServiceUtils.ShouldTick(spellEffect.NextTick))
                return;

            // Not every pulsing effect is a `ECSPulseEffect`. Snares and roots decreasing effect are also handled as pulsing spells for example.
            if (spellEffect is ECSPulseEffect pulseEffect)
            {
                // This should be unreachable.
                if (!caster.ActivePulseSpells.ContainsKey(spell.SpellType))
                {
                    pulseEffect.End();
                    return;
                }

                // Pulsing effects still tick normally but don't cast any spell if the caster is crowd controlled.
                // They also don't buffer, meaning the CC expiring doesn't necessarily make the pulsing effect tick immediately.
                // Accurate 1.65 behavior.
                if (!caster.IsCrowdControlled)
                {
                    if (spell.PulsePower > 0)
                    {
                        if (caster.Mana >= spell.PulsePower)
                        {
                            caster.Mana -= spell.PulsePower;
                            spellHandler.StartSpell(null);
                        }
                        else
                        {
                            (spellHandler as SpellHandler).MessageToCaster("You do not have enough power and your spell was canceled.", eChatType.CT_SpellExpires);

                            bool isCurrentFocusSpell = spell.IsFocus && caster.castingComponent.SpellHandler == spellHandler;
                            pulseEffect.End();

                            if (isCurrentFocusSpell)
                            {
                                // Ending the pulse directly leaves the caster in the focus state. Promote the
                                // queued spell, or clear the finished focus handler
                                caster.castingComponent.PromoteQueuedSpellHandler();
                            }

                            return;
                        }
                    }
                    else
                        spellHandler.StartSpell(null);

                    if (spell.IsHarmful && spell.SpellType is not eSpellType.SpeedDecrease)
                    {
                        if (!pulseEffect.Owner.IsCrowdControlled)
                            (spellHandler as SpellHandler).SendCastAnimation(0);
                    }
                }

                foreach (var pair in pulseEffect.ChildEffects)
                {
                    ECSGameSpellEffect childEffect = pair.Value;

                    if (GameServiceUtils.ShouldTick(childEffect.ExpireTick))
                    {
                        // Don't stop effects that were replaced.
                        // `ChildEffects` isn't updated when this happens and still keeps a reference.
                        // Primarily affects speed songs.
                        if (childEffect.IsBeingReplaced)
                            continue;

                        childEffect.End();
                        pulseEffect.ChildEffects.Remove(pair.Key);
                    }
                }
            }
            else if (spellEffect is not ECSImmunityEffect && spellEffect.EffectType is not eEffect.Pulse && spell.IsSnare)
            {
                double factor = 2.0 - (spellEffect.Duration - spellEffect.GetRemainingTimeForClient()) / (spellEffect.Duration * 0.5);

                if (factor < 0)
                    factor = 0;
                else if (factor > 1)
                    factor = 1;

                factor *= spellEffect.Effectiveness; // Includes critical hit.
                spellEffect.Owner.BuffBonusMultCategory1.Set((int) eProperty.MaxSpeed, spellEffect, 1.0 - spellEffect.SpellHandler.Spell.Value * factor * 0.01);
                spellEffect.Owner.OnMaxSpeedChange();

                if (factor <= 0)
                {
                    spellEffect.End();
                    return;
                }
            }

            spellEffect.OnEffectPulse();
            spellEffect.NextTick += spellEffect.PulseFreq;
        }
    }
}
