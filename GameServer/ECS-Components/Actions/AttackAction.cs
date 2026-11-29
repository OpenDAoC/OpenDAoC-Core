using System;
using System.Linq;
using DOL.Database;
using DOL.GS.Spells;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;

namespace DOL.GS
{
    public class AttackAction
    {
        // Next tick interval for when the current tick doesn't result in an attack.
        protected const int TICK_INTERVAL_FOR_NON_ATTACK = 100;
        private const int MINIMUM_MELEE_DELAY_AFTER_RANGED_ATTACK = 750;

        protected DbInventoryItem _weapon;
        protected DbInventoryItem _leftWeapon;
        protected Style _combatStyle;
        protected GameLiving _target;
        protected double _effectiveness;
        protected int _ticksToTarget;
        protected int _interval;

        private readonly GameLiving _owner;
        private long _nextMeleeTick;
        private long _nextRangedTick;
        private bool _firstTick = true;
        private byte _styleChainStage;           // Used to track the current stage of a style chain (0 = first style).
        private int _baseRangedAttackSpeed;      // Used by Rapid Fire to increase damage if the attack is held.
        private int _effectiveRangedAttackSpeed; // Attack speed modified by Rapid Fire or Critical Shot. Normally equal to _interval unless the attack is held.
        private bool _pendingHalfwayDrawCheck;   // For interruption check.

        public long RoundWithNoAttackTime { get; set; } // Set by AttackComponent. Used to prevent combat log spam and kept until reset by AttackComponent.SendAttackingCombatMessages.
        public AttackData LastAttackData { get; set; }  // Set by WeaponAction.

        protected AttackComponent AttackComponent => _owner.attackComponent;
        public StyleComponent StyleComponent => _owner.styleComponent;

        protected AttackAction(GameLiving owner)
        {
            _owner = owner;
        }

        public static AttackAction Create(GameLiving living)
        {
            if (living is GameNPC npc)
                return new NpcAttackAction(npc);

            if (living is GamePlayer player)
                return new PlayerAttackAction(player);

            return new AttackAction(living);
        }

        public bool Tick()
        {
            if (_firstTick)
            {
                _nextMeleeTick = Math.Max(_nextMeleeTick, GameLoop.GameLoopTime);
                _nextRangedTick = Math.Max(_nextRangedTick, GameLoop.GameLoopTime);
                _firstTick = false;
            }

            OnEveryTick();

            if (!ShouldTick())
                return true;

            // This must be checked after ShouldTick so that the last attack data remains valid for the whole attack interval.
            if (!AttackComponent.AttackState)
                return false;

            _weapon = _owner.ActiveWeapon;
            _leftWeapon = _owner.ActiveLeftWeapon;
            _effectiveness = 1.0; // Don't use _owner.Effectiveness here, it's already done during weaponskill calculation.

            if (_owner.ActiveWeaponSlot is not eActiveWeaponSlot.Distance)
                TickMeleeAttack();
            else
                TickRangedAttack();

            return true;
        }

        protected virtual void OnEveryTick()
        {
            PerformDuringDrawInterruptCheck();
        }

        private void TickMeleeAttack()
        {
            _target = _owner.TargetObject as GameLiving;

            if (PrepareMeleeAttack())
            {
                int attackSpeed = PerformMeleeAttack();
                FinalizeMeleeAttack(attackSpeed);
            }

            if (AttackComponent.AttackState)
                _nextMeleeTick += _interval;
        }

        private void TickRangedAttack()
        {
            _target = _owner.rangeAttackComponent.AutoFireTarget ?? _owner.TargetObject as GameLiving;

            if (PrepareRangedAttack())
            {
                PerformRangedAttack();

                if (FinalizeRangedAttack())
                {
                    // Immediately prepare the next attack if we can.
                    // NpcAttackAction can change AutoFireTarget, so the target must be reevaluated.
                    _target = _owner.rangeAttackComponent.AutoFireTarget ?? _owner.TargetObject as GameLiving;
                    PrepareRangedAttack();
                }
            }

            if (AttackComponent.AttackState)
                _nextRangedTick += _interval;
        }

        public void OnStopAttack()
        {
            // This method serves four purposes:
            // * Ensure we're not buffering (NPCs) or delaying (players) ranged attacks. For this, we need to update `_nextRangedTick` so that it's never higher than `GameLoop.GameLoopTime`.
            // * Delay the next melee attack a little after aborting a ranged attack, or getting interrupted.
            // * Preserve the current melee round if stopping is re-entrant during damage resolution.
            // * Clean up ranged attack type and state.

            _nextRangedTick = GameLoop.GameLoopTime;
            _owner.rangeAttackComponent.AutoFireTarget = null;

            if (_owner.ActiveWeaponSlot is not eActiveWeaponSlot.Distance)
            {
                // Preserve a round interrupted re-entrantly by a weapon switch.
                _nextMeleeTick = Math.Max(_nextMeleeTick, AttackComponent.weaponAction?.CurrentMeleeRoundEndTime ?? 0);

                return;
            }

            RangeAttackComponent rangeAttackComponent = _owner.rangeAttackComponent;

            if (rangeAttackComponent.RangedAttackState is not eRangedAttackState.None)
            {
                long nextDelayedMeleeTick = GameLoop.GameLoopTime + MINIMUM_MELEE_DELAY_AFTER_RANGED_ATTACK;
                _nextMeleeTick = Math.Max(_nextMeleeTick, nextDelayedMeleeTick);
            }
            else
                _nextMeleeTick = Math.Max(_nextMeleeTick, GameLoop.GameLoopTime);

            rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;
            rangeAttackComponent.RangedAttackState = eRangedAttackState.None;
            _pendingHalfwayDrawCheck = false;
        }

        public void AddPotionCastTimeToTick(int potionCastTime)
        {
            _nextMeleeTick += potionCastTime;
            _nextRangedTick += potionCastTime;
        }

        public void OnHeadingUpdate()
        {
            if (!AttackComponent.AttackState || _owner.ActiveWeaponSlot is eActiveWeaponSlot.Distance)
                return;

            AttackData ad = LastAttackData;

            if (ad == null || !ad.IsMeleeAttack || (ad.AttackResult is not eAttackResult.TargetNotVisible and not eAttackResult.OutOfRange))
                return;

            if (ad.Target != null && _owner.IsObjectInFront(ad.Target, 120) && _owner.IsWithinRadius(ad.Target, AttackComponent.AttackRange))
                _firstTick = true;
        }

        private bool ShouldTick()
        {
            if (!IsTickDue())
                return false;

            if (!IsAllowedToTick())
            {
                _firstTick = true; // Important to not buffer attacks.
                return false;
            }

            return true;
        }

        private bool IsTickDue()
        {
            return _owner.ActiveWeaponSlot is not eActiveWeaponSlot.Distance ?
                GameServiceUtils.ShouldTick(_nextMeleeTick) :
                GameServiceUtils.ShouldTick(_nextRangedTick);
        }

        private bool IsAllowedToTick()
        {
            // 1.82 changed the reactionary window to a fixed 3 seconds. This made placing reactionary styles easier against fast attacks,
            // but it's also suspected that this is when it became impossible to spam them when the target is stunned.
            if (_owner.IsCrowdControlled || _owner.IsEngaging)
                return false;

            // [BT] Mirrors the exclusion in SpellHandler.CheckBeginCast's own attack-stop check: only a *queued
            // hybrid follow-up shot* should let a pending hybrid hand-off keep resolving while it draws — that's
            // the deliberate "queue a follow-up shot" convenience. An ordinary (non-instant) spell must still
            // cancel a pending ranged attack exactly like it always has; only Spell.IsInstantCast spells are
            // exempt from that, per the existing rule this method otherwise defers to below.
            if (_owner.CurrentSpellHandler is HybridRangedShotSpellHandler)
                return true;

            return (_owner.CurrentSpellHandler?.Spell.Uninterruptible) != false;
        }

        protected virtual bool PrepareMeleeAttack()
        {
            // Styles must be checked before the target.
            CleanUpExpiredStyles();

            if (_target == null)
            {
                _interval = TICK_INTERVAL_FOR_NON_ATTACK;
                return false;
            }

            // Damage is doubled on sitting players, but only with melee weapons; arrows and magic do normal damage.
            if (_target is GamePlayer playerTarget && playerTarget.IsSitting)
                _effectiveness *= 2;

            return true;
        }

        private void CleanUpExpiredStyles()
        {
            if (LastAttackData == null)
                return;

            bool clearOldStyles = false;

            switch (LastAttackData.AttackResult)
            {
                case eAttackResult.OutOfRange:
                case eAttackResult.TargetNotVisible:
                {
                    // Allow styles to stay registered for about 250 milliseconds.
                    // On live, a similar buffer exists but not on weapon draw.
                    // On live, the out of range message can cause the next attack to be fired later than expected.
                    // Because of this, the buffer is probably not an actual feature but the consequence of a timing bug.
                    clearOldStyles = GameServiceUtils.ShouldTick(StyleComponent.NextCombatStyleTime + 250);
                    break;
                }
                case eAttackResult.NotAllowed_ServerRules:
                case eAttackResult.TargetDead:
                case eAttackResult.NoValidTarget:
                {
                    clearOldStyles = true;
                    break;
                }
            }

            if (clearOldStyles)
            {
                // Cancel the styles if they were registered too long ago.
                // Nature's Shield stays active forever and falls back to a non-backup style.
                if (StyleComponent.NextCombatBackupStyle?.Procs.FirstOrDefault(x => x.Spell.SpellType is eSpellType.NaturesShield) != null)
                    StyleComponent.NextCombatStyle = StyleComponent.NextCombatBackupStyle;
                else if (StyleComponent.NextCombatStyle?.Procs.FirstOrDefault(x => x.Spell.SpellType is eSpellType.NaturesShield) == null)
                    StyleComponent.NextCombatStyle = null;

                StyleComponent.NextCombatBackupStyle = null;
            }
        }

        protected virtual bool PrepareRangedAttack()
        {
            return _owner.rangeAttackComponent.RangedAttackState is eRangedAttackState.None ? StartRangedAiming() : TryFireRangedWeapon();
        }

        private bool StartRangedAiming()
        {
            _owner.rangeAttackComponent.RangedAttackState = eRangedAttackState.Aim;
            _owner.rangeAttackComponent.AttackStartTime = _nextRangedTick;

            DetermineRangedAttackType();

            _baseRangedAttackSpeed = AttackComponent.AttackSpeed(_weapon);
            _effectiveRangedAttackSpeed = CalculateModifiedRangedInterval(_baseRangedAttackSpeed);
            _interval = _effectiveRangedAttackSpeed;
            _pendingHalfwayDrawCheck = true;

            SendRangedAttackPrepareMessage();
            SendBowPrepareAnimation();
            return false;
        }

        private void DetermineRangedAttackType()
        {
            if (_owner.effectListComponent.ContainsEffectForEffectType(eEffect.SureShot))
                _owner.rangeAttackComponent.RangedAttackType = eRangedAttackType.SureShot;
            else if (_owner.effectListComponent.ContainsEffectForEffectType(eEffect.RapidFire))
                _owner.rangeAttackComponent.RangedAttackType = eRangedAttackType.RapidFire;
            else if (_owner.effectListComponent.ContainsEffectForEffectType(eEffect.TrueShot))
                _owner.rangeAttackComponent.RangedAttackType = eRangedAttackType.Long;
        }

        private int CalculateModifiedRangedInterval(int baseSpeed)
        {
            if (!Properties.ALLOW_OLD_ARCHERY)
                return baseSpeed;

            if (_owner.rangeAttackComponent.RangedAttackType is eRangedAttackType.Critical)
                return (int) (baseSpeed * 2 - (_owner.GetAbilityLevel(Abilities.Critical_Shot) - 1) * baseSpeed / 10.0);

            if (_owner.rangeAttackComponent.RangedAttackType is eRangedAttackType.RapidFire)
            {
                int rapidFireSpeed = (int) Math.Ceiling(baseSpeed * RangeAttackComponent.RAPID_FIRE_ATTACK_SPEED_MODIFIER);
                return Math.Max(900, rapidFireSpeed);
            }

            return baseSpeed;
        }

        protected virtual void SendRangedAttackPrepareMessage() { }

        private void SendBowPrepareAnimation()
        {
            if (_owner is GamePlayer && _owner.effectListComponent.ContainsEffectForEffectType(eEffect.Volley))
                return;

            ushort model = (ushort) (_weapon?.Model ?? 0);

            foreach (GamePlayer player in _owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                // The 'stance' parameter appears to be used to tell whether or not the animation should be held, and doesn't seem to be related to the weapon speed.
                player.Out.SendCombatAnimation(_owner, null, model, 0, player.Out.BowPrepare, 0x1A, 0x00, 0x00);
            }
        }

        private bool TryFireRangedWeapon()
        {
            eCheckRangeAttackStateResult rangeCheckResult = _owner.rangeAttackComponent.CheckRangeAttackState(_target);

            if (rangeCheckResult is eCheckRangeAttackStateResult.Hold)
            {
                _interval = TICK_INTERVAL_FOR_NON_ATTACK;
                return false;
            }

            if (rangeCheckResult is eCheckRangeAttackStateResult.Stop || _target == null)
            {
                AttackComponent.StopAttack();
                return false;
            }

            _ticksToTarget = _owner.GetDistanceTo(_target) * 1000 / RangeAttackComponent.PROJECTILE_FLIGHT_SPEED;
            CalculateRangedFireEffectiveness();
            SendBowShootAnimation();
            return true;
        }

        private void CalculateRangedFireEffectiveness()
        {
            switch (_owner.rangeAttackComponent.RangedAttackType)
            {
                case eRangedAttackType.Critical:
                {
                    // Reduced effectiveness against higher level targets.
                    double levelModifier = 2 + (_owner.EffectiveLevel - _target.EffectiveLevel) * 0.075;
                    _effectiveness *= Math.Clamp(levelModifier, 1.1, 2.0);
                    break;
                }
                case eRangedAttackType.SureShot:
                {
                    _effectiveness *= 0.5;
                    break;
                }
                case eRangedAttackType.RapidFire:
                {
                    // Source : http://www.camelotherald.com/more/888.shtml
                    // - (About Rapid Fire) If you release the shot 75% through the normal timer, the shot (if it hits) does 75% of its normal damage. If you
                    // release 50% through the timer, you do 50% of the damage, and so forth - The faster the shot, the less damage it does.

                    // Source : http://www.camelotherald.com/more/901.shtml
                    // Related note about Rapid Fire interrupts are determined by the speed of the bow is fired, meaning that the time of interruptions for each shot will be scaled
                    // down proportionally to bow speed. If that made your eyes bleed, here's an example from someone who would know: "I fire a 5.0 spd bow. Because I am buffed and have
                    // stat bonuses, I fire that bow at 3.0 seconds. The resulting interrupt on the caster will last 3.0 seconds. If I rapid fire that same bow, I will fire at 1.5 seconds,
                    // and the resulting interrupt will last 1.5 seconds."

                    long elapsedTime = _nextRangedTick - _owner.rangeAttackComponent.AttackStartTime;

                    if (elapsedTime < _baseRangedAttackSpeed)
                    {
                        _effectiveness *= (double) elapsedTime / _baseRangedAttackSpeed;
                        _effectiveRangedAttackSpeed = (int) (_baseRangedAttackSpeed * _effectiveness);
                    }

                    break;
                }
            }
        }

        private void SendBowShootAnimation()
        {
            ushort model = 0;
            bool cancelPrepareAnimation = false;

            if (_weapon != null)
            {
                model = (ushort) _weapon.Model;
                cancelPrepareAnimation = (eObjectType) _weapon.Object_Type is eObjectType.Thrown;
            }

            byte flightDuration = (byte) (_ticksToTarget > 350 ? 1 + (_ticksToTarget - 350) / 75 : 1);

            foreach (GamePlayer player in _owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                // Special case for thrown weapons (bows and crossbows don't need this).
                // For some obscure reason, their 'BowShoot' animation doesn't cancel their 'BowPrepare', and 'BowPrepare' resumes after 'BowShoot'.
                if (cancelPrepareAnimation)
                    player.Out.SendInterruptAnimation(_owner);

                // The 'stance' parameter appears to be used to indicate the time it should take for the arrow's model to reach its target.
                // 0 doesn't display any arrow.
                // 1 means roughly 350ms (the lowest time possible), then each increment adds about 75ms (needs testing).
                // Using ticksToTarget, we can make the arrow take more time to reach its target the farther it is.
                player.Out.SendCombatAnimation(_owner, _target, model, 0x00, player.Out.BowShoot, flightDuration, 0x00, _target.HealthPercent);
            }

            // [BT] Re-assert a queued hybrid shot's draw pose after BowShoot cancels it client-side.
            if (_owner.castingComponent.SpellHandler is HybridRangedShotSpellHandler)
            {
                foreach (GamePlayer player in _owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendCombatAnimation(_owner, null, model, 0, player.Out.BowPrepare, 0x1A, 0x00, 0x00);
            }
        }

        protected virtual int PerformMeleeAttack()
        {
            UpdateStyleChainStage();

            AttackComponent.GetWeaponAttackSpeeds(_weapon, _leftWeapon, out int mainHandAttackSpeed, out int leftHandAttackSpeed);

            // _nextMeleeTick is an accumulator.
            // WeaponAction uses the offset to ensure the interrupt / block round durations
            // match with when the next attack will happen.
            AttackComponent.weaponAction = new(
                _owner,
                _target,
                _weapon,
                _leftWeapon,
                mainHandAttackSpeed,
                leftHandAttackSpeed,
                _effectiveness,
                (int) (_nextMeleeTick - GameLoop.GameLoopTime),
                _combatStyle,
                _styleChainStage);

            // WeaponAction handles the interval calculation because it depends on which weapon actually swings.
            return AttackComponent.weaponAction.Execute();
        }

        private void UpdateStyleChainStage()
        {
            // If we've successfully used a style during the previous attack, check if the next style is a follow-up.
            // Reset or increment StyleChainStage based on the result.
            if (LastAttackData != null &&
                LastAttackData.AttackResult is eAttackResult.HitStyle &&
                _combatStyle != null &&
                _combatStyle.OpeningRequirementType is Style.eOpening.Offensive)
            {
                Style lastStyle = LastAttackData.Style;

                if (lastStyle != null && lastStyle.ID == _combatStyle.OpeningRequirementValue)
                {
                    _styleChainStage++;
                    return;
                }
            }

            _styleChainStage = 0;
        }

        protected virtual void PerformRangedAttack()
        {
            // _nextRangedTick is an accumulator.
            // WeaponAction uses the offset to ensure the interrupt / block round durations
            // match with when the next attack will happen.
            AttackComponent.weaponAction = new(
                _owner,
                _target,
                _weapon,
                _effectiveRangedAttackSpeed,
                _effectiveness,
                (int) (_nextRangedTick - GameLoop.GameLoopTime),
                _owner.rangeAttackComponent.RangedAttackType,
                _owner.rangeAttackComponent.Ammo);

            if (_owner.rangeAttackComponent.RangedAttackType is eRangedAttackType.Long)
                (EffectListService.GetEffectOnTarget(_owner, eEffect.TrueShot) as TrueShotECSGameEffect)?.Cancel(true);

            _owner.rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;

            if (_ticksToTarget > 0)
            {
                WeaponAction scheduledAction = AttackComponent.weaponAction;

                _ = new ECSGameTimer(_owner, timer => scheduledAction.Execute(timer), _ticksToTarget);
            }
            else
                _ = AttackComponent.weaponAction.Execute();
        }

        protected virtual bool FinalizeMeleeAttack(int attackSpeed)
        {
            if (LastAttackData != null)
            {
                switch (LastAttackData.AttackResult)
                {
                    case eAttackResult.OutOfRange:
                    case eAttackResult.TargetNotVisible:
                    case eAttackResult.NotAllowed_ServerRules:
                    case eAttackResult.TargetDead:
                    case eAttackResult.NoValidTarget:
                    {
                        _interval = TICK_INTERVAL_FOR_NON_ATTACK;

                        if (RoundWithNoAttackTime == 0)
                            RoundWithNoAttackTime = GameLoop.GameLoopTime;

                        return false;
                    }
                    case eAttackResult.Fumbled:
                    {
                        StyleComponent.NextCombatStyle = null;
                        StyleComponent.NextCombatBackupStyle = null;
                        _interval = attackSpeed * 2;
                        return true;
                    }
                }
            }

            _interval = attackSpeed;
            return true;
        }

        protected virtual bool FinalizeRangedAttack()
        {
            _owner.rangeAttackComponent.RangedAttackState = eRangedAttackState.None;
            return true;
        }

        /// <summary>
        /// [BT] Used by hybrid archery spells to hand off the "wait for a valid target and fire" tail end of a
        /// shot to this real ranged-attack tick loop, after their own spell cast bar has already covered the
        /// draw duration (same AttackSpeed formula) and their own casting system has already handled
        /// "interrupted while drawing". Without this, the next tick would re-run the traditional draw-timing/
        /// interrupt-check (via '_pendingHalfwayDrawCheck' in the ranged tick loop) and effectively double the draw.
        ///
        /// The caller is still responsible for setting RangeAttackComponent.RangedAttackType/RangedAttackState/
        /// AttackStartTime and AttackComponent.AttackState, then registering the AttackComponent for ticking
        /// (ServiceObjectId.Register). No traditional (non-hybrid) code path calls this.
        ///
        /// Also resets '_nextRangedTick' to now: this AttackAction instance is created once per player and lives
        /// for their whole session, so without this, a hand-off inherits whatever '_interval'-based scheduling
        /// was last left behind by an earlier attack (traditional or an earlier hybrid shot) — 'IsTickDue()' would
        /// then keep returning false until that stale timestamp is reached, silently stalling this hand-off
        /// (potentially for seconds) until something else happens to touch the scheduling again. The traditional
        /// flow avoids this because 'AttackAction.OnStopAttack' already resets it whenever an attack sequence
        /// ends; we bypass that path, so we reset it here instead.
        /// </summary>
        public void SkipDrawPhase()
        {
            _pendingHalfwayDrawCheck = false;
            _nextRangedTick = GameLoop.GameLoopTime;
        }

        public virtual void OnForcedWeaponSwitch() { }

        protected virtual void InterruptAim(GameLiving attacker) { }

        public bool PerformOnAttackedInterruptCheck(GameLiving attacker)
        {
            // Classic mechanics interrupt immediately only if the target is holding (past 100% draw time).
            if (_owner.rangeAttackComponent.RangedAttackState is not eRangedAttackState.ReadyToFire)
                return false;

            InterruptAim(attacker);
            return true;
        }

        private void PerformDuringDrawInterruptCheck()
        {
            if (!_pendingHalfwayDrawCheck || !GameServiceUtils.ShouldTick(_nextRangedTick - _effectiveRangedAttackSpeed / 2))
                return;

            if (_owner.IsInterrupted(out GameLiving lastInterrupter))
                InterruptAim(lastInterrupter);

            _pendingHalfwayDrawCheck = false;
        }

        public virtual void CleanUp()
        {
            LastAttackData = null;
            _target = null;
            _firstTick = true;
            _styleChainStage = 0;
            _pendingHalfwayDrawCheck = false;
        }
    }
}
