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
    /// others; melee move to the back or side for positional styles; members under attack are helped where they stand.
    /// </summary>
    public sealed partial class BotBrain
    {
        private const int OnMeRange = 400;
        private const int KiteDistance = 900;
        private const int CrowdControlIntervalMilliseconds = 2500;
        private const int PositionalReach = 70;

        private readonly List<(Spell Spell, SpellLine Line)> _snares = new();
        private readonly List<(Spell Spell, SpellLine Line)> _roots = new();
        private readonly List<(Spell Spell, SpellLine Line)> _mezzes = new();
        private readonly List<(Spell Spell, SpellLine Line)> _stuns = new();
        private readonly List<(Spell Spell, SpellLine Line)> _taunts = new();
        /// <summary>Point blank mezzes and stuns, centred on the bot.</summary>
        private readonly List<(Spell Spell, SpellLine Line)> _pbaeCrowdControl = new();
        // Crowd-control candidates are only needed while one brain is making one decision. Keeping a
        // large list on every bot made a crowded 15k-bot scene retain one large backing array per bot.
        // The bot service runs brains synchronously on each game-loop worker, so one scratch list per
        // worker preserves the exact candidate order without retaining a copy on every brain.
        [ThreadStatic]
        private static List<GameLiving> _crowdControlTargets;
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

        private long _nextCrowdControl;

        /// <summary>Combat pets a bot keeps out: summoned once, then sent at each target.</summary>
        private static readonly HashSet<eSpellType> KeptPets = new()
        {
            eSpellType.SummonSpiritFighter, eSpellType.SummonDruidPet, eSpellType.SummonHunterPet,
            eSpellType.SummonUnderhill, eSpellType.SummonCommander, eSpellType.SummonSimulacrum,
            eSpellType.SummonElemental
        };
        private static readonly string[] ThrownPetKinds = { "earth", "ice", "air" };
        private static readonly float[] RetreatAngles = { 0f, 45f, -45f, 90f, -90f };

        /// <summary>What the bot's tactics found, for /autobot info and /bot debug.</summary>
        public string TacticsSummary => $"{_snares.Count} snares, {_roots.Count} roots, {_mezzes.Count} mezzes, {_stuns.Count} stuns, {_pbaeCrowdControl.Count} area cc, {_taunts.Count} taunts, pet: {(_pet != null ? _pet.Value.Spell.Name : "none")}";

        /// <summary>What the bot last did with its tactics, for /autobot info.</summary>
        public string LastTactic { get; private set; } = string.Empty;

        private void ClearTactical()
        {
            _snares.Clear();
            _roots.Clear();
            _mezzes.Clear();
            _stuns.Clear();
            _pbaeCrowdControl.Clear();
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
                    (spell.IsPBAoE ? _pbaeCrowdControl : _mezzes).Add((spell, line));
                    return true;
                case eSpellType.Stun:
                    (spell.IsPBAoE ? _pbaeCrowdControl : _stuns).Add((spell, line));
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
            // Damage over time spells always land as eEffect.DamageOverTime; most members have none, so skip the copy.
            if (!living.effectListComponent.ContainsEffectForEffectType(eEffect.DamageOverTime))
                return false;

            foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects(eEffect.DamageOverTime))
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

            GameLiving ward = null;
            GameLiving firstCaster = null;
            foreach (GameLiving member in GroupMembers())
            {
                if (member is not BotPlayer bot || bot == _bot || !bot.IsAlive)
                    continue;
                if (bot.Role == BotRole.Healer)
                {
                    ward = bot;
                    break;
                }
                if (firstCaster == null && bot.Role == BotRole.Caster)
                    firstCaster = bot;
            }
            ward ??= firstCaster;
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

            if (TryCrowdControl(target))
                return true;

            if (TryThrowPet(target, elapsed))
                return true;

            switch (_bot.Role)
            {
                case BotRole.Caster:
                    return TryCasterTactics(target, elapsed);
                case BotRole.Healer:
                    return TryHealerTactics(target, elapsed);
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
            foreach (string kind in ThrownPetKinds)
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
            if (alone && (IsRooted(target) || target.IsCrowdControlled || IsSlowed(target)) && target.IsWithinRadius(_bot, OnMeRange)
                && (Party == null || !Party.IsDefensiveThreat(target)))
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

        /// <summary>
        /// Healers (clerics, bards, druids...) with nothing to heal: root or stun what reaches them like a
        /// caster, and stun a monster hitting someone other than a tank. Healing always comes first, as
        /// the brain heals before it picks a fight.
        /// </summary>
        private bool TryHealerTactics(GameLiving target, long elapsed)
        {
            if (TryCasterTactics(target, elapsed))
                return true;
            if (target.IsCrowdControlled || target.TargetObject is not GameLiving victim || victim == _bot
                || victim is BotPlayer { Role: BotRole.Tank } || !GroupMembers().Contains(victim))
                return false;
            return TryCastAt(_stuns, target, elapsed, "stunned");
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
            foreach (Style style in _bot.styleComponent.GetSortedStyles())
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

        /// <summary>
        /// Crowd controllers: mezz or stun every enemy near the group that isn't already held and isn't
        /// immune, area spells first where they catch the most. Stuns hold anything, the monster being
        /// fought included; mezzes only what nobody is hitting (a blow breaks them), and in PvE only an
        /// add, since sleeping the only monster just stalls the fight.
        /// </summary>
        private bool TryCrowdControl(GameLiving target)
        {
            long now = GameLoop.GameLoopTime;
            if ((_mezzes.Count == 0 && _stuns.Count == 0 && _pbaeCrowdControl.Count == 0) || now < _nextCrowdControl)
                return false;

            // Throttle failed/no-op checks as well as successful casts. Without this, a bot with
            // no valid target or castable spell rescans its whole nearby enemy set every think tick.
            _nextCrowdControl = now + CrowdControlIntervalMilliseconds;

            List<GameLiving> members = GroupMembers();
            List<GameLiving> enemies = CrowdControlCandidates(target, members);
            try
            {
                if (enemies.Count == 0)
                    return false;

                // Mezzing monsters only pays with an add on the group and no pack to burn down with area damage.
                int monsterCount = 0;
                for (int i = 0; i < enemies.Count; i++)
                {
                    if (enemies[i] is GameNPC)
                        monsterCount++;
                }
                bool mayMezzMonsters = monsterCount >= 2 && (Party == null || Party.PackCapacity() <= 1);
                GameLiving leaderTarget = Party?.Leader?.TargetObject as GameLiving;

                (Spell Spell, SpellLine Line, GameLiving At)? best = null;
                int bestCaught = 0;
                foreach ((Spell spell, SpellLine line) in _pbaeCrowdControl)
                {
                    if (!CanAfford(spell))
                        continue;
                    int caught = CountCrowdControlTargets(_bot, spell, enemies, members, mayMezzMonsters, target, leaderTarget);
                    if (caught > bestCaught)
                    {
                        bestCaught = caught;
                        best = (spell, line, _bot);
                    }
                }
                ConsiderDirectCrowdControl(_mezzes, enemies, members, mayMezzMonsters, target, leaderTarget, ref best, ref bestCaught);
                ConsiderDirectCrowdControl(_stuns, enemies, members, mayMezzMonsters, target, leaderTarget, ref best, ref bestCaught);

                if (best == null)
                    return false;

                (Spell chosen, SpellLine chosenLine, GameLiving at) = best.Value;
                StopMoving();
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                if (at != _bot)
                    Face(at);
                Cast(chosen, chosenLine, at == _bot ? target : at);
                _nextCrowdControl = GameLoop.GameLoopTime + CrowdControlIntervalMilliseconds;
                LastTactic = $"{(chosen.SpellType == eSpellType.Stun ? "stunned" : "mezzed")} {bestCaught} with {chosen.Name}";
                return true;
            }
            finally
            {
                // Clear references before the worker handles another party. The shared list itself is
                // intentionally retained as a bounded scratch buffer, not on the individual bot.
                enemies.Clear();
            }
        }

        private void ConsiderDirectCrowdControl(
            List<(Spell Spell, SpellLine Line)> spells,
            List<GameLiving> enemies,
            List<GameLiving> members,
            bool mayMezzMonsters,
            GameLiving target,
            GameLiving leaderTarget,
            ref (Spell Spell, SpellLine Line, GameLiving At)? best,
            ref int bestCaught)
        {
            if (FirstCastable(spells) is not { } choice)
                return;

            int range = Math.Max(300, choice.Spell.Range - 50);
            for (int i = 0; i < enemies.Count; i++)
            {
                GameLiving enemy = enemies[i];
                if (!_bot.IsWithinRadius(enemy, range)
                    || !IsCrowdControlHoldable(enemy, choice.Spell.SpellType, members, mayMezzMonsters, target, leaderTarget))
                    continue;

                int caught = CountCrowdControlTargets(enemy, choice.Spell, enemies, members, mayMezzMonsters, target, leaderTarget);
                if (caught > bestCaught)
                {
                    bestCaught = caught;
                    best = (choice.Spell, choice.Line, enemy);
                }
            }
        }

        private int CountCrowdControlTargets(
            GameLiving centre,
            Spell spell,
            List<GameLiving> enemies,
            List<GameLiving> members,
            bool mayMezzMonsters,
            GameLiving target,
            GameLiving leaderTarget)
        {
            if (spell.Radius <= 0)
                return IsCrowdControlHoldable(centre, spell.SpellType, members, mayMezzMonsters, target, leaderTarget) ? 1 : 0;

            int count = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                GameLiving enemy = enemies[i];
                if (enemy.IsWithinRadius(centre, spell.Radius)
                    && IsCrowdControlHoldable(enemy, spell.SpellType, members, mayMezzMonsters, target, leaderTarget))
                    count++;
            }
            return count;
        }

        private bool IsCrowdControlHoldable(
            GameLiving enemy,
            eSpellType type,
            List<GameLiving> members,
            bool mayMezzMonsters,
            GameLiving target,
            GameLiving leaderTarget)
        {
            if (enemy.IsCrowdControlled || !enemy.IsAlive)
                return false;
            if (type == eSpellType.Stun)
                return !enemy.effectListComponent.ContainsEffectForEffectType(eEffect.StunImmunity)
                    && !enemy.effectListComponent.ContainsEffectForEffectType(eEffect.NPCStunImmunity);
            if (enemy.effectListComponent.ContainsEffectForEffectType(eEffect.MezImmunity)
                || enemy.effectListComponent.ContainsEffectForEffectType(eEffect.NPCMezImmunity))
                return false;
            for (int i = 0; i < members.Count; i++)
            {
                GameLiving member = members[i];
                if (member.TargetObject == enemy && member.attackComponent.AttackState)
                    return false;
            }
            if (enemy is GameNPC npc)
                return mayMezzMonsters && npc != target && npc != leaderTarget && (Party == null || !Party.IsPullTarget(npc));
            return true;
        }

        /// <summary>Enemies the bot may crowd-control: monsters on the group and enemy players nearby.</summary>
        private List<GameLiving> CrowdControlCandidates(GameLiving target, List<GameLiving> members)
        {
            List<GameLiving> enemies = _crowdControlTargets ??= new List<GameLiving>(16);
            enemies.Clear();
            foreach (GameNPC npc in _bot.GetNPCsInRadius(ThreatScanRadius))
            {
                if (npc.IsAlive && (npc == target || (npc.InCombat && npc.TargetObject is GameLiving victim && members.Contains(victim)))
                    && GameServer.ServerRules.IsAllowedToAttack(_bot, npc, true))
                    enemies.Add(npc);
            }
            foreach (GamePlayer player in _bot.GetPlayersInRadius(ThreatScanRadius))
            {
                if (player != _bot && player.IsAlive && player.Realm != _bot.Realm && player.IsVisibleTo(_bot) && _bot.CanDetect(player)
                    && (player == target || (player.TargetObject is GameLiving victim && members.Contains(victim))
                        || (Party != null && Party.IsPlayerRetaliationTarget(player)) || (InThidranki && IsEnemyPlayer(player)))
                    && GameServer.ServerRules.IsAllowedToAttack(_bot, player, true))
                    enemies.Add(player);
            }
            return enemies;
        }


        #endregion

        #region Helpers

        private bool HasOtherTank()
        {
            foreach (GameLiving member in GroupMembers())
            {
                if (member != _bot && member.IsAlive
                    && (member is BotPlayer { Role: BotRole.Tank or BotRole.Melee } || (member is GamePlayer player && player is not BotPlayer)))
                    return true;
            }
            return false;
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

            foreach (float degrees in RetreatAngles)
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
