using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS.Styles;

namespace DOL.GS.Bots
{
    /// <summary>
    /// What a bot does beyond "hit it" and "nuke it": the tricks of its class a player would use.
    /// Casters open from range, snare or root what runs at them and step back out of melee; pet
    /// classes keep a pet and send it in; crowd controllers mezz adds; tanks taunt what goes for
    /// others; melee move to the back or side for positional styles; a soloer losing a fight runs.
    /// </summary>
    public sealed partial class BotBrain
    {
        private const int OnMeRange = 400;
        private const int KiteDistance = 900;
        private const int FleeBelowHealthPercent = 25;
        private const int FleeIfEnemyAbovePercent = 40;
        private const int FleeMilliseconds = 8000;
        private const int FleeAgainAfterMilliseconds = 30_000;
        private const int CrowdControlIntervalMilliseconds = 2500;
        private const int PositionalReach = 70;

        private readonly List<(Spell Spell, SpellLine Line)> _snares = new();
        private readonly List<(Spell Spell, SpellLine Line)> _roots = new();
        private readonly List<(Spell Spell, SpellLine Line)> _mezzes = new();
        private readonly List<(Spell Spell, SpellLine Line)> _stuns = new();
        private readonly List<(Spell Spell, SpellLine Line)> _taunts = new();
        private (Spell Spell, SpellLine Line)? _pet;
        // Theurgist elementals: short-lived pets summoned at each target, one of each kind in turn.
        private readonly List<(Spell Spell, SpellLine Line)> _thrownPets = new();
        private int _nextThrownPet;
        private const int MaxThrownPets = 4;
        private (Spell Spell, SpellLine Line)? _curePoison;
        private (Spell Spell, SpellLine Line)? _cureDisease;
        private long _nextGuardCheck;
        private GameLiving _positionTarget;
        private long _positionSince;
        private const int PositioningGiveUpMilliseconds = 3000;

        private long _fleeUntil;
        private long _lastFleeAt = -FleeAgainAfterMilliseconds;
        private GameLiving _fleeFrom;
        private long _nextCrowdControl;

        /// <summary>Combat pets a bot keeps out: summoned once, then sent at each target.</summary>
        private static readonly HashSet<eSpellType> KeptPets = new()
        {
            eSpellType.SummonSpiritFighter, eSpellType.SummonDruidPet, eSpellType.SummonHunterPet,
            eSpellType.SummonUnderhill, eSpellType.SummonCommander, eSpellType.SummonSimulacrum,
            eSpellType.SummonElemental
        };

        /// <summary>What the bot's tactics found, for /autobot info and /bot debug.</summary>
        public string TacticsSummary => $"{_snares.Count} snares, {_roots.Count} roots, {_mezzes.Count} mezzes, {_stuns.Count} stuns, {_taunts.Count} taunts, pet: {(_pet != null ? _pet.Value.Spell.Name : "none")}";

        /// <summary>What the bot last did with its tactics, for /autobot info.</summary>
        public string LastTactic { get; private set; } = string.Empty;

        private void ClearTactical()
        {
            _snares.Clear();
            _roots.Clear();
            _mezzes.Clear();
            _stuns.Clear();
            _taunts.Clear();
            _pet = null;
            _thrownPets.Clear();
            _minions.Clear();
            _curePoison = null;
            _cureDisease = null;
        }

        /// <summary>Sorts crowd control and pet spells into their lists. Spells arrive strongest first.</summary>
        private bool ClassifyTactical(Spell spell, SpellLine line)
        {
            if (KeptPets.Contains(spell.SpellType))
            {
                _pet ??= (spell, line);
                return true;
            }

            // Bonedancer minions: the strongest spell of each kind. Each line has two kinds alternating
            // rank by rank, told apart by the name ("Bone Guard" / "Bonemender").
            if (spell.SpellType == eSpellType.SummonMinion)
            {
                if (!_minions.Any(known => MinionKind(known.Spell, known.Line) == MinionKind(spell, line)))
                    _minions.Add((spell, line));
                return true;
            }

            // Strongest first: keep the first of each kind (earth, ice, air go by the spell's name).
            if (spell.SpellType == eSpellType.SummonTheurgistPet)
            {
                string kind = ThrownPetKind(spell);
                if (!_thrownPets.Any(known => ThrownPetKind(known.Spell) == kind))
                    _thrownPets.Add((spell, line));
                return true;
            }

            if (spell.SpellType == eSpellType.CurePoison && spell.Target is eSpellTarget.REALM or eSpellTarget.GROUP or eSpellTarget.SELF)
            {
                _curePoison ??= (spell, line);
                return true;
            }
            if (spell.SpellType == eSpellType.CureDisease && spell.Target is eSpellTarget.REALM or eSpellTarget.GROUP or eSpellTarget.SELF)
            {
                _cureDisease ??= (spell, line);
                return true;
            }

            if (spell.Target != eSpellTarget.ENEMY || spell.IsPulsing)
                return false;

            switch (spell.SpellType)
            {
                case eSpellType.SpeedDecrease:
                case eSpellType.UnbreakableSpeedDecrease:
                case eSpellType.DamageSpeedDecrease:
                case eSpellType.DamageSpeedDecreaseNoVariance:
                    if (spell.IsPBAoE)
                        return false;
                    (spell.Value >= 99 ? _roots : _snares).Add((spell, line));
                    return true;
                case eSpellType.Mesmerize:
                    if (!spell.IsPBAoE)
                        _mezzes.Add((spell, line));
                    return true;
                case eSpellType.Stun:
                    if (!spell.IsPBAoE)
                        _stuns.Add((spell, line));
                    return true;
                case eSpellType.Taunt:
                    _taunts.Add((spell, line));
                    return true;
                default:
                    return false;
            }
        }

        #region Before and during fights

        /// <summary>Healers: cure poison and disease on the group, as soon as someone has it.</summary>
        private bool TryCureGroup()
        {
            if (_curePoison == null && _cureDisease == null)
                return false;

            foreach (GameLiving member in GroupMembers())
            {
                if (!member.IsAlive || member.CurrentRegion != _bot.CurrentRegion || !_bot.IsWithinRadius(member, 1500))
                    continue;

                if (_cureDisease != null && member.effectListComponent.ContainsEffectForEffectType(eEffect.Disease) && CanAfford(_cureDisease.Value.Spell))
                {
                    CastCure(_cureDisease.Value, member, "cured disease on");
                    return true;
                }

                if (_curePoison != null && IsPoisoned(member) && CanAfford(_curePoison.Value.Spell))
                {
                    CastCure(_curePoison.Value, member, "cured poison on");
                    return true;
                }
            }
            return false;
        }

        private void CastCure((Spell Spell, SpellLine Line) cure, GameLiving member, string what)
        {
            StopMoving();
            Cast(cure.Spell, cure.Line, cure.Spell.Target == eSpellTarget.SELF ? _bot : member);
            LastTactic = $"{what} {member.Name}";
        }

        /// <summary>Poisons are damage over time from an enemy.</summary>
        private static bool IsPoisoned(GameLiving living)
        {
            foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects())
            {
                if (effect.SpellHandler?.Spell?.SpellType == eSpellType.DamageOverTime && effect.SpellHandler.Caster is GameNPC)
                    return true;
            }
            return false;
        }

        /// <summary>Tanks with Guard keep it on the group's healer (or, without one, its caster).</summary>
        private void TryGuardHealer(long now)
        {
            if (now < _nextGuardCheck || _bot.Role != BotRole.Tank || _bot.Group == null || !_bot.HasAbility(Abilities.Guard))
                return;
            _nextGuardCheck = now + 10_000;

            GameLiving ward = GroupMembers().OfType<BotPlayer>().FirstOrDefault(member => member != _bot && member.IsAlive && member.Role == BotRole.Healer)
                ?? GroupMembers().OfType<BotPlayer>().FirstOrDefault(member => member != _bot && member.IsAlive && member.Role == BotRole.Caster);
            if (ward == null || !_bot.IsWithinRadius(ward, 1000))
                return;

            SkillHandler.GuardAbilityHandler.CheckExistingEffectsOnTarget(_bot, ward, false, out bool ours, out GuardECSGameEffect other);
            if (ours || other != null)
                return;

            SkillHandler.GuardAbilityHandler.CancelOurEffectThenAddOnTarget(_bot, ward);
            LastTactic = $"guarding {ward.Name}";
        }

        private static string MinionKind(Spell spell, SpellLine line) => $"{line.KeyName}|{spell.Name.Contains("Bone ", StringComparison.Ordinal)}";

        /// <summary>Bonedancer minion spells, one per kind, summoned in turn under the commander.</summary>
        private readonly List<(Spell Spell, SpellLine Line)> _minions = new();
        private int _nextMinion;
        /// <summary>A commander controls minions whose levels add up to at most this.</summary>
        private const int MinionLevelBudget = 75;

        /// <summary>
        /// Out of combat with the commander out: fill its free minion slots, a different kind each time,
        /// within its level budget. Bonedancers fought with the commander alone.
        /// </summary>
        private bool TrySummonMinion()
        {
            if (_minions.Count == 0 || _bot.ControlledBrain?.Body is not GameNPC commander || !commander.IsAlive)
                return false;
            IControlledBrain[] slots = commander.ControlledNpcList;
            if (slots == null || commander.PetCount >= slots.Length)
                return false;

            int used = slots.Sum(slot => slot?.Body is { IsAlive: true } body ? body.Level : 0);
            for (int tries = 0; tries < _minions.Count; tries++)
            {
                (Spell spell, SpellLine line) = _minions[_nextMinion++ % _minions.Count];
                int level = (int) Math.Min(_bot.Level * spell.Damage * -0.01, spell.Value);
                if (used + level > MinionLevelBudget || !CanAfford(spell))
                    continue;
                StopMoving();
                Cast(spell, line, _bot);
                LastTactic = $"summoned {spell.Name}";
                return true;
            }
            return false;
        }

        /// <summary>Out of combat: get the pet out, as pet classes do before anything else.</summary>
        private bool TrySummonPet()
        {
            if (_pet != null && _bot.ControlledBrain != null)
                return TrySummonMinion();
            if (_pet == null || _bot.ControlledBrain != null || !CanAfford(_pet.Value.Spell))
                return false;

            StopMoving();
            Cast(_pet.Value.Spell, _pet.Value.Line, _bot);
            LastTactic = $"summoned {_pet.Value.Spell.Name}";
            return true;
        }

        /// <summary>
        /// The class's tricks for this fight, before the usual attack. True when the bot did something
        /// this think (cast, moved), so <see cref="Engage"/> should not also act.
        /// </summary>
        private bool TryTactics(GameLiving target, long elapsed)
        {
            SendPet(target);

            if (TryFlee(target, elapsed))
                return true;

            if (TryCrowdControlAdd(target))
                return true;

            if (TryThrowPet(target, elapsed))
                return true;

            switch (_bot.Role)
            {
                case BotRole.Caster:
                    return TryCasterTactics(target, elapsed);
                case BotRole.Tank:
                    return TryTaunt(target);
                case BotRole.Melee:
                    return TryPositional(target, elapsed);
                default:
                    return false;
            }
        }

        private static string ThrownPetKind(Spell spell)
        {
            foreach (string kind in new[] { "earth", "ice", "air" })
            {
                if (spell.Name.Contains(kind, StringComparison.OrdinalIgnoreCase))
                    return kind;
            }
            return spell.Name;
        }

        /// <summary>
        /// Theurgists fight with elementals: summon one at the target, each kind in turn, while fewer
        /// than a few are out. Their nukes cover the rest.
        /// </summary>
        private bool TryThrowPet(GameLiving target, long elapsed)
        {
            if (_thrownPets.Count == 0 || _bot.PetCount >= Math.Min(MaxThrownPets, ServerProperties.Properties.THEURGIST_PET_CAP))
                return false;

            for (int tries = 0; tries < _thrownPets.Count; tries++)
            {
                (Spell spell, SpellLine line) = _thrownPets[_nextThrownPet % _thrownPets.Count];
                _nextThrownPet++;
                if (!CanAfford(spell))
                    continue;

                int range = Math.Max(300, spell.Range - 100);
                if (!_bot.IsWithinRadius(target, range))
                {
                    MoveTowards(new Vector3(target.X, target.Y, target.Z), range - 100, elapsed);
                    return true;
                }

                StopMoving();
                Face(target);
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                Cast(spell, line, target);
                LastTactic = $"summoned {spell.Name} at {target.Name}";
                return true;
            }
            return false;
        }

        private void SendPet(GameLiving target)
        {
            IControlledBrain pet = _bot.ControlledBrain;
            if (pet?.Body == null || !pet.Body.IsAlive || pet.Body.TargetObject == target)
                return;
            pet.Attack(target);
        }

        /// <summary>
        /// Casters: open on a fresh monster with a snare so it arrives slowly; when something reaches
        /// them, root it and step back, stun it, or fall back on instant spells, instead of standing in
        /// melee having every cast interrupted.
        /// </summary>
        private bool TryCasterTactics(GameLiving target, long elapsed)
        {
            bool onMe = target.TargetObject == _bot && target.IsWithinRadius(_bot, OnMeRange);
            bool alone = !HasOtherTank();

            if (!onMe)
            {
                // The opener: slow it before it starts running at us. Only worth it without a tank to hold it.
                if (alone && !target.InCombat && !IsSlowed(target) && TryCastAt(_snares, target, elapsed, "snared"))
                    return true;
                return false;
            }

            if (!IsSlowed(target) && !target.IsCrowdControlled)
            {
                if (TryCastAt(_roots, target, elapsed, "rooted"))
                    return true;
                if (TryCastAt(_stuns, target, elapsed, "stunned"))
                    return true;
                if (TryCastAt(_snares, target, elapsed, "snared"))
                    return true;
            }

            // Held in place or slowed: get out of melee and cast from range.
            if (alone && (IsRooted(target) || target.IsCrowdControlled || IsSlowed(target)) && target.IsWithinRadius(_bot, OnMeRange))
            {
                if (MoveAway(target, KiteDistance, elapsed))
                {
                    LastTactic = "backing off";
                    return true;
                }
            }

            // Still in melee: instants can't be interrupted.
            if (TryInstantDamageSpell(target))
            {
                LastTactic = "instant spell in melee";
                return true;
            }
            return false;
        }

        /// <summary>Tanks: pull back what turned on someone else with a taunt.</summary>
        private bool TryTaunt(GameLiving target)
        {
            if (target.TargetObject is not GameLiving victim || victim == _bot || !GroupMembers().Contains(victim))
                return false;
            return TryCastAt(_taunts, target, 0, "taunted", walk: false);
        }

        /// <summary>
        /// Melee: while someone else holds the monster, stand behind or beside it when the bot has a
        /// positional style for that spot.
        /// </summary>
        private bool TryPositional(GameLiving target, long elapsed)
        {
            if (target.TargetObject == _bot || target.TargetObject is not GameLiving || target.IsMoving)
                return false;

            Style.eOpeningPosition? position = null;
            foreach (Style style in _bot.styleComponent.GetStyleList())
            {
                if (style.OpeningRequirementType != Style.eOpening.Positional)
                    continue;
                Style.eOpeningPosition wanted = (Style.eOpeningPosition) style.OpeningRequirementValue;
                if (wanted == Style.eOpeningPosition.Back)
                {
                    position = wanted;
                    break;
                }
                if (wanted == Style.eOpeningPosition.Side)
                    position = wanted;
            }

            if (position == null)
                return false;

            // Try for the spot a few seconds; a monster that keeps turning isn't worth chasing round, just hit it.
            long now = GameLoop.GameLoopTime;
            if (_positionTarget != target)
            {
                _positionTarget = target;
                _positionSince = now;
            }
            if (now - _positionSince > PositioningGiveUpMilliseconds)
                return false;

            ushort heading = (ushort) (position == Style.eOpeningPosition.Back ? target.Heading + 2048 : target.Heading + 1024);
            Point2D spot = target.GetPointFromHeading((ushort) (heading & 0xFFF), PositionalReach);
            if (Vector2.Distance(new(_bot.X, _bot.Y), new(spot.X, spot.Y)) <= 40)
                return false;

            MoveTowards(new Vector3(spot.X, spot.Y, target.Z), 20, elapsed);
            LastTactic = $"moving to its {position.Value.ToString().ToLowerInvariant()}";
            return true;
        }

        /// <summary>Crowd controllers in a group: mezz (or stun) an extra monster nobody is fighting yet.</summary>
        private bool TryCrowdControlAdd(GameLiving target)
        {
            if (_mezzes.Count == 0 || GameLoop.GameLoopTime < _nextCrowdControl || _bot.Group == null)
                return false;
            // A group that pulls packs kills them together with area damage, which would only break the mezz.
            if (Party != null && Party.PackCapacity() > 1)
                return false;

            List<GameLiving> members = GroupMembers();
            List<GameNPC> onUs = new();
            foreach (GameNPC npc in _bot.GetNPCsInRadius(ThreatScanRadius))
            {
                if (npc.IsAlive && npc.InCombat && !npc.IsCrowdControlled && npc.TargetObject is GameLiving victim && members.Contains(victim))
                    onUs.Add(npc);
            }
            // Only an add is mezzed: with one monster on the group, putting it to sleep just stalls the fight.
            if (onUs.Count < 2)
                return false;

            GameLiving leaderTarget = Party?.Leader?.TargetObject as GameLiving;
            foreach (GameNPC npc in onUs)
            {
                // Never the monster being fought or brought back to camp: the pull, or what the leader is on.
                if (npc == target || npc == leaderTarget || (Party != null && Party.IsPullTarget(npc)))
                    continue;
                if (npc.effectListComponent.ContainsEffectForEffectType(eEffect.MezImmunity))
                    continue;
                // Leave alone what someone is already beating on.
                if (members.Any(member => member.TargetObject == npc && member.attackComponent.AttackState))
                    continue;
                if (!GameServer.ServerRules.IsAllowedToAttack(_bot, npc, true))
                    continue;

                if (TryCastAt(_mezzes, npc, 0, "mezzed", walk: false))
                {
                    _nextCrowdControl = GameLoop.GameLoopTime + CrowdControlIntervalMilliseconds;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// A soloer about to die to a monster that is still healthy runs for it; monsters give up the
        /// chase after a while. Groups fight on: someone heals or revives.
        /// </summary>
        private bool TryFlee(GameLiving target, long elapsed)
        {
            // A prior PvE retreat must not override the party's shared player retaliation.
            if (Party != null && Party.IsPlayerRetaliationTarget(target))
                return false;
            long now = GameLoop.GameLoopTime;

            // Something far too strong for the party is on us: everyone runs, whatever their health.
            if (Party != null && target is GameNPC strong && strong.HealthPercent > 30 && strong.InCombat
                && Party.IsFightingUs(strong) && Party.IsOverpowering(strong))
                Party.Retreat(strong, now, FleeMilliseconds);

            if (Party?.RetreatFrom is GameNPC danger && now < Party.RetreatUntil && danger.IsAlive
                && danger.IsWithinRadius(_bot, 2000) && (danger.TargetObject == _bot || _bot.IsWithinRadius(danger, 900)))
            {
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                MoveAway(danger, 1500, elapsed);
                LastTactic = $"running from {danger.Name}";
                return true;
            }
            if (now < _fleeUntil && _fleeFrom != null)
            {
                if (!_fleeFrom.IsAlive || _fleeFrom.TargetObject != _bot || !_fleeFrom.IsWithinRadius(_bot, 1500))
                {
                    _fleeUntil = 0;
                    _fleeFrom = null;
                    return false;
                }
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                MoveAway(_fleeFrom, 1200, elapsed);
                return true;
            }

            if (Party == null || Party.Members.Count > 2 || now - _lastFleeAt < FleeAgainAfterMilliseconds)
                return false;
            if (_bot.HealthPercent >= FleeBelowHealthPercent || target.HealthPercent <= FleeIfEnemyAbovePercent || target.TargetObject != _bot)
                return false;
            if (FirstCastable(_heals) != null)
                return false;

            _fleeFrom = target;
            _fleeUntil = now + FleeMilliseconds;
            _lastFleeAt = now;
            LastTactic = $"fleeing from {target.Name}";
            Say("I'm running!");
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            MoveAway(target, 1200, elapsed);
            return true;
        }

        #endregion

        #region Helpers

        private bool HasOtherTank()
        {
            return GroupMembers().Any(member => member != _bot && member.IsAlive
                && (member is BotPlayer { Role: BotRole.Tank or BotRole.Melee } || (member is GamePlayer player && player is not BotPlayer)));
        }

        private static bool IsRooted(GameLiving living) => living.MaxSpeed <= 1;

        private static bool IsSlowed(GameLiving living) => living.MaxSpeedBase > 0 && living.MaxSpeed < living.MaxSpeedBase * 0.8;

        /// <summary>Casts the first affordable spell of <paramref name="spells"/> at <paramref name="target"/>, walking into range first if allowed.</summary>
        private bool TryCastAt(List<(Spell Spell, SpellLine Line)> spells, GameLiving target, long elapsed, string what, bool walk = true)
        {
            (Spell Spell, SpellLine Line)? choice = FirstCastable(spells);
            if (choice == null || HasEffectOf(target, choice.Value.Spell))
                return false;

            int range = Math.Max(300, choice.Value.Spell.Range - 50);
            if (!_bot.IsWithinRadius(target, range))
            {
                if (!walk)
                    return false;
                MoveTowards(new Vector3(target.X, target.Y, target.Z), range - 100, elapsed);
                return true;
            }

            StopMoving();
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            Cast(choice.Value.Spell, choice.Value.Line, target);
            LastTactic = $"{what} {target.Name}";
            return true;
        }

        /// <summary>Walks directly away from <paramref name="from"/>, or at an angle when a wall is behind.</summary>
        private bool MoveAway(GameLiving from, int distance, long elapsed)
        {
            Vector2 away = new(_bot.X - from.X, _bot.Y - from.Y);
            if (away.LengthSquared() < 1)
                away = new Vector2(1, 0);
            away = Vector2.Normalize(away);

            foreach (float degrees in new[] { 0f, 45f, -45f, 90f, -90f })
            {
                float radians = degrees * MathF.PI / 180f;
                Vector2 direction = new(away.X * MathF.Cos(radians) - away.Y * MathF.Sin(radians), away.X * MathF.Sin(radians) + away.Y * MathF.Cos(radians));
                Vector3 goal = new(_bot.X + direction.X * distance, _bot.Y + direction.Y * distance, _bot.Z);
                MoveTowards(goal, 50, elapsed);
                if (_moving)
                    return true;
            }
            return false;
        }

        /// <summary>Mezzed monsters nearby, which area damage would wake.</summary>
        private bool MezzedNear(GameObject center, int radius)
        {
            if (radius <= 0)
                return false;
            foreach (GameNPC npc in center.GetNPCsInRadius((ushort) radius))
            {
                if (npc.IsAlive && npc.IsMezzed)
                    return true;
            }
            return false;
        }

        #endregion
    }
}
