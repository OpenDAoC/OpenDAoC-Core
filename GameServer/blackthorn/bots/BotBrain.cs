using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.Styles;
using DOL.GS.SkillHandler;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Decides what a <see cref="BotPlayer"/> does each tick. It acts only through player APIs
    /// (attack component, spell casting, styles, position updates), the same way a client would.
    /// Role behaviour follows the companion design of OfflineDAoC's BotBrain: the healer keeps the
    /// group up first, everyone assists the owner, the tank picks up whatever is hitting others.
    /// </summary>
    public sealed class BotBrain
    {
        public const int ThinkInterval = 250;

        private const int FollowDistance = 180;
        private const int FollowSlack = 120;
        private const int TeleportToOwnerDistance = 3500;
        private const int AssistRadius = 2500;
        private const int ThreatScanRadius = 1500;
        private const int MeleeRange = 120;
        private const int HealThresholdPercent = 75;
        private const int EmergencyHealPercent = 45;
        private const int RestBelowPercent = 60;
        private const int RestUntilPercent = 95;
        private const int StuckMilliseconds = 4000;
        private const int ReviveAfterDeathMilliseconds = 15000;
        private const int ReviveAfterCombatMilliseconds = 8000;
        private const int BuffCheckMilliseconds = 3000;
        private const int SpellCacheMilliseconds = 30000;
        private const int PathReplotMilliseconds = 1500;

        private readonly BotPlayer _bot;
        private long _nextThink;
        private long _lastTick;
        private long _lastPositionBroadcast;
        // Spawns and teleports copy the owner's Z, which may be on a rock or ledge; settle onto the ground first.
        private bool _needsGroundSnap = true;

        private GameLiving _target;
        private long _diedAt;
        private long _nextBuffCheck;

        // Movement.
        private readonly List<Vector3> _path = new();
        private Vector3 _pathGoal;
        private long _pathPlottedAt;
        private bool _moving;
        private Vector3 _stuckCheckPosition;
        private long _stuckCheckTime;

        // Spells, by what they are for. Rebuilt periodically since levels can change.
        private long _spellsCachedAt;
        private readonly List<(Spell Spell, SpellLine Line)> _heals = new();
        private readonly List<(Spell Spell, SpellLine Line)> _groupHeals = new();
        private readonly List<(Spell Spell, SpellLine Line)> _nukes = new();
        private readonly List<(Spell Spell, SpellLine Line)> _pbaes = new();
        private readonly List<(Spell Spell, SpellLine Line)> _shots = new();
        private long _nextWeaponSwitch;
        private readonly List<(Spell Spell, SpellLine Line)> _buffs = new();
        private (Spell Spell, SpellLine Line)? _resurrect;

        public BotBrain(BotPlayer bot)
        {
            _bot = bot;
        }

        private GamePlayer Owner => _bot.Owner;

        public void OnTeleported()
        {
            _needsGroundSnap = true;
            ClearPath();
            _stuckCheckTime = 0;
        }

        public void OnDied()
        {
            _diedAt = GameLoop.GameLoopTime;
            _target = null;
            ClearPath();
        }

        public void Tick()
        {
            long now = GameLoop.GameLoopTime;

            // The movement component treats a silent client as link dead after a few seconds.
            _bot.LastPositionUpdatePacketReceivedTime = now;

            if (_needsGroundSnap && _bot.ObjectState == GameObject.eObjectState.Active && _bot.IsAlive)
            {
                _needsGroundSnap = false;
                Vector3 here = new(_bot.X, _bot.Y, _bot.Z);
                Vector3 ground = SnapToGround(here);
                if (ground != here)
                    _bot.OnPositionUpdateFromPacket(ground);
            }

            // Clients forget a player they get no position updates from; real clients send them even when idle.
            if (!_moving && now - _lastPositionBroadcast >= 1000)
            {
                _lastPositionBroadcast = now;
                _bot.OnPositionUpdateFromPacket(new(_bot.X, _bot.Y, _bot.Z));
            }

            if (now < _nextThink)
                return;

            long elapsed = _lastTick == 0 ? ThinkInterval : Math.Clamp(now - _lastTick, 1, 1000);
            _lastTick = now;
            _nextThink = now + ThinkInterval;

            GamePlayer owner = Owner;
            if (owner == null || owner.ObjectState == GameObject.eObjectState.Deleted || owner.Client?.Player != owner)
            {
                BotManager.Dismiss(_bot, keepActive: true);
                return;
            }

            if (!_bot.IsAlive)
            {
                ThinkDead(now);
                return;
            }

            if (_bot.CurrentRegion != owner.CurrentRegion)
            {
                FollowAcrossRegions(owner);
                return;
            }

            if (now - _spellsCachedAt > SpellCacheMilliseconds)
                CacheSpells();

            if (_bot.IsCasting)
                return;

            if (TryHealGroup())
                return;

            _target = PickTarget(owner);
            if (_target != null)
            {
                StandUp();
                Engage(_target, elapsed);
                return;
            }

            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();

            if (_bot.Role is BotRole.Tank or BotRole.Melee or BotRole.Archer)
                ChooseWeapon();

            if (TryResurrectGroupMember())
                return;

            if (_bot.Stance != BotStance.Stay && FollowOwner(owner, elapsed))
                return;

            StopMoving();

            if (!_bot.InCombat && TryBuffGroup(now))
                return;

            Rest(owner);
        }

        #region Targets

        private GameLiving PickTarget(GamePlayer owner)
        {
            if (_bot.Stance == BotStance.Passive)
                return null;

            // Stick with a fight once it has started; until then the puller re-picks the nearest enemy.
            if (IsValidTarget(_target, owner) && (_target.InCombat || !BotTrialMode.IsPuller(_bot)))
                return _target;

            // Assist the owner.
            if (owner.TargetObject is GameLiving ownerTarget && (owner.attackComponent.AttackState || owner.IsCasting || owner.InCombat)
                && IsValidTarget(ownerTarget, owner))
                return ownerTarget;

            // Pick up whatever is attacking the group. The tank takes what is hitting others first.
            GameLiving threat = FindGroupThreat(owner);
            if (threat != null)
                return threat;

            // Join a fight another group member has started (e.g. the trial puller).
            foreach (GameLiving member in GroupMembers())
            {
                if (member != _bot && member.IsAlive && member.attackComponent.AttackState
                    && member.TargetObject is GameLiving memberTarget && IsValidTarget(memberTarget, owner))
                    return memberTarget;
            }

            // Time Trials: the puller starts the next fight when the group is idle.
            if (BotTrialMode.IsPuller(_bot) && !AnyGroupMemberInCombat())
                return BotTrialMode.NextObjective(_bot);

            return null;
        }

        private bool IsValidTarget(GameLiving target, GamePlayer owner)
        {
            return target != null
                && target.IsAlive
                && target.ObjectState == GameObject.eObjectState.Active
                && target.CurrentRegion == _bot.CurrentRegion
                && (target.IsWithinRadius(owner, AssistRadius) || BotTrialMode.IsObjective(_bot, target))
                && GameServer.ServerRules.IsAllowedToAttack(_bot, target, true);
        }

        private GameLiving FindGroupThreat(GamePlayer owner)
        {
            List<GameLiving> members = GroupMembers();
            GameLiving best = null;
            int bestScore = int.MinValue;

            foreach (GameNPC npc in _bot.GetNPCsInRadius(ThreatScanRadius))
            {
                if (npc.TargetObject is not GameLiving victim || !members.Contains(victim) || !npc.InCombat || !IsValidTarget(npc, owner))
                    continue;

                int score = -(int) _bot.GetDistanceTo(npc);
                if (_bot.Role == BotRole.Tank && victim is not BotPlayer { Role: BotRole.Tank })
                    score += 5000;
                if (victim is BotPlayer { Role: BotRole.Healer } || victim == owner)
                    score += 1000;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = npc;
                }
            }

            return best;
        }

        #endregion

        #region Combat

        private void Engage(GameLiving target, long elapsed)
        {
            _bot.TargetObject = target;

            bool caster = _bot.Role is BotRole.Caster or BotRole.Healer;
            if (_bot.Role == BotRole.Archer && TryShoot(target, elapsed))
                return;
            if (caster && TryDamageSpell(target, elapsed))
                return;

            // Healers, and casters only waiting on a cooldown or the interrupt lockout, hold instead of
            // meleeing: auto-attack draws more hits, which keeps resetting the lockout. Casters melee only
            // once they're truly out of mana for every damage spell.
            if (_bot.Role == BotRole.Healer || (caster && HasManaForAnyDamageSpell()))
            {
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                StopMoving();
                Face(target);
                return;
            }

            int range = Math.Max(MeleeRange, _bot.attackComponent.AttackRange - 20);
            if (!_bot.IsWithinRadius(target, range))
            {
                MoveTowards(new Vector3(target.X, target.Y, target.Z), range - 40, elapsed);
                return;
            }

            StopMoving();
            Face(target);
            ChooseWeapon();

            if (!_bot.attackComponent.AttackState)
                _bot.attackComponent.RequestStartAttack(target);

            // Hybrids (thanes, reavers, champions...) weave instant spells between swings.
            if (!TryInstantDamageSpell(target))
                TryStyle();
        }

        /// <summary>While being hit, archers melee a target this close instead of shooting.</summary>
        private const int ArcherMeleeRange = 250;

        /// <summary>Archers go back to the bow this long after the last hit they took.</summary>
        private const int ArcherBowReturnMilliseconds = 3000;

        /// <summary>
        /// Bow attack: keep at bow range, face the target and let the attack fire and reload by itself,
        /// the state a player gets by pressing the ranged key twice. Returns false when the bot should
        /// melee instead (something is on top of it, or it has no bow or arrows).
        /// </summary>
        /// <summary>What the archery code last did, for /bot debug.</summary>
        public string LastShotInfo { get; private set; } = "no shot attempted";

        private bool TryShoot(GameLiving target, long elapsed)
        {
            LastShotInfo = $"old archery {ServerProperties.Properties.ALLOW_OLD_ARCHERY}, hybrid {ServerProperties.Properties.ENABLE_HYBRID_ARCHERY}, "
                + $"bow {_bot.Inventory.GetItem(eInventorySlot.DistanceWeapon)?.Name ?? "none"}, quiver {_bot.Inventory.GetItem(eInventorySlot.FirstQuiver)?.Name ?? "empty"} x{_bot.Inventory.GetItem(eInventorySlot.FirstQuiver)?.Count ?? 0}, "
                + $"slot {_bot.ActiveWeaponSlot}, range {_bot.attackComponent.AttackRange}, dist {(int) _bot.GetDistanceTo(target)}, "
                + $"attacking {_bot.attackComponent.AttackState}, ranged state {_bot.rangeAttackComponent.RangedAttackState}, end {_bot.Endurance}";
            DbInventoryItem bow = _bot.Inventory.GetItem(eInventorySlot.DistanceWeapon);
            // Archers fire classic archery shots; with none (and no quiver auto-fire allowed) the bow is useless.
            bool noShots = _shots.Count == 0 && !ServerProperties.Properties.ALLOW_OLD_ARCHERY;
            // Melee only while actually being hit by something in reach, not just because a monster is close;
            // back to the bow as soon as the hits stop.
            bool beingHit = GameLoop.GameLoopTime - _bot.LastAttackedByEnemyTick < ArcherBowReturnMilliseconds;
            bool inMelee = beingHit && _bot.IsWithinRadius(target, ArcherMeleeRange);
            if (bow == null || noShots || inMelee || !BotArrows.EnsureArrows(_bot))
            {
                if (_bot.ActiveWeaponSlot == eActiveWeaponSlot.Distance)
                {
                    _bot.attackComponent.StopAttack();
                    _nextWeaponSwitch = 0;
                    ChooseWeapon();
                }
                return false;
            }

            if (_bot.ActiveWeaponSlot != eActiveWeaponSlot.Distance)
            {
                _bot.attackComponent.StopAttack();
                _bot.SwitchWeapon(eActiveWeaponSlot.Distance);
                return true;
            }

            int range = Math.Max(ArcherMeleeRange + 100, _bot.attackComponent.AttackRange - 150);
            if (!_bot.IsWithinRadius(target, range))
            {
                MoveTowards(new Vector3(target.X, target.Y, target.Z), range - 100, elapsed);
                return true;
            }

            StopMoving();
            Face(target);

            // Classic archery: shots are cast like spells (draw, then release) and cost endurance.
            if (_shots.Count > 0)
            {
                if (_bot.IsCasting)
                    return true;
                // A held auto-attack draw would fight the shot's own draw.
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();

                foreach ((Spell shot, SpellLine line) in _shots)
                {
                    if (_bot.GetSkillDisabledDuration(shot) > 0 || _bot.Endurance < Math.Max(5, shot.Power))
                        continue;
                    if (shot.SpellType == eSpellType.ArcheryDoT && HasEffectOf(target, shot))
                        continue;
                    Cast(shot, line, target);
                    LastShotInfo += $"; cast {shot.Name} ({shot.SpellType}): {(_bot.IsCasting ? "casting" : "refused")}";
                    return true;
                }
                LastShotInfo += "; no shot ready";
                return true; // Waiting on cooldowns or endurance; keep the bow out.
            }

            RangeAttackComponent ranged = _bot.rangeAttackComponent;
            if (!_bot.attackComponent.AttackState)
            {
                _bot.attackComponent.RequestStartAttack(target);
                return true;
            }

            ranged.AutoFireTarget = target;
            if (ranged.RangedAttackState is eRangedAttackState.Aim or eRangedAttackState.ReadyToFire or eRangedAttackState.AimFire)
                ranged.RangedAttackState = ranged.RangedAttackState == eRangedAttackState.ReadyToFire
                    ? eRangedAttackState.Fire
                    : eRangedAttackState.AimFireReload;
            return true;
        }

        /// <summary>Fighting enemies within <paramref name="radius"/> of <paramref name="center"/> (the center itself if it is one and <paramref name="countCenter"/>).</summary>
        private int EnemiesNear(GameObject center, int radius, bool countCenter)
        {
            return center.GetNPCsInRadius((ushort) Math.Max(1, radius))
                .Count(npc => npc.IsAlive && ((countCenter && npc == center) || npc.InCombat) && GameServer.ServerRules.IsAllowedToAttack(_bot, npc, true));
        }

        /// <summary>
        /// The hardest-hitting weapon set the bot carries: two weapons (dual wield / left axe) over a
        /// two-hander over weapon and shield. Tanks take their shield up while something hits them.
        /// </summary>
        private void ChooseWeapon()
        {
            long now = GameLoop.GameLoopTime;
            if (now < _nextWeaponSwitch)
                return;

            DbInventoryItem right = _bot.Inventory.GetItem(eInventorySlot.RightHandWeapon);
            DbInventoryItem left = _bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
            DbInventoryItem twoHand = _bot.Inventory.GetItem(eInventorySlot.TwoHandWeapon);
            bool hasShield = left != null && left.Object_Type == (int) eObjectType.Shield;
            bool canDualWield = right != null && left != null && !hasShield && _bot.CharacterClass.CanUseLefthandedWeapon;

            eActiveWeaponSlot wanted;
            // Being targeted is not being hit: a pulled monster targets the tank long before it swings.
            bool beingHit = now - _bot.LastAttackedByEnemyTick < ShieldHoldMilliseconds;
            if (_bot.Role == BotRole.Tank && right != null && hasShield && beingHit)
                wanted = eActiveWeaponSlot.Standard;
            else if (canDualWield)
                wanted = eActiveWeaponSlot.Standard;
            else if (twoHand != null)
                wanted = eActiveWeaponSlot.TwoHanded;
            else
                wanted = eActiveWeaponSlot.Standard;

            if (_bot.ActiveWeaponSlot == wanted || (wanted == eActiveWeaponSlot.Standard && right == null))
                return;

            _bot.SwitchWeapon(wanted);
            // Switching stops the attack and resets the swing; don't flip every time aggro bounces.
            _nextWeaponSwitch = now + 3000;
        }

        /// <summary>A tank keeps its shield up this long after the last hit it took.</summary>
        private const int ShieldHoldMilliseconds = 5000;

        /// <summary>
        /// The most efficient damage spell right now, by damage per second of casting times the number of
        /// monsters it hits. Point-blank spells count once a fighting monster is within 70% of their radius;
        /// aimed area spells count the monsters around the target; damage over time counts its whole duration
        /// and is skipped while already on the target. <paramref name="instantOnly"/> is for melee weaving.
        /// </summary>
        private (Spell Spell, SpellLine Line, bool PointBlank)? BestDamageSpell(GameLiving target, bool instantOnly)
        {
            (Spell, SpellLine, bool)? best = null;
            double bestScore = 0;

            foreach ((Spell spell, SpellLine line) in _pbaes)
            {
                if (!CanAfford(spell) || (instantOnly && spell.CastTime > 0))
                    continue;
                if (EnemiesNear(_bot, (int) (spell.Radius * 0.7), countCenter: false) == 0)
                    continue;
                double score = DamagePerSecond(spell) * EnemiesNear(_bot, spell.Radius, countCenter: false);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = (spell, line, true);
                }
            }

            foreach ((Spell spell, SpellLine line) in _nukes)
            {
                if (!CanAfford(spell) || (instantOnly && spell.CastTime > 0))
                    continue;
                if (instantOnly && !_bot.IsWithinRadius(target, Math.Max(200, spell.Range)))
                    continue;
                if (spell.SpellType == eSpellType.DamageOverTime && HasEffectOf(target, spell))
                    continue;
                int hits = spell.Radius > 0 ? Math.Max(1, EnemiesNear(target, spell.Radius, countCenter: true)) : 1;
                double score = DamagePerSecond(spell) * hits;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = (spell, line, false);
                }
            }

            return best;
        }

        private bool CanAfford(Spell spell)
        {
            return spell.Power <= _bot.Mana && _bot.GetSkillDisabledDuration(spell) <= 0 && (_ignoreInterrupt || NotInterrupted(spell));
        }

        // Set while choosing a spell to quickcast, which ignores the interrupt lockout.
        private bool _ignoreInterrupt;

        /// <summary>
        /// Locked out by a hit: if the bot has Quickcast ready, turn it on so the next spell ignores the
        /// lockout, the way a player clicks it. Picks the spell first so Quickcast isn't wasted.
        /// </summary>
        private bool TryQuickcast(Func<bool> castWithLockoutIgnored)
        {
            if (_bot.GetInterruptRemainingDuration() <= 0 || !_bot.HasAbility(Abilities.Quickcast)
                || _bot.attackComponent.AttackState || _bot.IsCasting
                || EffectListService.GetAbilityEffectOnTarget(_bot, eEffect.QuickCast) != null)
                return false;

            long sinceLastUse = _bot.CurrentRegion.Time - _bot.TempProperties.GetProperty<long>(GamePlayer.QUICK_CAST_CHANGE_TICK);
            if (sinceLastUse < DOL.GS.SkillHandler.QuickCastAbilityHandler.DISABLE_DURATION)
                return false;

            IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler(Abilities.Quickcast);
            Ability ability = _bot.GetAbility(Abilities.Quickcast);
            if (handler == null || ability == null)
                return false;

            handler.Execute(ability, _bot);
            if (EffectListService.GetAbilityEffectOnTarget(_bot, eEffect.QuickCast) == null)
                return false;

            _ignoreInterrupt = true;
            try
            {
                return castWithLockoutIgnored();
            }
            finally
            {
                _ignoreInterrupt = false;
            }
        }

        /// <summary>
        /// After taking a hit, a caster can't start a spell with a cast time for a few seconds. Retrying every
        /// tick only spams "You must wait N seconds to cast a spell!".
        /// </summary>
        private bool NotInterrupted(Spell spell)
        {
            return spell.IsInstantCast || spell.Uninterruptible || _bot.GetInterruptRemainingDuration() <= 0
                || EffectListService.GetAbilityEffectOnTarget(_bot, eEffect.QuickCast) != null; // Quickcast already on.
        }

        private bool HasManaForAnyDamageSpell()
        {
            return _nukes.Any(entry => entry.Spell.Power <= _bot.Mana) || _pbaes.Any(entry => entry.Spell.Power <= _bot.Mana);
        }

        /// <summary>Casters: cast the best damage spell, walking into range first. False if none is castable.</summary>
        private bool TryDamageSpell(GameLiving target, long elapsed)
        {
            (Spell Spell, SpellLine Line, bool PointBlank)? choice = BestDamageSpell(target, instantOnly: false);

            // Locked out with only cast-time spells left: quickcast the best one if it's in range now.
            if (choice == null && TryQuickcast(() => CastBestInRange(target)))
                return true;

            if (choice == null)
                return false;

            if (!choice.Value.PointBlank)
            {
                int range = Math.Max(300, choice.Value.Spell.Range - 100);
                if (!_bot.IsWithinRadius(target, range))
                {
                    MoveTowards(new Vector3(target.X, target.Y, target.Z), range - 100, elapsed);
                    return true;
                }
            }

            StopMoving();
            Face(target);
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            Cast(choice.Value.Spell, choice.Value.Line, target);
            return true;
        }

        private bool CastBestInRange(GameLiving target)
        {
            (Spell Spell, SpellLine Line, bool PointBlank)? choice = BestDamageSpell(target, instantOnly: false);
            if (choice == null || (!choice.Value.PointBlank && !_bot.IsWithinRadius(target, Math.Max(300, choice.Value.Spell.Range - 50))))
                return false;

            StopMoving();
            Face(target);
            Cast(choice.Value.Spell, choice.Value.Line, target);
            return true;
        }

        /// <summary>Melee hybrids: an instant damage spell between swings when one is ready.</summary>
        private bool TryInstantDamageSpell(GameLiving target)
        {
            (Spell Spell, SpellLine Line, bool PointBlank)? choice = BestDamageSpell(target, instantOnly: true);
            if (choice == null)
                return false;
            Cast(choice.Value.Spell, choice.Value.Line, target);
            return true;
        }

        private void TryStyle()
        {
            if (_bot.styleComponent.NextCombatStyle != null)
                return;

            // CanUseStyle checks every opening: chains, reactive (block/evade/parry...), positional and
            // weapon type. Styles with an opening are the strong ones, so they win when available;
            // otherwise the strongest opener. Keep a little endurance for the next chain.
            AttackData lastAttack = _bot.attackComponent.attackAction?.LastAttackData;
            Style best = null;
            double bestScore = double.MinValue;
            foreach (Style style in _bot.styleComponent.GetStyleList())
            {
                if (style.StealthRequirement)
                    continue;
                if (style.EnduranceCost > 0 && _bot.Endurance < Math.Max(style.EnduranceCost, _bot.MaxEndurance / 5))
                    continue;
                if (!StyleProcessor.CanUseStyle(lastAttack, _bot, style, _bot.ActiveWeapon))
                    continue;

                bool conditional = style.OpeningRequirementType != Style.eOpening.Offensive || style.OpeningRequirementValue != 0
                    || style.AttackResultRequirement != Style.eAttackResultRequirement.Any;
                double score = (conditional ? 1000 : 0) + style.GrowthRate * 100 + style.GrowthOffset + style.SpecLevelRequirement;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = style;
                }
            }

            if (best != null)
                StyleProcessor.TryToUseStyle(_bot, best);
        }

        private void Cast(Spell spell, SpellLine line, GameLiving target)
        {
            StandUp();
            _bot.TargetObject = target;
            if (target != null && target != _bot)
                Face(target);
            // The bot's client cannot answer line-of-sight checks.
            _bot.castingComponent.RequestCastSpell(spell, line, null, null, checkLos: false);
        }

        #endregion

        #region Healing and support

        private bool TryHealGroup()
        {
            if (_heals.Count == 0 && _groupHeals.Count == 0)
                return false;

            List<GameLiving> hurt = GroupMembers()
                .Where(member => member.IsAlive && member.CurrentRegion == _bot.CurrentRegion && member.IsWithinRadius(_bot, 2000)
                    && member.HealthPercent < HealThresholdPercent)
                .OrderBy(member => member.HealthPercent)
                .ToList();
            if (hurt.Count == 0)
                return false;

            // Only dedicated healers top people up; hybrids step in when someone is in trouble.
            if (_bot.Role != BotRole.Healer && hurt[0].HealthPercent > EmergencyHealPercent)
                return false;

            if (hurt.Count >= 3)
            {
                (Spell Spell, SpellLine Line)? groupHeal = FirstCastable(_groupHeals);
                if (groupHeal != null)
                {
                    StopMoving();
                    Cast(groupHeal.Value.Spell, groupHeal.Value.Line, _bot);
                    return true;
                }
            }

            (Spell Spell, SpellLine Line)? heal = FirstCastable(_heals);
            if (heal == null && hurt[0].HealthPercent <= EmergencyHealPercent)
            {
                GameLiving dying = hurt[0];
                if (TryQuickcast(() =>
                {
                    (Spell Spell, SpellLine Line)? quickHeal = FirstCastable(_heals);
                    if (quickHeal == null || !_bot.IsWithinRadius(dying, Math.Max(300, quickHeal.Value.Spell.Range - 50)))
                        return false;
                    StopMoving();
                    Cast(quickHeal.Value.Spell, quickHeal.Value.Line, dying);
                    return true;
                }))
                    return true;
            }
            if (heal == null)
                return false;

            GameLiving patient = hurt[0];
            if (!_bot.IsWithinRadius(patient, Math.Max(300, heal.Value.Spell.Range - 50)))
                return false;

            StopMoving();
            Cast(heal.Value.Spell, heal.Value.Line, patient);
            return true;
        }

        private bool TryResurrectGroupMember()
        {
            if (_resurrect == null || _bot.InCombat || _resurrect.Value.Spell.Power > _bot.Mana
                || _bot.GetSkillDisabledDuration(_resurrect.Value.Spell) > 0)
                return false;

            // Bots get themselves back up; real players get the resurrection prompt.
            GamePlayer dead = GroupMembers().OfType<GamePlayer>()
                .FirstOrDefault(member => member is not BotPlayer && !member.IsAlive
                    && member.CurrentRegion == _bot.CurrentRegion && member.IsWithinRadius(_bot, 1500));
            if (dead == null)
                return false;

            if (!_bot.IsWithinRadius(dead, Math.Max(200, _resurrect.Value.Spell.Range - 50)))
            {
                MoveTowards(new Vector3(dead.X, dead.Y, dead.Z), 150, ThinkInterval);
                return true;
            }

            StopMoving();
            Cast(_resurrect.Value.Spell, _resurrect.Value.Line, dead);
            return true;
        }

        private bool TryBuffGroup(long now)
        {
            if (now < _nextBuffCheck || _buffs.Count == 0)
                return false;
            _nextBuffCheck = now + BuffCheckMilliseconds;

            List<GameLiving> members = GroupMembers()
                .Where(member => member.IsAlive && member.CurrentRegion == _bot.CurrentRegion && member.IsWithinRadius(_bot, 1500))
                .ToList();

            foreach ((Spell spell, SpellLine line) in _buffs)
            {
                if (!CanAfford(spell))
                    continue;

                if (spell.Target == eSpellTarget.SELF)
                {
                    if (!HasEffectOf(_bot, spell))
                    {
                        Cast(spell, line, _bot);
                        return true;
                    }
                    continue;
                }

                if (spell.Target == eSpellTarget.GROUP)
                {
                    if (members.Any(member => !HasEffectOf(member, spell)))
                    {
                        Cast(spell, line, _bot);
                        return true;
                    }
                    continue;
                }

                GameLiving needy = members.FirstOrDefault(member => !HasEffectOf(member, spell)
                    && _bot.IsWithinRadius(member, Math.Max(300, spell.Range - 50)));
                if (needy != null)
                {
                    StopMoving();
                    Cast(spell, line, needy);
                    return true;
                }
            }

            return false;
        }

        private void Rest(GamePlayer owner)
        {
            bool low = _bot.HealthPercent < RestBelowPercent || (_bot.MaxMana > 0 && _bot.ManaPercent < RestBelowPercent);
            bool full = _bot.HealthPercent >= RestUntilPercent && (_bot.MaxMana == 0 || _bot.ManaPercent >= RestUntilPercent);

            if (!_bot.IsSitting && low && !_bot.InCombat && !owner.IsMoving)
                _bot.Sit(true);
            else if (_bot.IsSitting && (full || owner.IsMoving || _bot.InCombat))
                _bot.Sit(false);
        }

        private void StandUp()
        {
            if (_bot.IsSitting)
                _bot.Sit(false);
        }

        private static bool HasEffectOf(GameLiving living, Spell spell)
        {
            foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects())
            {
                Spell active = effect.SpellHandler?.Spell;
                if (active == null)
                    continue;
                if (active.ID == spell.ID || (spell.EffectGroup != 0 && active.EffectGroup == spell.EffectGroup)
                    || (active.SpellType == spell.SpellType && active.SpellType != eSpellType.Unknown && spell.IsBuff && active.IsBuff))
                    return true;
            }
            return false;
        }

        private (Spell Spell, SpellLine Line)? FirstCastable(List<(Spell Spell, SpellLine Line)> spells)
        {
            foreach ((Spell spell, SpellLine line) in spells)
            {
                if (CanAfford(spell))
                    return (spell, line);
            }
            return null;
        }

        private void CacheSpells()
        {
            _spellsCachedAt = GameLoop.GameLoopTime;
            _heals.Clear();
            _groupHeals.Clear();
            _nukes.Clear();
            _pbaes.Clear();
            _shots.Clear();
            _buffs.Clear();
            _resurrect = null;

            // List casters (wizards...) keep spells in list lines; spec-line casters (clerics, healers,
            // hybrids) have theirs among the usable skills, paired with their line.
            List<(Spell Spell, SpellLine Line)> all = new();
            foreach ((SpellLine line, List<Skill> skills) in _bot.GetAllUsableListSpells(true))
            {
                foreach (Skill skill in skills)
                {
                    if (skill is Spell spell)
                        all.Add((spell, line));
                }
            }
            foreach ((Skill skill, Skill line) in _bot.GetAllUsableSkills(true))
            {
                if (skill is Spell spell && line is SpellLine spellLine && !all.Any(entry => entry.Spell.ID == spell.ID))
                    all.Add((spell, spellLine));
            }

            // Keep the strongest of each kind; lower ranks are only fallbacks for mana.
            foreach ((Spell spell, SpellLine line) in all.OrderByDescending(entry => entry.Spell.Level))
            {
                if (IsUsableShot(spell))
                {
                    _shots.Add((spell, line));
                    continue;
                }

                switch (spell.SpellType)
                {
                    case eSpellType.Heal:
                    case eSpellType.CombatHeal:
                    case eSpellType.OmniHeal:
                        if (spell.Target == eSpellTarget.GROUP)
                            _groupHeals.Add((spell, line));
                        else if (spell.Target is eSpellTarget.REALM or eSpellTarget.SELF && spell.Duration == 0)
                            _heals.Add((spell, line));
                        break;
                    case eSpellType.SpreadHeal:
                        _groupHeals.Add((spell, line));
                        break;
                    case eSpellType.Resurrect:
                        _resurrect ??= (spell, line);
                        break;
                    case eSpellType.DirectDamage:
                    case eSpellType.DirectDamageWithDebuff:
                    case eSpellType.Bolt:
                    case eSpellType.Lifedrain:
                    case eSpellType.DamageOverTime:
                        if (spell.Target == eSpellTarget.ENEMY && spell.IsPBAoE && !spell.IsPulsing)
                            _pbaes.Add((spell, line));
                        else if (spell.Target == eSpellTarget.ENEMY && !spell.IsPulsing)
                            _nukes.Add((spell, line));
                        break;
                    default:
                        if (IsUsefulBuff(spell) && !_buffs.Any(existing => existing.Spell.SpellType == spell.SpellType && existing.Spell.Target == spell.Target))
                            _buffs.Add((spell, line));
                        break;
                }
            }

            _shots.Sort((a, b) => b.Spell.Damage.CompareTo(a.Spell.Damage));

            // Ice (cold) first, then by damage.
            _pbaes.Sort((a, b) =>
            {
                int cold = (b.Spell.DamageType == eDamageType.Cold).CompareTo(a.Spell.DamageType == eDamageType.Cold);
                return cold != 0 ? cold : b.Spell.Damage.CompareTo(a.Spell.Damage);
            });

            // Damage over time first so it ticks while nukes land (it is skipped once on the target);
            // then the most damage per second of casting, so quick nukes beat slow ones of similar damage.
            _nukes.Sort((a, b) =>
            {
                int dot = (b.Spell.SpellType == eSpellType.DamageOverTime).CompareTo(a.Spell.SpellType == eSpellType.DamageOverTime);
                return dot != 0 ? dot : DamagePerSecond(b.Spell).CompareTo(DamagePerSecond(a.Spell));
            });
        }

        /// <summary>
        /// Classic archery shots (the bow spec line's Archery spells, paid with endurance). Not the hybrid
        /// shots or quiver auto-fire. Critical shot needs stealth, which bots don't use.
        /// </summary>
        private static bool IsUsableShot(Spell spell)
        {
            return spell.SpellType switch
            {
                eSpellType.Archery => spell.LifeDrainReturn != (int) DOL.GS.Spells.Archery.eShotType.Critical,
                eSpellType.ArcheryDoT => true,
                _ => false
            };
        }

        private static double DamagePerSecond(Spell spell)
        {
            // Instants still cost the global cooldown.
            double seconds = Math.Max(spell.CastTime, 1000) / 1000.0;
            double damage = spell.Damage;
            // Damage over time arrives slowly and monsters often die before it all lands: count half of it.
            if (spell.SpellType == eSpellType.DamageOverTime && spell.Frequency > 0)
                damage *= Math.Max(1, spell.Duration / spell.Frequency) * 0.5;
            return damage / seconds;
        }

        private static bool IsUsefulBuff(Spell spell)
        {
            if (!spell.IsBuff || spell.IsPulsing || spell.IsConcentration || spell.Duration < 60000)
                return false;
            if (spell.Target is not (eSpellTarget.SELF or eSpellTarget.GROUP or eSpellTarget.REALM))
                return false;
            string type = spell.SpellType.ToString();
            return !type.StartsWith("Summon", StringComparison.Ordinal) && spell.SpellType is not (eSpellType.Pet or eSpellType.Charm);
        }

        #endregion

        #region Death

        private void ThinkDead(long now)
        {
            if (_diedAt == 0)
                _diedAt = now;

            // Following an owner out of the region needs a living body.
            bool ownerLeft = Owner.CurrentRegion != _bot.CurrentRegion && Owner.IsAlive;
            bool settled = now - _diedAt >= ReviveAfterDeathMilliseconds
                && !AnyGroupMemberInCombatWithin(ReviveAfterCombatMilliseconds);
            if (ownerLeft || settled)
                Revive();
        }

        private void Revive()
        {
            _diedAt = 0;
            _bot.TempProperties.SetProperty(GamePlayer.RESURRECT_REZ_SICK_EFFECTIVENESS, 0.0);
            _bot.Health = _bot.MaxHealth / 2;
            _bot.Mana = _bot.MaxMana / 2;
            _bot.Endurance = _bot.MaxEndurance / 2;
            _bot.StopReleaseTimer();
            _bot.StateFlags &= ~PlayerPositionUpdateHandler.StateFlags.DEAD;
            _bot.Notify(GamePlayerEvent.Revive, _bot);
            _bot.Out.SendPlayerRevive(_bot);
            _bot.OnPositionUpdateFromPacket(new(_bot.X, _bot.Y, _bot.Z));
            Say("I'm back on my feet.");
        }

        #endregion

        #region Movement

        private bool FollowOwner(GamePlayer owner, long elapsed)
        {
            int distance = (int) _bot.GetDistanceTo(owner);
            if (distance > TeleportToOwnerDistance)
            {
                TeleportToOwner(owner);
                return true;
            }

            if (distance <= FollowDistance + (_moving ? 0 : FollowSlack))
                return false;

            // Path to the owner, not to a spot beside them: in tunnels a side spot lies inside rock and
            // snaps onto the wrong corridor. Each bot stops a little further back so they don't stack.
            MoveTowards(new Vector3(owner.X, owner.Y, owner.Z), FollowStopDistance(owner), elapsed);
            return true;
        }

        private int FollowStopDistance(GamePlayer owner)
        {
            IReadOnlyList<BotPlayer> bots = BotManager.GetSummoned(owner);
            int index = 0;
            for (int i = 0; i < bots.Count; i++)
            {
                if (bots[i] == _bot)
                    index = i;
            }
            return FollowDistance - 60 + index * 35;
        }

        private void FollowAcrossRegions(GamePlayer owner)
        {
            // Never walk into a Time Trial the bot is not on the roster of: the instance would send it home.
            if (owner.CurrentRegion is TimeTrialInstance && !TimeTrialService.Instance.IsOnRoster(_bot, owner.CurrentRegion))
                return;

            if (!owner.IsAlive || owner.ObjectState != GameObject.eObjectState.Active)
                return;

            TeleportToOwner(owner);
        }

        private void TeleportToOwner(GamePlayer owner)
        {
            StandUp();
            _bot.attackComponent.StopAttack();
            _bot.MoveTo(owner.CurrentRegionID, owner.X, owner.Y, owner.Z, owner.Heading);
        }

        private void MoveTowards(Vector3 goal, int stopDistance, long elapsed)
        {
            StandUp();
            long now = GameLoop.GameLoopTime;
            Vector3 position = new(_bot.X, _bot.Y, _bot.Z);

            if (Vector2.Distance(new(position.X, position.Y), new(goal.X, goal.Y)) <= stopDistance)
            {
                StopMoving();
                return;
            }

            if (_path.Count == 0 || Vector3.Distance(goal, _pathGoal) > 96 || now - _pathPlottedAt > PathReplotMilliseconds)
            {
                PlotPath(position, goal);

                // No way to walk to the owner (e.g. they jumped down a ledge): catch up the way a stuck bot does.
                GamePlayer owner = Owner;
                if (_path.Count == 0 && owner != null && owner.CurrentRegion == _bot.CurrentRegion
                    && Vector2.Distance(new(goal.X, goal.Y), new(owner.X, owner.Y)) < 400 && !_bot.IsWithinRadius(owner, 400))
                {
                    TeleportToOwner(owner);
                    return;
                }
            }

            if (!_moving)
            {
                _stuckCheckPosition = position;
                _stuckCheckTime = now;
            }
            else if (now - _stuckCheckTime > StuckMilliseconds)
            {
                if (Vector3.Distance(position, _stuckCheckPosition) < 50 && Owner != null)
                {
                    TeleportToOwner(Owner);
                    return;
                }
                _stuckCheckPosition = position;
                _stuckCheckTime = now;
            }

            float step = Math.Max(1, (int) _bot.MaxSpeed) * elapsed / 1000f;
            Vector3 next = position;
            while (step > 0 && _path.Count > 0)
            {
                Vector3 waypoint = _path[0];
                float distance = Vector3.Distance(next, waypoint);
                if (distance <= step)
                {
                    next = waypoint;
                    step -= distance;
                    _path.RemoveAt(0);
                    continue;
                }

                next += (waypoint - next) / distance * step;
                step = 0;
            }

            if (next == position)
            {
                StopMoving();
                return;
            }

            _bot.Heading = _bot.GetHeading((int) next.X, (int) next.Y);
            _bot.CurrentSpeed = _bot.MaxSpeed;
            _moving = true;
            _bot.OnPositionUpdateFromPacket(next);
            _bot.OnHeadingPacketReceived();
        }

        /// <summary>The spells this bot found, for /bot debug.</summary>
        public string SpellSummary => $"{_heals.Count} heals, {_groupHeals.Count} group heals, {_nukes.Count} nukes, {_pbaes.Count} pbaoe, {_shots.Count} shots, {_buffs.Count} buffs, rez: {(_resurrect != null ? "yes" : "no")}";

        /// <summary>What the last path request did, for /bot debug.</summary>
        public string LastPathInfo { get; private set; } = "no path requested yet";

        private void PlotPath(Vector3 start, Vector3 goal)
        {
            _path.Clear();
            _pathGoal = goal;
            _pathPlottedAt = GameLoop.GameLoopTime;

            Zone zone = _bot.CurrentZone;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (zone == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
            {
                // No navmesh here: walk straight.
                _path.Add(goal);
                LastPathInfo = $"zone {zone?.ID} (skin {zone?.ZoneSkinID}) has no navmesh: walking straight";
                return;
            }

            // Pass the real positions, as NPCs do: Detour finds the polygon under each with its own small
            // search box. Snapping with a big range first can pick a tunnel above or below in a layered
            // dungeon, and the bot then walks through rock to reach it.
            Vector3 rawGoal = goal;
            WrappedPathfindingNode[] nodes = new WrappedPathfindingNode[512]; // Same size the NPC pathfinder uses.
            PathfindingResult result = pathing.GetPathStraight(zone, start, goal, pathing.DefaultFilters, nodes);

            // A target standing just off the mesh (e.g. against a wall): retry with it nudged onto the mesh nearby.
            if (result.Status is not (PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound)
                && pathing.TrySnapToMesh(zone, ref goal, 64))
                result = pathing.GetPathStraight(zone, start, goal, pathing.DefaultFilters, nodes);

            // BufferTooSmall leaves the buffer unfilled, so it is a failure here, not a usable path.
            LastPathInfo = $"{result.Status}, {result.NodeCount} nodes; start {Fmt(start)}, goal {Fmt(rawGoal)}->{Fmt(goal)}";
            if (result.Status is not (PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound))
                return; // Never cut through walls; the stuck check teleports the bot if this lasts.

            int count = Math.Min(result.NodeCount, nodes.Length);
            for (int i = 1; i < count; i++) // Node 0 is the start.
                _path.Add(nodes[i].Position);
            if (_path.Count > 0)
                LastPathInfo += $"; next {Fmt(_path[0])}";
        }

        /// <summary>
        /// The navmesh floor under <paramref name="position"/>, so bots stand on the ground instead of
        /// keeping the height they were given. Unchanged where the zone has no navmesh.
        /// </summary>
        private Vector3 SnapToGround(Vector3 position)
        {
            Zone zone = _bot.CurrentZone;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (zone == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
                return position;

            // Look a little above too: stepping up a slope puts the floor above the old height.
            Vector3? floor = pathing.GetFloorBeneath(zone, position + new Vector3(0, 0, 64), 1024, pathing.DefaultFilters);
            if (floor.HasValue)
                return floor.Value;

            Vector3 snapped = position;
            return pathing.TrySnapToMesh(zone, ref snapped, 128) ? snapped : position;
        }

        private static string Fmt(Vector3 v) => $"({v.X:0},{v.Y:0},{v.Z:0})";

        private void StopMoving()
        {
            if (!_moving)
                return;

            _moving = false;
            ClearPath();
            _bot.CurrentSpeed = 0;
            _bot.OnPositionUpdateFromPacket(new(_bot.X, _bot.Y, _bot.Z));
        }

        private void ClearPath()
        {
            _path.Clear();
            _pathPlottedAt = 0;
        }

        private void Face(GameObject target)
        {
            ushort heading = _bot.GetHeading(target);
            if (heading == _bot.Heading)
                return;
            _bot.Heading = heading;
            _bot.OnHeadingPacketReceived();
        }

        #endregion

        #region Group helpers

        private List<GameLiving> GroupMembers()
        {
            return _bot.Group?.GetMembersInTheGroup() ?? new List<GameLiving> { _bot, Owner };
        }

        private bool AnyGroupMemberInCombat()
        {
            return GroupMembers().Any(member => member.IsAlive && member.InCombat && member.CurrentRegion == _bot.CurrentRegion);
        }

        private bool AnyGroupMemberInCombatWithin(int milliseconds)
        {
            return GroupMembers().Any(member => member != _bot && member.IsAlive && member.InCombatInLast(milliseconds));
        }

        private void Say(string text)
        {
            Owner?.Out.SendMessage($"{_bot.Name} says to the group, \"{text}\"", PacketHandler.eChatType.CT_Group, PacketHandler.eChatLoc.CL_ChatWindow);
        }

        #endregion
    }
}
