using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.GS.Styles;
using static DOL.GS.GameObject;

namespace DOL.GS
{
    public class WeaponAction
    {
        private readonly GameLiving _owner;
        private readonly GameLiving _target;
        private DbInventoryItem _attackWeapon;     // Can become the left weapon during dual wield attacks.
        private readonly DbInventoryItem _leftWeapon;
        private readonly double _effectiveness;
        private readonly int _intervalOffset;      // Difference between the scheduled attack time and now (normally zero or negative).
        private readonly Style _combatStyle;

        // Set by Execute().
        private int _mainHandAttackSpeed;
        private int _leftHandAttackSpeed;
        private int _extraSwings;
        private int _attackSpeed;
        private int _interval;                     // Attack speed + interval offset (provided by AttackAction).

        public eActiveWeaponSlot ActiveWeaponSlot { get; }
        public byte StyleChainStage { get; }
        public eRangedAttackType RangedAttackType { get; }
        public DbInventoryItem Ammo { get; }

        public bool HasConsumedBlockRound { get; set; }         // Used by AttackComponent to prevent multihit attacks from consuming multiple block rounds.
        public long AttackRoundEndTime { get; private set; }
        internal long CurrentMeleeRoundEndTime { get; private set; }
        public bool HasAmmoReachedTarget { get; private set; }  // Used to not cancel the release animation. A bit clunky, may not work perfectly.
        public DualWieldMechanic DualWieldMechanic { get; private set; }
        public byte SwingsExecuted { get; private set; }
        public bool IsAttackRoundFinished => GameServiceUtils.ShouldTick(AttackRoundEndTime);

        public WeaponAction(
            GameLiving owner,
            GameLiving target,
            DbInventoryItem attackWeapon,
            DbInventoryItem leftWeapon,
            int mainHandAttackSpeed,
            int leftHandAttackSpeed,
            double effectiveness,
            int intervalOffset,
            Style combatStyle,
            byte styleChainStage)
        {
            _owner = owner;
            _target = target;
            _attackWeapon = attackWeapon;
            _leftWeapon = leftWeapon;
            _mainHandAttackSpeed = mainHandAttackSpeed;
            _leftHandAttackSpeed = leftHandAttackSpeed;
            _effectiveness = effectiveness;
            _intervalOffset = intervalOffset;
            _combatStyle = combatStyle;
            ActiveWeaponSlot = owner.ActiveWeaponSlot;
            StyleChainStage = styleChainStage;
        }

        public WeaponAction(
            GameLiving owner,
            GameLiving target,
            DbInventoryItem attackWeapon,
            int mainHandAttackSpeed,
            double effectiveness,
            int intervalOffset,
            eRangedAttackType rangedAttackType,
            DbInventoryItem ammo)
        {
            _owner = owner;
            _target = target;
            _attackWeapon = attackWeapon;
            _mainHandAttackSpeed = mainHandAttackSpeed;
            _effectiveness = effectiveness;
            _intervalOffset = intervalOffset;
            ActiveWeaponSlot = owner.ActiveWeaponSlot;
            RangedAttackType = rangedAttackType;
            Ammo = ammo;
        }

        public int Execute(ECSGameTimer timer)
        {
            HasAmmoReachedTarget = true;
            Execute();
            return 0;
        }

        public int Execute()
        {
            // 1.89
            //- Pets will no longer continue to attack a character after the character has stealthed.
            // 1.88
            //- Monsters, pets and Non-Player Characters (NPCs) will now halt their pursuit when the character being chased stealths.

            if (!MakeMainHandAttack(out AttackData mainHandAttackData))
                return 0;

            AttackRoundEndTime = GameLoop.GameLoopTime + _interval;
            AttackData extraAttackData = null;
            DbInventoryItem lastExtraWeapon = null;

            for (int i = 0; i < _extraSwings; i++)
            {
                if (i % 2 == 0)
                {
                    lastExtraWeapon = _leftWeapon;
                    extraAttackData = InitiateAttack(_leftWeapon, null);
                }
                else
                {
                    lastExtraWeapon = _attackWeapon;
                    extraAttackData = InitiateAttack(_attackWeapon, null);
                }

                FinalizeAttack(extraAttackData);
            }

            switch (mainHandAttackData.AttackResult)
            {
                case eAttackResult.HitStyle:
                {
                    if (mainHandAttackData.StyleEffects != null)
                    {
                        foreach (ISpellHandler proc in mainHandAttackData.StyleEffects)
                            proc.StartSpell(mainHandAttackData.Target);
                    }

                    break;
                }
                case eAttackResult.NoTarget:
                case eAttackResult.TargetDead:
                {
                    _owner.OnTargetDeadOrNoTarget();
                    return _attackSpeed;
                }
                case eAttackResult.NotAllowed_ServerRules:
                case eAttackResult.NoValidTarget:
                {
                    _owner.attackComponent.StopAttack();
                    return _attackSpeed;
                }
                case eAttackResult.OutOfRange:
                    break;
            }

            // Show H2H multihit attacks.
            if (_owner is GamePlayer playerOwner)
            {
                string multihitMessage = null;

                if (_extraSwings == 2)
                    multihitMessage = "Triple attack!";
                else if (_extraSwings == 3)
                    multihitMessage = "Quad attack!";

                if (!string.IsNullOrEmpty(multihitMessage))
                    playerOwner.Out.SendMessage(multihitMessage, eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
            }

            // Show the animation.
            if (mainHandAttackData.AttackResult is not eAttackResult.HitUnstyled and not eAttackResult.HitStyle && extraAttackData != null)
                ShowAttackAnimation(extraAttackData, lastExtraWeapon);
            else
                ShowAttackAnimation(mainHandAttackData, _attackWeapon);

            if (_owner.HasAbility(typeof(AtlasOF_PreventFlight)) &&
                Util.Chance(35) &&
                _target is GameLiving livingTarget &&
                livingTarget.IsMoving &&
                livingTarget.GetAngle(_owner) is >= 150 and < 210)
            {
                Spell spell = SkillBase.GetSpellByID(7083);

                if (spell != null)
                {
                    ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(_owner, spell, SkillBase.GetSpellLine(GlobalSpellsLines.Reserved_Spells));
                    spellHandler?.StartSpell(livingTarget);
                }
            }

            return _attackSpeed;
        }

        public void DetermineDualWieldMechanic()
        {
            // Called externally to determine the dual wield mechanic for this attack without rolling for extra swings.
            _ = CalculateExtraSwings(false);
        }

        private int CalculateExtraSwings(bool shouldRollExtraSwings = true)
        {
            DualWieldMechanic = DualWieldMechanic.None;

            // NPCs don't exactly have dual wield mechanics, but are able to perform double attacks.
            if (!_owner.attackComponent.CanUseLefthandedWeapon)
                return 0;

            if (_owner is GameNPC npcOwner)
            {
                if (npcOwner.LeftHandSwingChance <= 0)
                    return 0;

                DualWieldMechanic = DualWieldMechanic.Classic;

                if (!shouldRollExtraSwings)
                    return 0;

                double random = _owner.RandomProvider.GetPseudoDouble(RandomContextFactory.DualWield()) * 100;
                return random < npcOwner.LeftHandSwingChance ? 1 : 0;
            }

            if (_attackWeapon == null ||
                _leftWeapon == null ||
                (eObjectType) _leftWeapon.Object_Type is eObjectType.Shield)
            {
                return 0;
            }

            // Left Axe.
            if (_owner.GetBaseSpecLevel(Specs.Left_Axe) > 0)
            {
                DualWieldMechanic = DualWieldMechanic.Classic;
                return 1;
            }

            // DW / CD.
            double leftHandSwingChance = _owner.attackComponent.CalculateDwCdLeftHandSwingChance();

            if (leftHandSwingChance > 0)
            {
                DualWieldMechanic = DualWieldMechanic.Classic;

                if (!shouldRollExtraSwings)
                    return 0;

                return _owner.RandomProvider.GetPseudoDouble(RandomContextFactory.DualWield()) < leftHandSwingChance ? 1 : 0;
            }

            // H2H.
            (double doubleChance, double tripleChance, double quadChance) = _owner.attackComponent.CalculateHthSwingChances();

            if (doubleChance > 0)
            {
                DualWieldMechanic = DualWieldMechanic.HandToHand;

                if (!shouldRollExtraSwings)
                    return 0;

                double random = _owner.RandomProvider.GetPseudoDouble(RandomContextFactory.DualWield());

                if (random < doubleChance)
                    return 1;

                tripleChance += doubleChance;

                if (random < tripleChance)
                    return 2;

                quadChance += tripleChance;

                if (random < quadChance)
                    return 3;
            }

            return 0;
        }

        public static bool IsDualWieldAttack(DbInventoryItem mainWeapon, DbInventoryItem leftWeapon, GameLiving attacker)
        {
            if (mainWeapon == null || mainWeapon.Item_Type is Slot.TWOHAND || mainWeapon.SlotPosition is Slot.RANGED)
                return false;

            if (leftWeapon == null || (eObjectType) leftWeapon.Object_Type is eObjectType.Shield)
                return false;

            if (attacker is GamePlayer)
            {
                return (eObjectType) mainWeapon.Object_Type is not eObjectType.HandToHand &&
                    (eObjectType) leftWeapon.Object_Type is not eObjectType.HandToHand &&
                    (eObjectType) mainWeapon.Object_Type is not eObjectType.TwoHandedWeapon &&
                    (eObjectType) leftWeapon.Object_Type is not eObjectType.TwoHandedWeapon;
            }
            else if (attacker is GameNPC npcAttacker)
                return npcAttacker.LeftHandSwingChance > 0;

            return false;
        }

        public void ShowAttackAnimation(AttackData ad, DbInventoryItem weapon)
        {
            bool showAnimation = false;

            switch (ad.AttackResult)
            {
                case eAttackResult.HitUnstyled:
                case eAttackResult.HitStyle:
                case eAttackResult.Evaded:
                case eAttackResult.Parried:
                case eAttackResult.Missed:
                case eAttackResult.Blocked:
                case eAttackResult.Fumbled:
                {
                    showAnimation = true;
                    break;
                }
            }

            if (!showAnimation)
                return;

            GameLiving defender = ad.Target;

            if (showAnimation)
            {
                // http://dolserver.sourceforge.net/forum/showthread.php?s=&threadid=836
                byte resultByte = 0;
                int attackersWeapon = (weapon == null) ? 0 : weapon.Model;
                int defendersWeapon = 0;

                switch (ad.AttackResult)
                {
                    case eAttackResult.Missed:
                    {
                        resultByte = 0;
                        break;
                    }
                    case eAttackResult.Evaded:
                    {
                        resultByte = 3;
                        break;
                    }
                    case eAttackResult.Fumbled:
                    {
                        resultByte = 4;
                        break;
                    }
                    case eAttackResult.HitUnstyled:
                    {
                        resultByte = 10;
                        break;
                    }
                    case eAttackResult.HitStyle:
                    {
                        resultByte = 11;
                        break;
                    }
                    case eAttackResult.Parried:
                    {
                        resultByte = 1;

                        if (defender.ActiveWeapon != null)
                            defendersWeapon = defender.ActiveWeapon.Model;

                        break;
                    }
                    case eAttackResult.Blocked:
                    {
                        resultByte = 2;

                        if (defender.Inventory != null)
                        {
                            DbInventoryItem lefthand = defender.ActiveLeftWeapon;

                            if (lefthand != null && (eObjectType) lefthand.Object_Type is eObjectType.Shield)
                                defendersWeapon = lefthand.Model;
                        }

                        break;
                    }
                }

                IEnumerable visiblePlayers = defender.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE);

                if (visiblePlayers == null)
                    return;

                foreach (GamePlayer player in visiblePlayers)
                {
                    if (player == null)
                        return;

                    int animationId;

                    switch (ad.AnimationId)
                    {
                        case -1:
                        {
                            animationId = player.Out.OneDualWeaponHit;
                            break;
                        }
                        case -2:
                        {
                            animationId = player.Out.BothDualWeaponHit;
                            break;
                        }
                        default:
                        {
                            animationId = ad.AnimationId;
                            break;
                        }
                    }

                    // It only affects the attacker's client, but for some reason, the attack animation doesn't play when the defender is different than the actually selected target.
                    // The lack of feedback makes fighting Spiritmasters very awkward because of the intercept mechanic. So until this get figured out, we'll instead play the hit animation on the attacker's selected target.
                    // Ranged attacks can be delayed (which makes the selected target unreliable) and don't seem to be affect by this anyway, so they must be ignored.
                    GameObject animationTarget = player != _owner || ActiveWeaponSlot is eActiveWeaponSlot.Distance || _target == defender ? defender : _target;
                    player.Out.SendCombatAnimation(_owner, animationTarget,
                                                   (ushort) attackersWeapon, (ushort) defendersWeapon,
                                                   animationId, 0, resultByte, defender.HealthPercent);
                }
            }
        }

        private eAttackResult? CheckAttackPrecondition()
        {
            if (_target is not GameLiving livingTarget)
                return _target == null ? eAttackResult.NoTarget : eAttackResult.NoValidTarget;

            if (!livingTarget.IsAlive)
                return eAttackResult.TargetDead;

            if (livingTarget.CurrentRegionID != _owner.CurrentRegionID || livingTarget.ObjectState is not eObjectState.Active)
                return eAttackResult.NoValidTarget;

            bool isRangedAttack = ActiveWeaponSlot is eActiveWeaponSlot.Distance;

            if (isRangedAttack && _owner is GameNPC &&
                Properties.CHECK_RANGE_AT_NPC_RANGED_ATTACK_END &&
                !_owner.IsWithinRadius(livingTarget, _owner.attackComponent.AttackRange))
            {
                return eAttackResult.OutOfRange;
            }

            if (!isRangedAttack &&
                _owner is GamePlayer &&
                livingTarget is not GameKeepComponent &&
                (!_owner.IsObjectInFront(livingTarget, 120) || !ServerLineOfSight.CanSeeTarget(_owner, livingTarget)))
            {
                return eAttackResult.TargetNotVisible;
            }

            if (!isRangedAttack &&
                _owner is GameNPC &&
                ServerLineOfSight.IsAuthoritative(_owner, livingTarget) &&
                !ServerLineOfSight.HasLineOfSight(_owner, livingTarget))
            {
                return eAttackResult.TargetNotVisible;
            }

            if (isRangedAttack && ServerLineOfSight.IsAuthoritative(_owner, livingTarget) && !ServerLineOfSight.HasLineOfSight(_owner, livingTarget))
                return eAttackResult.TargetNotVisible;

            if (!isRangedAttack)
            {
                int attackRange = _owner.attackComponent.AttackRange;

                if (_combatStyle != null)
                {
                    StyleProcInfo styleProcInfo = _combatStyle.Procs.FirstOrDefault(static x => x.Spell.SpellType is eSpellType.StyleRange);

                    if (styleProcInfo != null)
                        attackRange = (int) styleProcInfo.Spell.Value;
                }

                if (!_owner.IsWithinRadius(livingTarget, attackRange))
                    return eAttackResult.OutOfRange;
            }

            if (!GameServer.ServerRules.IsAllowedToAttack(_owner, livingTarget, GameLoop.GameLoopTime - _owner.attackComponent.attackAction.RoundWithNoAttackTime <= 1500))
                return eAttackResult.NotAllowed_ServerRules;

            // SelectiveBlindness check used to be here.

            if (livingTarget.HasAbility(Abilities.DamageImmunity))
                return eAttackResult.NoValidTarget;

            return null;
        }

        private bool MakeMainHandAttack(out AttackData attackData)
        {
            eAttackResult? precondition = CheckAttackPrecondition();

            if (precondition.HasValue)
            {
                attackData = CreateAttackData(_attackWeapon, _combatStyle);
                attackData.AttackResult = precondition.Value;
                _owner.attackComponent.attackAction.LastAttackData = attackData;
                _owner.attackComponent.SendInvalidAttackMessage(_target, precondition.Value);
                return false;
            }

            // Keep a private copy of the melee round end before damage callbacks run. A callback can
            // switch weapons and stop the attack re-entrantly, before Execute() reaches its normal
            // AttackRoundEndTime assignment.
            if (ActiveWeaponSlot is not eActiveWeaponSlot.Distance)
                CurrentMeleeRoundEndTime = GameLoop.GameLoopTime + _interval;

            _extraSwings = CalculateExtraSwings();
            bool isDualWieldAttack = DualWieldMechanic is not DualWieldMechanic.None;

            int animationId = 0;
            byte usedHand = 0;

            // Determine the weapon and animation to use.
            if (_extraSwings > 0)
            {
                if (isDualWieldAttack)
                    usedHand = 2;

                if (_combatStyle == null)
                    animationId = -2; // Virtual code for both weapons swing animation.
            }
            else if (_attackWeapon != null)
            {
                if (isDualWieldAttack && _combatStyle == null && Util.Chance(50))
                {
                    _attackWeapon = _leftWeapon;
                    usedHand = 1;
                    animationId = -1; // Virtual code for left weapon swing animation.
                }
            }

            // The interval of a dual wield attack depends on which weapons actually swing.
            // This must be done before the attack is initiated so that the attack data uses the correct interval.
            _attackSpeed = usedHand switch
            {
                2 => AttackComponent.AttackSpeed(_mainHandAttackSpeed, _leftHandAttackSpeed),
                1 => _leftHandAttackSpeed,
                _ => _mainHandAttackSpeed
            };
            _interval = Math.Max(0, _attackSpeed + _intervalOffset);

            attackData = InitiateAttack(_attackWeapon, _combatStyle);
            _owner.attackComponent.attackAction.LastAttackData = attackData;

            if (_combatStyle == null)
                attackData.AnimationId = animationId;

            // 1.89:
            // - Characters who are attacked by stealthed archers will now target the attacking archer if the attacked player does not already have a target.
            if (_owner.IsStealthed &&
                attackData.AttackType is AttackData.eAttackType.Ranged &&
                (attackData.AttackResult is eAttackResult.HitUnstyled or eAttackResult.HitStyle))
            {
                if (_target is GamePlayer playerTarget && playerTarget.TargetObject == null)
                    playerTarget.Out.SendChangeTarget(attackData.Attacker);
            }

            FinalizeAttack(attackData);
            return true;
        }

        private AttackData CreateAttackData(DbInventoryItem weapon, Style style)
        {
            return new()
            {
                Attacker = _owner,
                Target = _target,
                Style = style,
                DamageType = _owner.attackComponent.AttackDamageType(weapon, this),
                AttackType = AttackData.GetAttackType(weapon, this, _owner),
                Weapon = weapon,
                Interval = _interval,
                WeaponAttackSpeed =  weapon != null && weapon == _leftWeapon ? _leftHandAttackSpeed : _mainHandAttackSpeed
            };
        }

        private AttackData InitiateAttack(DbInventoryItem weapon, Style style)
        {
            AttackData ad = CreateAttackData(weapon, style);
            _owner.attackComponent.MakeAttack(this, ad, _target, weapon, style, _effectiveness);
            SwingsExecuted++;
            return ad;
        }

        private void FinalizeAttack(AttackData attackData)
        {
            GameLiving target = attackData.Target;

            // Notify the target of our attack (sends damage messages, should be before damage).
            target.OnAttackedByEnemy(attackData);

            // Deal damage and start effects.
            // `AttackData` doesn't contain the armor / shield hit, so we must again fetch it from the target's inventory.
            if (attackData.AttackResult is eAttackResult.HitUnstyled or eAttackResult.HitStyle)
            {
                _owner.DealDamage(attackData);
                TimeTrialService.Instance.ApplyMeleeCleave(attackData);
                bool wasNegatedVolleyAttack = attackData.AttackType is AttackData.eAttackType.Ranged
                    && RangedAttackType is eRangedAttackType.Volley
                    && attackData.Damage == 0
                    && attackData.CriticalDamage == 0
                    && attackData.StyleDamage == 0;

                if (!wasNegatedVolleyAttack)
                {
                    HandleDamageAdd(_owner, attackData);
                    _owner.CheckWeaponMagicalEffect(attackData);
                    HandleDamageShields(attackData);
                }

                // Sent here rather than with the chat messages so both sides see one
                // number that includes every damage add that fired on this swing.
                SendFloatingUiDamageEvents(_owner, attackData);

                target.OnArmorHit(attackData, target.Inventory?.GetItem((eInventorySlot) attackData.ArmorHitLocation));

                if (RangedAttackType is eRangedAttackType.Critical or eRangedAttackType.Volley)
                {
                    ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(_owner, ArcheryReductionECSGameEffect.Spell, ArcheryReductionECSGameEffect.SpellLine);
                    if (spellHandler is ArcheryReductionSpellHandler archeryReductionSpellHandler)
                    {
                        archeryReductionSpellHandler.AllowVolleyFromCaster = RangedAttackType is eRangedAttackType.Volley;
                        archeryReductionSpellHandler.ApplyEffectOnTarget(target);
                    }
                }
            }
            else if (attackData.AttackResult is eAttackResult.Blocked)
                target.OnArmorHit(attackData, target.ActiveLeftWeapon);

            HandleReflexAttack(_owner, target, attackData.AttackResult);
        }

        private static void SendFloatingUiDamageEvents(GameLiving owner, AttackData ad)
        {
            long total = (long) ad.Damage + ad.CriticalDamage + ad.DamageAddDamage;

            if (total <= 0)
                return;

            bool crit = ad.CriticalDamage > 0;
            API.Realtime.FloatingUiDamageSource source = FloatingUiDamageSources.FromAttackData(ad);
            GamePlayer player = owner as GamePlayer;

            if (player == null && owner is GameNPC npc && npc.Brain is IControlledBrain brain)
                player = brain.GetPlayerOwner();

            if (player is BTPlayer attacker)
            {
                attacker.WebSocket?.SendFloatingUiEvent(
                    API.Realtime.FloatingUiEventType.DamageDone,
                    total,
                    crit,
                    source: source);
            }

            // BTPlayer.TakeDamage leaves weapon and damage add hits to this call.
            if (ad.Target is BTPlayer defender)
            {
                defender.WebSocket?.SendFloatingUiEvent(
                    API.Realtime.FloatingUiEventType.DamageTaken,
                    total,
                    crit,
                    source: source);
            }
        }

        private static void HandleDamageAdd(GameLiving owner, AttackData ad)
        {
            List<ECSGameSpellEffect> damageAddEffects = owner.effectListComponent.GetSpellEffects(eEffect.DamageAdd);

            if (damageAddEffects == null || damageAddEffects.Count == 0)
                return;

            ApplyStackedDamageAdds(owner, damageAddEffects, ad);
        }

        private static void ApplyStackedDamageAdds(GameLiving owner, List<ECSGameSpellEffect> effects, AttackData ad)
        {
            List<ECSGameSpellEffect> unaffectedDamageAdds = null;
            List<ECSGameSpellEffect> regularDamageAdds = null;

            foreach (ECSGameSpellEffect effect in effects)
            {
                if (!effect.IsActive)
                    continue;

                if (effect.SpellHandler.Spell.EffectGroup == 99999)
                {
                    unaffectedDamageAdds ??= GameLoop.GetListForTick<ECSGameSpellEffect>();
                    unaffectedDamageAdds.Add(effect);
                }
                else
                {
                    regularDamageAdds ??= GameLoop.GetListForTick<ECSGameSpellEffect>();
                    regularDamageAdds.Add(effect);
                }
            }

            if (unaffectedDamageAdds != null)
            {
                foreach (ECSGameSpellEffect damageAdd in unaffectedDamageAdds)
                   (damageAdd.SpellHandler as AbstractDamageAddSpellHandler).Handle(ad, 1.0);
            }

            if (regularDamageAdds != null)
            {
                regularDamageAdds.Sort((a, b) =>
                {
                    double aDamage = a.Effectiveness * (a.SpellHandler as AbstractDamageAddSpellHandler).GetSortDamage(owner);
                    double bDamage = b.Effectiveness * (b.SpellHandler as AbstractDamageAddSpellHandler).GetSortDamage(owner);
                    return bDamage.CompareTo(aDamage);
                });
                int numRegularDmgAddsApplied = 0;

                foreach (ECSGameSpellEffect damageAdd in regularDamageAdds)
                {
                    double effectiveness = damageAdd.Effectiveness * Math.ScaleB(1.0, -numRegularDmgAddsApplied);
                    (damageAdd.SpellHandler as AbstractDamageAddSpellHandler).Handle(ad, effectiveness);
                    numRegularDmgAddsApplied++;
                }
            }
        }

        private static void HandleDamageShields(AttackData ad)
        {
            List<ECSGameSpellEffect> damageShieldEffects = ad.Target.effectListComponent.GetSpellEffects(eEffect.FocusShield);

            if (damageShieldEffects == null || damageShieldEffects.Count == 0)
                return;

            ApplyStackedDamageAdds(ad.Target, damageShieldEffects, ad);
        }

        private static void HandleReflexAttack(GameLiving attacker, GameLiving target, eAttackResult attackResult)
        {
            // 1.65 behavior:
            // https://forums.jeuxonline.info/sujet/250789/attaque-reflexe-moine
            // https://web.archive.org/web/20050108223232/http://forums.drunkenfriar.com/viewtopic.php?t=47#1435&sid=037826ba0db6f1217513823c90303a52
            // In summary:
            // * Only works against frontal attacks.
            // * Only works against attacks that actually hit the target.
            // * Can counter the offhand from dual wield attacks.
            // * Counter attacks can miss or be defended against.
            // * Has a weird interaction with Friar's Boon, allowing counter attacks to be styled (not implemented here).
            // * May have some kind of internal cooldown (not affecting offhands somehow) or be based on the Friar's attack speed (not implemented here).

            if (!target.effectListComponent.ContainsEffectForEffectType(eEffect.ReflexAttack) || !target.IsObjectInFront(attacker, 120))
                return;

            switch (attackResult)
            {
                case eAttackResult.HitStyle:
                case eAttackResult.HitUnstyled:
                {
                    // Don't use regular attacking code to avoid Reflex Attack triggering itself.
                    // Currently Reflex Attack simply does damage and doesn't trigger procs or damage adds / shields.

                    DbInventoryItem activeWeapon = target.ActiveWeapon;
                    target.attackComponent.GetWeaponAttackSpeeds(activeWeapon, null, out int mainHandAttackSpeed, out _);
                    WeaponAction weaponAction = new(target, attacker, activeWeapon, null, mainHandAttackSpeed, 0, 1.0, 0, null, 0);
                    AttackData attackData = weaponAction.InitiateAttack(activeWeapon, null);
                    attacker.DealDamage(attackData);

                    if (attackData.AttackResult is eAttackResult.HitUnstyled)
                    {
                        GamePlayer playerAttacker = attacker as GamePlayer;
                        playerAttacker?.Out.SendMessage($"{target.Name} counter-attacks you for {attackData.Damage} damage.", eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
                    }

                    break;
                }
            }
        }
    }

    public enum DualWieldMechanic : byte
    {
        None,
        Classic,
        HandToHand
    }
}
