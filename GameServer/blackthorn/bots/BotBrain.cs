using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.Styles;
using DOL.GS.SkillHandler;
using DOL.GS.Keeps;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Decides what a <see cref="BotPlayer"/> does each tick. It acts only through player APIs
    /// (attack component, spell casting, styles, position updates), the same way a client would.
    /// Role behaviour follows the companion design of OfflineDAoC's BotBrain: the healer keeps the
    /// group up first, everyone assists the owner, the tank picks up whatever is hitting others.
    /// </summary>
    public sealed partial class BotBrain
    {
        public const int ThinkInterval = 250;

        private const int FollowDistance = 180;
        private const int FollowSlack = 120;
        private const int StrandedFollowDistance = 3000;
        private const long StrandedFollowMilliseconds = 60_000;
        private const int TeleportToOwnerDistance = 3500;
        private const int AssistRadius = 2500;
        private const int ThreatScanRadius = 1500;
        private const int MeleeRange = 120;
        private const int HealThresholdPercent = 75;
        private const int OutOfCombatHealPercent = 90;
        private const int OutOfCombatHealManaPercent = 40;
        private const int EmergencyHealPercent = 45;
        /// <summary>Hybrids heal from here when the group has no dedicated healer.</summary>
        private const int HybridHealPercent = 60;
        /// <summary>A healer casts damage spells only above this much power, keeping the rest for heals
        /// (heals are always tried first, so this is only the reserve).</summary>
        private const int HealerNukeManaPercent = 40;
        // How far a hurt groupmate can be and still get healed (the healer walks into range): a puller
        // hurt out at its pull is often more than 2000 away.
        private const int HealSearchRadius = 3500;
        private const int RestBelowPercent = 60;
        private const int RestUntilPercent = 95;
        private const int StuckMilliseconds = 4000;
        private const int ReviveAfterDeathMilliseconds = 15000;
        private const int ReviveAfterCombatMilliseconds = 8000;
        private const int BuffCheckMilliseconds = 3000;
        // Spells change with level, specs and gear, which call ForgetSpells; the timer is only a backstop.
        // Reading every usable skill is costly and thousands of bots did it twice a minute.
        private const int SpellCacheMilliseconds = 300_000;
        // Thousands of bots walking re-plan paths often enough to cost real time; a little slower is fine.
        private const int PathReplotMilliseconds = 4000;
        private const int PathReplotGoalMoved = 160;
        private const int PathRetryMilliseconds = 1500;
        private static readonly SemaphoreSlim ReplotAdmission =
            new(Math.Max(16, Environment.ProcessorCount * 2));

        private readonly BotPlayer _bot;
        // Replot workers use this weak reference so a removed bot is not kept alive by a
        // finishing navmesh query. Reuse the wrapper to avoid allocating one per replot.
        private readonly WeakReference<BotBrain> _selfReference;
        private long _nextThink;
        private long _lastTick;
        private long _lastPositionBroadcast;
        // Spawns and teleports copy the owner's Z, which may be on a rock or ledge; settle onto the ground first.
        private bool _needsGroundSnap = true;

        private GameLiving _target;
        private long _diedAt;
        internal bool ReturningFromFrontierRespawn { get; private set; }
        private long _nextBuffCheck;

        // Movement.
        private readonly List<Vector3> _path = new();
        private Vector3 _pathGoal;
        private long _pathPlottedAt;
        private Vector3 _pathFailedGoal;
        private long _pathFailedAt = long.MinValue / 2;
        private bool _moving;
        private long _nextDoorCheck;
        private readonly List<GameDoorBase> _nearbyDoors = new();
        private Vector3 _stuckCheckPosition;
        private long _stuckCheckTime;

        // Spells, by what they are for. Rebuilt periodically since levels can change.
        private long? _spellsCachedAt;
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
            _selfReference = new(this);
        }

        private GamePlayer Owner => _bot.Owner;
        private BotParty Party => _bot.Party;

        // Who this bot keeps close to and assists: the owner for companions, the party's leader for
        // autonomous bots (the leader itself anchors on nobody but itself).
        private GamePlayer _anchor;

        public void OnTeleported()
        {
            _objectiveAvoidance?.Reset();
            _reachedRealmRally = false;
            _suspendedWallPassage = null;
            _needsGroundSnap = true;
            CancelClimb();
            ClearPath();
            _stuckCheckTime = 0;
        }

        /// <summary>Stops background navigation from publishing results for a removed bot.</summary>
        private bool _frozen;

        internal void Stop()
        {
            _stopped = true;
            Interlocked.Increment(ref _pathGeneration);
            Interlocked.Exchange(ref _replotted, null);
            _path.Clear();
            _links.Clear();
            _climb = null;
            _target = null;
            _anchor = null;
            _groupThisThink = null;
            _groupList.Clear();
            _buffMembers.Clear();
            _positionTarget = null;
            _nearbyPlayerThreat = null;
            _heals.Clear();
            _groupHeals.Clear();
            _nukes.Clear();
            _pbaes.Clear();
            _shots.Clear();
            _buffs.Clear();
            _resurrect = null;
            ClearTactical();
            UsableListSpells.Clear();
            UsableListSpells.TrimExcess();
        }

        public void OnDied()
        {
            _objectiveAvoidance?.Reset();
            _reachedRealmRally = false;
            _suspendedWallPassage = null;
            _diedAt = GameLoop.GameLoopTime;
            ReturningFromFrontierRespawn = false;
            _target = null;
            CancelClimb();
            ClearPath();
        }

        public void Tick()
        {
            if (_stopped)
                return;

            long now = GameLoop.GameLoopTime;

            if (AutoBotManager.AllFrozen && Party != null)
            {
                // /autobot stopall: stay in the world, but stand still and do nothing.
                _bot.LastPositionUpdatePacketReceivedTime = now;
                if (!_frozen)
                {
                    _frozen = true;
                    _target = null;
                    if (_bot.attackComponent.AttackState)
                        _bot.attackComponent.StopAttack();
                    if (_bot.IsCasting)
                        _bot.StopCurrentSpellcast();
                    StopMoving("all autobots stopped");
                }
                return;
            }
            _frozen = false;

            // The movement component treats a silent client as link dead after a few seconds.
            _bot.LastPositionUpdatePacketReceivedTime = now;
            _bot.SyncRidingFlag();

            LeaveRamIfDone();
            // On a horse route (or a ram's crew): the steed moves, and the rider's client reports where it is.
            if (_bot.IsRiding && _bot.Steed is GameNPC steed)
            {
                if (_moving)
                    ClearPath();
                if (now - _lastPositionBroadcast >= 500)
                {
                    _lastPositionBroadcast = now;
                    _bot.OnPositionUpdateFromPacket(new Vector3(steed.X, steed.Y, steed.Z));
                }
                return;
            }

            if (_needsGroundSnap && _bot.ObjectState == GameObject.eObjectState.Active && _bot.IsAlive)
            {
                _needsGroundSnap = false;
                Vector3 here = _bot.movementComponent.PacketPosition;
                Vector3 ground = SnapToGround(here);
                if (ground != here)
                    _bot.OnPositionUpdateFromPacket(ground);
            }

            // On a ladder: finish it before anything else, as NPCs do (a climbing player cannot fight either).
            if (_climb != null)
            {
                if (_bot.IsAlive)
                    ClimbStep(now);
                else
                    CancelClimb();
                return;
            }

            // Clients forget a player they get no position updates from; real clients send them even when idle.
            if (!_moving && now - _lastPositionBroadcast >= 1000)
            {
                _lastPositionBroadcast = now;
                _bot.OnPositionUpdateFromPacket(_bot.movementComponent.PacketPosition);
            }

            if (_moving && _bot.IsAlive)
            {
                long stepStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
                Step(now);
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Step", stepStarted);
            }

            _bot.Habits.Tick(now);

            if (now < _nextThink)
                return;

            // Bots.Think holds the timed parts below (Bots.Heal, Bots.Target, ...): what it allocates
            // beyond them is the untimed rest of a think.
            long thinkStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            try
            {
                Think(now);
            }
            finally
            {
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Think", thinkStarted);
            }
        }

        private void Think(long now)
        {
            long elapsed = _lastTick == 0 ? ThinkInterval : Math.Clamp(now - _lastTick, 1, 1000);
            _lastTick = now;
            RecordMovementProgress(now);
            _lastDecision = "evaluating brain";
            _speed = _bot.MaxSpeed;
            _groupThisThink = null;
            // Nothing going on: think half as often. Walking still steps every tick.
            bool calm = Party != null && !_bot.InCombat && !Party.AnyFighting && !_bot.IsCasting;
            _nextThink = now + (calm ? ThinkInterval * 2 : ThinkInterval);

            GamePlayer owner;
            if (Party != null)
                owner = Party.AnchorFor(_bot);
            else
            {
                owner = Owner;
                if (owner == null || owner.ObjectState == GameObject.eObjectState.Deleted || owner.Client?.Player != owner)
                {
                    BotManager.Dismiss(_bot, keepActive: true);
                    return;
                }
            }
            _anchor = owner;
            if (ReturningFromFrontierRespawn && (owner == _bot
                || (owner.CurrentRegion == _bot.CurrentRegion && _bot.IsWithinRadius(owner, FollowDistance + FollowSlack))))
                ReturningFromFrontierRespawn = false;

            if (!_bot.IsAlive)
            {
                _lastDecision = "dead: waiting for revival/release";
                ThinkDead(now);
                return;
            }

            // Somehow off the map (outside every zone): back home before anything else goes wrong.
            if (Party != null && _bot.CurrentRegion != null && _bot.CurrentRegion.GetZone(_bot.X, _bot.Y) == null)
            {
                WorldPoint home = Party.SafeTownSpot(_bot);
                _lastDecision = "off the map: returning home";
                LastTactic = "was off the map: sent home";
                _bot.MoveTo(home.Region, (int) home.Position.X, (int) home.Position.Y, (int) home.Position.Z, _bot.Heading);
                return;
            }

            if (_realmObjective == null && _bot.CurrentRegion != owner.CurrentRegion && !ReturningFromFrontierRespawn)
            {
                _lastDecision = "following anchor across regions";
                FollowAcrossRegions(owner);
                return;
            }

            DropUndetectablePlayerTarget();

            CheckRealmAbilityTraining(now);

            if (!_spellsCachedAt.HasValue || now - _spellsCachedAt.Value >= SpellCacheMilliseconds)
                CacheSpells();

            // Purge and emergency resources must run before healing/casting can consume the think.
            if (TryCombatAbility(null, now))
                return;

            // Finish support casts, but abandon a PvE cast when a player attacks the party.
            if (_bot.IsCasting && Party?.PlayerRetaliationTarget(_bot) != null
                && _bot.TargetObject is GameNPC npc && GameServer.ServerRules.IsAllowedToAttack(_bot, npc, true))
                _bot.castingComponent.InterruptCasting(false);
            if (_bot.IsCasting)
            {
                _lastDecision = "casting";
                return;
            }

            long healStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            bool healed = TryHealGroup();
            ECS.Debug.Diagnostics.EndPerfCounter("Bots.Heal", healStarted);
            if (healed)
            {
                _lastDecision = "healing group";
                return;
            }

            if (TryCureGroup())
            {
                _lastDecision = "curing group";
                return;
            }

            if (TryResurrectRaidAlly())
            {
                _lastDecision = "resurrecting raid ally";
                _target = null;
                return;
            }

            // A GM's come order beats fights and party plans until the bot has stood beside them a while.
            if (OrderedTarget == null && ThinkCome(now, elapsed))
            {
                _lastDecision = "coming to a GM";
                _target = null;
                return;
            }

            long targetStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            GameLiving selected = PickTarget(owner);
            if (selected is GamePlayer && selected != _target && Party != null && _bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            _target = selected;
            ECS.Debug.Diagnostics.EndPerfCounter("Bots.Target", targetStarted);
            if (_target != null)
            {
                _lastDecision = "engaging combat target";
                StandUp();
                long engageStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
                Engage(_target, elapsed);
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Engage", engageStarted);
                return;
            }

            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();

            if (ReturningFromFrontierRespawn && _bot.CurrentRegion != owner.CurrentRegion)
            {
                StopMoving();
                LastTactic = "waiting at the frontier respawn point to regroup";
                return;
            }

            if ((_bot.Role is BotRole.Tank or BotRole.Melee or BotRole.Archer) && !HasInstrumentSpeedSong)
                ChooseWeapon();

            if (TryResurrectGroupMember())
            {
                _lastDecision = "resurrecting group member";
                return;
            }

            // Walking, buffing or summoning would interrupt a real crafting/enhancement timer.
            if (_bot.IsCrafting || _bot.IsSalvagingOrRepairing || _bot.CraftTimer?.IsAlive == true)
            {
                _lastDecision = "crafting / salvaging / repairing";
                Halt();
                return;
            }

            if (TryHealNearbyPlayer())
            {
                _lastDecision = "healing nearby player";
                return;
            }
            if (TryTravelSpeed(now))
            {
                _lastDecision = "casting travel speed";
                return;
            }

            // Buff whenever out of combat, as players do: on the road, at camp and between pulls, not
            // only when the bot has nothing else to do (which an autonomous party member almost never is).
            if (!Fighting && TryBuffGroup(now))
            {
                _lastDecision = "buffing group";
                return;
            }

            if (Party != null && !Party.Paused && ResumeWallPassage(elapsed))
            {
                _lastDecision = "resuming wall passage";
                return;
            }

            if (TryHandInOrb(elapsed, now))
                return;

            if (_realmObjective != null)
            {
                _lastDecision = "realm objective";
                ThinkRealmObjective(elapsed, now);
                return;
            }

            // A monster's body to dig (bestiary), once the party is out of the fight.
            if (Party != null && !InThidranki && Party.CorpseDigMovement(_bot, this, elapsed, now))
            {
                _lastDecision = "digging a monster body";
                return;
            }

            if (owner == _bot && InThidranki)
            {
                if (ThinkThidrankiRoam(elapsed, now))
                    return;
            }
            else if (owner == _bot)
            {
                _lastDecision = "executing party plan";
                // An autonomous party's leader: its plan says where everyone goes.
                if (Party.ThinkLeader(this, elapsed))
                    return;
            }
            else if (Party != null && !InThidranki && Party.QuestInteractionMovement(_bot, this, elapsed))
            {
                _lastDecision = "quest interaction";
                return;
            }
            else if (Party != null && !InThidranki && Party.EconomyMovement(_bot, this, elapsed, now))
            {
                _lastDecision = "workshop / economy movement";
                return;
            }
            else if (Party != null && !InThidranki && Party.HoldsCamp(_bot))
            {
                _lastDecision = "holding camp / waiting for puller";
                // Hunting: wait at camp for the puller to bring the next one, as a group of players does.
                if (HoldCamp(elapsed))
                    return;
            }
            else if (_bot.Stance != BotStance.Stay && FollowOwner(owner, elapsed))
            {
                _lastDecision = "following anchor";
                return;
            }

            _lastDecision = "stationary: rest / pet / stay stance";
            StopMoving();

            if (!Fighting && TrySummonPet())
                return;

            if (!Fighting)
                TryGuardHealer(now);

            Rest(owner);
        }

        #region Targets

        private void DropUndetectablePlayerTarget()
        {
            if (_target is not GamePlayer player || (player.IsVisibleTo(_bot) && _bot.CanDetect(player)))
                return;
            _target = null;
            StopMoving();
            if (_bot.TargetObject == player)
            {
                _bot.attackComponent.StopAttack();
                _bot.castingComponent.InterruptCasting(false);
                _bot.TargetObject = null;
            }
            if (_bot.ControlledBrain?.Body?.TargetObject == player)
                _bot.ControlledBrain.Disengage();
        }

        /// <summary>Set by /autobot attack: kill this before anything else while it lives.</summary>
        internal GameLiving OrderedTarget { get; set; }

        /// <summary>Set by /autobot come: walk the navmesh to this GM, then wait beside them for a while.</summary>
        internal GamePlayer ComeTo
        {
            get => _comeTo;
            set
            {
                _comeTo = value;
                _comeArrivedAt = 0;
            }
        }

        private GamePlayer _comeTo;
        private long _comeArrivedAt;
        private const int ComeStopDistance = 120;
        private const int ComeHoldMilliseconds = 60_000;

        /// <summary>Comes to the GM who called; true while that order is being carried out.</summary>
        private bool ThinkCome(long now, long elapsed)
        {
            GamePlayer caller = _comeTo;
            if (caller == null)
                return false;
            if (caller.ObjectState != GameObject.eObjectState.Active || caller.CurrentRegion != _bot.CurrentRegion)
            {
                ComeTo = null;
                LastTactic = "come order dropped: the caller left the region";
                return false;
            }

            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();

            Vector3 goal = new(caller.X, caller.Y, caller.Z);
            float distance = Vector2.Distance(new(_bot.X, _bot.Y), new(goal.X, goal.Y));
            if (distance <= ComeStopDistance + (_moving ? 0 : FollowSlack))
            {
                if (_comeArrivedAt == 0)
                {
                    _comeArrivedAt = now;
                    StopMoving("arrived at the caller");
                    Face(caller);
                    LastTactic = $"came to {caller.Name}";
                }
                else if (now - _comeArrivedAt >= ComeHoldMilliseconds)
                {
                    ComeTo = null;
                    return false;
                }
                return true;
            }

            // The caller walked off after we got there: go after them and start the wait again.
            _comeArrivedAt = 0;
            bool sprint = distance > 1500 && _bot.EndurancePercent > 15;
            if (sprint != _bot.IsSprinting)
                _bot.Sprint(sprint);
            LastTactic = $"coming to {caller.Name} ({(int) distance} away)";
            MoveTowards(goal, ComeStopDistance, elapsed);
            return true;
        }

        private bool CanKillOrderedTarget(GameLiving target)
        {
            return target.IsAlive
                && target.ObjectState == GameObject.eObjectState.Active
                && target.CurrentRegion == _bot.CurrentRegion
                && GameServer.ServerRules.IsAllowedToAttack(_bot, target, true);
        }

        internal GameLiving PickTarget(GamePlayer owner)
        {
            // A GM's attack order beats everything else until the target dies or can't be fought.
            if (OrderedTarget != null)
            {
                if (CanKillOrderedTarget(OrderedTarget))
                    return OrderedTarget;
                OrderedTarget = null;
            }

            // Siege work (placing and running the ram, fetching supplies, salvage, repairs, deliveries) beats the
            // fight around it: in a keep fight guards and wall archers always hit someone in the party, so helping
            // them first meant the job never ran. Only an enemy player right on top of this bot is fought off.
            if (HasSiegeJob)
                return Party?.PlayerRetaliationTarget(_bot) is GamePlayer close && close.IsWithinRadius(_bot, 400) ? close : null;

            // Enemy players spotted by the party or attacking any member take priority over PvE.
            if (Party?.PlayerRetaliationTarget(_bot) is GamePlayer aggressor)
                return aggressor;

            // Any member under attack is helped before pulls, travel or the previous mob target.
            if (Party != null && FindGroupThreat(owner) is GameLiving attacker)
                return attacker;
            if (_bot.Stance == BotStance.Passive)
                return null;

            GameLiving nearbyThreat = FindNearbyPlayerThreat(owner);
            if (nearbyThreat != null)
                return nearbyThreat;

            // Old Thidranki: enemy players come before everything else, including a keep raid.
            if (FindEnemyPlayer() is GamePlayer enemy)
                return enemy;

            if (_realmObjective != null)
            {
                // Defend the group while travelling/waiting, but never initiate the raid before quorum.
                GameLiving raidThreat = FindGroupThreat(_bot);
                // Siege jobs (building, running the ram, fetching supplies...) come before raid targets.
                return raidThreat ?? CurrentPathBlocker() ?? (HasSiegeJob ? null : _realmObjective.NextTarget(_bot));
            }

            // Chain pulling: while the group finishes off the last monster, the puller already fetches the
            // next one, as players do. Waiting for every fight to end before walking out was most of the
            // time between kills.
            if (Party != null && Party.IsPuller(_bot) && Party.CanChainPull(_bot) && Party.NextPull(_bot, chaining: true) is GameNPC next)
                return next;

            // Stick with a fight once it has started; until then the puller re-picks the nearest enemy.
            if (IsValidTarget(_target, owner) && !_target.IsMezzed && (_target.InCombat || !IsPuller()))
                return _target;

            // Assist the owner.
            if (owner != _bot && owner.TargetObject is GameLiving ownerTarget && (owner.attackComponent.AttackState || owner.IsCasting || owner.InCombat)
                && IsValidTarget(ownerTarget, owner) && (Party == null || !Party.IsBeingBroughtBack(ownerTarget)))
                return ownerTarget;

            // Pick up whatever is attacking the group. The tank takes what is hitting others first.
            GameLiving threat = FindGroupThreat(owner);
            if (threat != null)
                return threat;

            // Join a fight another group member has started (e.g. the trial puller).
            foreach (GameLiving member in GroupMembers())
            {
                // Casting at something counts: a caster nuking a monster is in a fight too.
                if (member != _bot && member.IsAlive && (member.attackComponent.AttackState || member.IsCasting)
                    && member.TargetObject is GameLiving memberTarget && !memberTarget.IsMezzed && IsValidTarget(memberTarget, owner)
                    && (Party == null || !Party.IsBeingBroughtBack(memberTarget)))
                    return memberTarget;
            }

            // Time Trials: the puller starts the next fight when the group is idle.
            if (BotTrialMode.IsPuller(_bot) && !AnyGroupMemberInCombat())
                return BotTrialMode.NextObjective(_bot);

            // Autonomous parties on the road: the leader takes on what it passes, the rest join in.
            if (Party != null && Party.RoadsideTarget(_bot) is GameNPC roadside)
                return roadside;

            // Autonomous parties: followers take a monster near camp while the puller is busy.
            if (Party != null && Party.SideTarget(_bot) is GameNPC side)
                return side;

            // Autonomous parties: the puller starts the next fight at camp.
            if (Party != null && Party.QuestTarget(_bot) is GameNPC questTarget)
                return questTarget;

            if (Party != null && Party.IsPuller(_bot) && !Party.AnyFighting)
                return Party.NextPull(_bot);

            return null;
        }

        private bool IsPuller() => BotTrialMode.IsPuller(_bot) || (Party != null && Party.IsPuller(_bot));

        private bool IsValidTarget(GameLiving target, GamePlayer owner)
        {
            return target != null
                // Autonomous bots share nearby enemy players and attackers as their combat focus.
                && (Party == null || target is GameNPC || Party.IsPlayerRetaliationTarget(target)
                    || (_realmObjective != null && target is DOL.GS.Keeps.GameKeepDoor) || (InThidranki && IsEnemyPlayer(target)))
                // Training dummies never die: a bot would hit one for ever.
                && target is not GameTrainingDummy
                // Holding camp: never start a fight of its own, and leave the puller's pull alone while it
                // is fetched (unless it comes for this bot); any other fight the group is in gets help
                // wherever it is.
                && (Party == null || _realmObjective != null || InThidranki || Party.IsPlayerRetaliationTarget(target) || Party.IsDefensiveThreat(target) || !Party.HoldsCamp(_bot) || target.TargetObject == _bot || target == Party.CurrentSideTarget
                    || (Party.IsFightingUs(target) && !Party.IsBeingBroughtBack(target)) || IsDefendingNearbyPlayer(target))
                && target.IsAlive
                && target.ObjectState == GameObject.eObjectState.Active
                && target.CurrentRegion == _bot.CurrentRegion
                && (target is not GamePlayer player || (player.IsVisibleTo(_bot) && _bot.CanDetect(player)))
                && (target.IsWithinRadius(owner, AssistRadius) || IsDefendingNearbyPlayer(target) || BotTrialMode.IsObjective(_bot, target) || (Party != null && (Party.IsObjective(target) || Party.IsPlayerRetaliationTarget(target) || Party.IsDefensiveThreat(target)))
                    || _realmObjective?.IsKeepTarget(target) == true)
                && GameServer.ServerRules.IsAllowedToAttack(_bot, target, true);
        }

        private GameLiving FindGroupThreat(GamePlayer owner)
        {
            List<GameLiving> members = GroupMembers();
            GameLiving best = null;
            int bestScore = int.MinValue;

            // Autonomous parties share one scan per think-cycle; companions look around themselves.
            List<GameNPC> around = Party != null ? Party.Threats() : _bot.GetNPCsInRadius(ThreatScanRadius);
            foreach (GameNPC npc in around)
            {
                // A monster charging at the group is a threat before its first blow lands, not after.
                GameLiving victim = npc.TargetObject as GameLiving;
                if (npc.IsMezzed || !IsValidTarget(npc, owner)
                    || (Party == null && (victim == null || !(npc.InCombat || npc.attackComponent.AttackState))))
                    continue;
                // Pets count as the group: a monster on a pet is the group's fight too.
                if (Party == null && !members.Contains(victim) && !(victim is GameNPC { Brain: IControlledBrain petBrain } && members.Contains(petBrain.Owner)))
                    continue;
                // Only the puller's own pull is left to come to camp; anyone else under attack gets help.
                if (Party != null && victim != _bot && Party.IsBeingBroughtBack(npc))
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

            if (_bot.IsSprinting)
                _bot.Sprint(false);

            if (_realmObjective != null && target is DOL.GS.Keeps.GameKeepDoor)
            {
                // Doors cannot be nuked; every role helps break the gate with a melee weapon.
                ChooseWeapon();
                int doorRange = System.Math.Max(MeleeRange, _bot.attackComponent.AttackRange - 20);
                if (!_bot.IsWithinRadius(target, doorRange))
                    MoveTowards(new Vector3(target.X, target.Y, target.Z), doorRange - 40, elapsed);
                else
                {
                    StopMoving();
                    Face(target);
                    if (!_bot.attackComponent.AttackState)
                        _bot.attackComponent.RequestStartAttack(target);
                }
                return;
            }

            if (_realmObjective == null && Party != null && target is GameNPC && !InThidranki && Party.ShouldBringBack(_bot, target, out Vector3 camp))
            {
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                MoveTowards(camp, 100, elapsed);
                LastTactic = $"bringing {target.Name} back to camp";
                return;
            }

            if (SpreadsOut && TrySpreadOutInCombat(target, elapsed))
                return;

            if (TryCombatAbility(target, GameLoop.GameLoopTime))
                return;

            if (TryPointBlankRush(target, elapsed))
                return;

            if (TryTactics(target, elapsed))
                return;

            bool caster = _bot.Role is BotRole.Caster or BotRole.Healer;
            if (_bot.Role == BotRole.Archer && TryShoot(target, elapsed))
                return;
            // A healer's power is for heals: it nukes only with plenty to spare. Healers spending it on
            // damage left whole groups resting for them while the casters sat at full power.
            bool mayNuke = _bot.Role != BotRole.Healer || _bot.ManaPercent >= HealerNukeManaPercent;
            if (caster && mayNuke && TryDamageSpell(target, elapsed))
                return;

            // Healers with damage spells, and casters only waiting on a cooldown or the interrupt lockout,
            // hold instead of meleeing: auto-attack draws more hits, which keeps resetting the lockout.
            // Healers with no
            // damage spells at all (a low level cleric) melee between heals, as a player would, rather
            // than stand and watch.
            // A healer out of power for every damage spell fights with its weapon too, rather than stand
            // there being hit.
            // A healer with power left for a heal stays out of melee as well: every blow it takes stops
            // its next heal, and it ended up hitting monsters while the group died.
            bool healerWithSpells = _bot.Role == BotRole.Healer && (HasManaForAnyDamageSpell() || HasManaForAnyHeal());
            // Casters with damage spells keep their distance even while out of power.
            bool knowsDamageSpells = _nukes.Count > 0 || _pbaes.Count > 0;
            bool casterHoldsBack = _bot.Role == BotRole.Caster && knowsDamageSpells;
            // A keep lord or an enemy player never comes to the caster: close to spell range first.
            if ((healerWithSpells || casterHoldsBack) && (_realmObjective != null || InThidranki) && !_bot.IsWithinRadius(target, 1400))
            {
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                LastTactic = $"closing on {target.Name}";
                MoveTowards(new Vector3(target.X, target.Y, target.Z), 1200, elapsed);
                return;
            }
            if (healerWithSpells || casterHoldsBack)
            {
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                StopMoving();
                Face(target);
                if (caster && !HasManaForAnyDamageSpell())
                    LastTactic = NoSpellReason("holding back");
                return;
            }

            if (caster)
                LastTactic = NoSpellReason("meleeing");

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
        /// <remarks>
        /// Described when read (/bot): building this text on every shot was one of the larger allocations of
        /// archer bots. It shows the bot's archery state now, with the outcome of the last shot.
        /// </remarks>
        public string LastShotInfo => _lastShotTarget == null ? "no shot attempted"
            : $"old archery {ServerProperties.Properties.ALLOW_OLD_ARCHERY}, hybrid {ServerProperties.Properties.ENABLE_HYBRID_ARCHERY}, "
                + $"bow {_bot.Inventory.GetItem(eInventorySlot.DistanceWeapon)?.Name ?? "none"}, quiver {_bot.Inventory.GetItem(eInventorySlot.FirstQuiver)?.Name ?? "empty"} x{_bot.Inventory.GetItem(eInventorySlot.FirstQuiver)?.Count ?? 0}, "
                + $"slot {_bot.ActiveWeaponSlot}, range {_bot.attackComponent.AttackRange}, dist {(int) _bot.GetDistanceTo(_lastShotTarget)}, "
                + $"attacking {_bot.attackComponent.AttackState}, ranged state {_bot.rangeAttackComponent.RangedAttackState}, end {_bot.Endurance}"
                + (_lastShot == null ? (_lastShotWaiting ? "; no shot ready" : string.Empty)
                    : $"; cast {_lastShot.Name} ({_lastShot.SpellType}): {(_lastShotCasting ? "casting" : "refused")}");
        private GameLiving _lastShotTarget;
        private Spell _lastShot;
        private bool _lastShotCasting, _lastShotWaiting;

        private bool TryShoot(GameLiving target, long elapsed)
        {
            _lastShotTarget = target;
            _lastShot = null;
            _lastShotWaiting = false;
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
                    _lastShot = shot;
                    _lastShotCasting = _bot.IsCasting;
                    return true;
                }
                _lastShotWaiting = true;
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
            int count = 0;
            foreach (GameNPC npc in center.GetNPCsInRadius((ushort) Math.Max(1, radius)))
            {
                if (npc.IsAlive && ((countCenter && npc == center) || npc.InCombat)
                    && GameServer.ServerRules.IsAllowedToAttack(_bot, npc, true))
                    count++;
            }
            return count + (Party?.CountPlayerAggressorsNear(_bot, center, radius, countCenter) ?? 0);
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
        internal (Spell Spell, SpellLine Line, bool PointBlank)? BestDamageSpell(GameLiving target, bool instantOnly, bool inRangeOnly = false)
        {
            (Spell, SpellLine, bool)? best = null;
            double bestScore = 0;

            foreach ((Spell spell, SpellLine line) in _pbaes)
            {
                if (!CanAfford(spell) || (instantOnly && spell.CastTime > 0)
                    || (spell.SpellType == eSpellType.DamageOverTime && HasDamageOverTimeEffect(target, spell)))
                    continue;
                if (EnemiesNear(_bot, (int) (spell.Radius * 0.7), countCenter: false) == 0)
                    continue;
                // Area damage wakes mezzed monsters.
                if (MezzedNear(_bot, (int) spell.Radius))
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
                if (!CanAfford(spell) || (instantOnly && spell.CastTime > 0)
                    || (spell.SpellType == eSpellType.DamageOverTime && HasDamageOverTimeEffect(target, spell)))
                    continue;
                if ((instantOnly && !_bot.IsWithinRadius(target, Math.Max(200, spell.Range)))
                    || (inRangeOnly && !_bot.IsWithinRadius(target, Math.Max(1, spell.Range - 100))))
                    continue;
                if (spell.Radius > 0 && MezzedNear(target, (int) spell.Radius))
                    continue;
                int hits = spell.Radius > 0 ? Math.Max(1, EnemiesNear(target, spell.Radius, countCenter: true)) : 1;
                // Opening a pack pull: the pack isn't fighting yet, but the area nuke is what brings it all.
                if (spell.Radius > 0 && Party != null && Party.PackPullTarget == target)
                    hits = Math.Max(hits, Party.PackPullSize);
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
        private bool TryQuickcast(GameLiving target, bool emergencyHeal)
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
                if (emergencyHeal)
                {
                    (Spell Spell, SpellLine Line)? quickHeal = FirstCastable(_heals);
                    if (quickHeal == null || !_bot.IsWithinRadius(target, Math.Max(300, quickHeal.Value.Spell.Range - 50)))
                        return false;
                    StopMoving();
                    Cast(quickHeal.Value.Spell, quickHeal.Value.Line, target);
                    return true;
                }
                return CastBestInRange(target);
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

        private bool HasManaForAnyHeal() =>
            HasManaForAnySpell(_heals) || HasManaForAnySpell(_groupHeals);

        private bool HasManaForAnySpell(List<(Spell Spell, SpellLine Line)> spells)
        {
            foreach (var entry in spells)
                if (entry.Spell.Power <= _bot.Mana) return true;
            return false;
        }

        /// <summary>A heal is affordable and off cooldown, and only the interrupt lockout from being hit stops it.</summary>
        private bool HealBlockedByInterrupt()
        {
            if (_bot.GetInterruptRemainingDuration() <= 0)
                return false;
            foreach ((Spell spell, SpellLine _) in _heals)
                if (spell.Power <= _bot.Mana && _bot.GetSkillDisabledDuration(spell) <= 0)
                    return true;
            return false;
        }

        /// <summary>A living tank or melee fighter in the bot's group, other than itself.</summary>
        private bool HasFighterStanding()
        {
            foreach (GameLiving member in GroupMembers())
                if (member != _bot && member.IsAlive && member is BotPlayer { Role: BotRole.Tank or BotRole.Melee })
                    return true;
            return false;
        }

        /// <summary>Why a caster has nothing to cast, for examine.</summary>
        private string NoSpellReason(string doing)
        {
            if (_nukes.Count == 0 && _pbaes.Count == 0)
                return $"{doing}: knows no damage spells";
            int cheapest = int.MaxValue;
            foreach (var entry in _nukes)
                cheapest = Math.Min(cheapest, entry.Spell.Power);
            foreach (var entry in _pbaes)
                cheapest = Math.Min(cheapest, entry.Spell.Power);
            return $"{doing}: out of power ({_bot.Mana}/{_bot.MaxMana}, cheapest nuke {cheapest})";
        }

        private bool HasManaForAnyDamageSpell()
        {
            return HasManaForAnySpell(_nukes) || HasManaForAnySpell(_pbaes);
        }

        /// <summary>Casters: cast the best damage spell, walking into range first. False if none is castable.</summary>
        private bool TryDamageSpell(GameLiving target, long elapsed)
        {
            (Spell Spell, SpellLine Line, bool PointBlank)? choice = BestDamageSpell(target, instantOnly: false, inRangeOnly: true)
                ?? BestDamageSpell(target, instantOnly: false);

            // Locked out with only cast-time spells left: quickcast the best one if it's in range now.
            if (choice == null && TryQuickcast(target, emergencyHeal: false))
                return true;

            if (choice == null)
                return false;

            if (!choice.Value.PointBlank && !_bot.IsWithinRadius(target, Math.Max(1, choice.Value.Spell.Range - 100)))
            {
                foreach ((Spell spell, SpellLine line) in _nukes)
                {
                    if (spell.Range > choice.Value.Spell.Range && CanAfford(spell)
                        && !(spell.SpellType == eSpellType.DamageOverTime && HasDamageOverTimeEffect(target, spell))
                        && !(spell.Radius > 0 && MezzedNear(target, spell.Radius)))
                        choice = (spell, line, false);
                }
            }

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
            (Spell Spell, SpellLine Line, bool PointBlank)? choice = BestDamageSpell(target, instantOnly: false, inRangeOnly: true);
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
            foreach (Style style in _bot.styleComponent.GetSortedStyles())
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
            // No line of sight: walk at the target for a second, then try the cast again.
            if (WalkingForLineOfSight(spell, target))
                return;
            StandUp();
            // A spell with a cast time is interrupted by the bot's own swings: stop meleeing to cast it,
            // as players do. Instants weave between swings.
            if (spell.CastTime > 0 && _bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            _bot.TargetObject = target;
            if (target != null && target != _bot)
                Face(target);
            // The bot's client cannot answer line-of-sight checks.
            _bot.castingComponent.RequestCastSpell(spell, line, null, null);
        }

        #endregion

        #region Healing and support

        /// <summary>What the last heal check decided and why, for examine.</summary>
        public string LastHealInfo { get; private set; } = "not checked yet";
        private string _noHealPatientInfo;
        private int _noHealPatientThreshold;
        private int _noHealPatientGroupCount;

        private string NoHealPatientInfo(int threshold, int groupCount)
        {
            if (_noHealPatientInfo == null || _noHealPatientThreshold != threshold || _noHealPatientGroupCount != groupCount)
            {
                _noHealPatientThreshold = threshold;
                _noHealPatientGroupCount = groupCount;
                _noHealPatientInfo = $"nobody under {threshold}% among {groupCount} in group";
            }
            return _noHealPatientInfo;
        }

        private bool TryHealGroup()
        {
            if (_heals.Count == 0 && _groupHeals.Count == 0)
            {
                LastHealInfo = "knows no heals";
                return false;
            }

            // Between fights a healer with power to spare tops everyone up, so the group can pull again at once.
            int threshold = !Fighting && _bot.ManaPercent >= OutOfCombatHealManaPercent ? OutOfCombatHealPercent : HealThresholdPercent;
            List<GameLiving> members = GroupMembers();
            GameLiving patient = SelectHealPatient(_bot, members, threshold, out int hurtCount, out bool groupHasHealer);
            if (patient == null)
            {
                LastHealInfo = NoHealPatientInfo(threshold, members.Count);
                return false;
            }

            // Only dedicated healers top people up; hybrids step in when someone is in trouble, sooner
            // when the group has no healer of its own.
            if (_bot.Role != BotRole.Healer)
            {
                if (patient.HealthPercent > (groupHasHealer ? EmergencyHealPercent : HybridHealPercent))
                    return false;
            }

            if (hurtCount >= 3)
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
            if (heal == null && patient.HealthPercent <= EmergencyHealPercent)
            {
                if (TryQuickcast(patient, emergencyHeal: true))
                    return true;
            }
            if (heal == null && _bot.Role == BotRole.Healer && Party == null && HealBlockedByInterrupt())
            {
                // Someone needs a heal and only the hits it is taking stop it: stop fighting, step away.
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                GameNPC attacker = null;
                foreach (GameNPC npc in _bot.GetNPCsInRadius(MeleeRange + 150))
                {
                    if (!npc.IsAlive || npc.TargetObject != _bot)
                        continue;
                    attacker = npc;
                    break;
                }
                if (attacker != null)
                    MoveAway(attacker, 400, ThinkInterval);
                LastTactic = "stepping back to heal";
                return true;
            }
            if (heal == null)
            {
                (Spell Spell, SpellLine Line) best = _heals.Count > 0 ? _heals[0] : _groupHeals[0];
                LastHealInfo = $"{patient.Name} at {patient.HealthPercent}% but can't cast {best.Spell.Name}: power {best.Spell.Power}/{_bot.Mana}, "
                    + $"cooldown {_bot.GetSkillDisabledDuration(best.Spell)}ms, interrupted {_bot.GetInterruptRemainingDuration()}ms";
                return false;
            }

            LastHealInfo = $"healing {patient.Name} ({patient.HealthPercent}%) with {heal.Value.Spell.Name}";
            int healRange = Math.Max(300, heal.Value.Spell.Range - 50);
            if (!_bot.IsWithinRadius(patient, healRange))
            {
                // Go to them rather than keep fighting while they die.
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                MoveTowards(new Vector3(patient.X, patient.Y, patient.Z), healRange - 150, ThinkInterval);
                return true;
            }

            StopMoving();
            Cast(heal.Value.Spell, heal.Value.Line, patient);
            return true;
        }

        /// <summary>Keep the first member on equal health, as the stable health sort did.
        /// Healer presence deliberately includes living members beyond healing range or in another region.</summary>
        internal static GameLiving SelectHealPatient(BotPlayer bot, List<GameLiving> members, int threshold,
            out int hurtCount, out bool groupHasHealer)
        {
            GameLiving patient = null;
            int lowestHealth = int.MaxValue;
            hurtCount = 0;
            groupHasHealer = false;
            foreach (GameLiving member in members)
            {
                if (!member.IsAlive)
                    continue;
                if (member != bot && member is BotPlayer { Role: BotRole.Healer })
                    groupHasHealer = true;
                if (member.CurrentRegion != bot.CurrentRegion || !member.IsWithinRadius(bot, HealSearchRadius))
                    continue;
                int health = member.HealthPercent;
                if (health >= threshold)
                    continue;
                hurtCount++;
                if (health < lowestHealth)
                {
                    patient = member;
                    lowestHealth = health;
                }
            }
            return patient;
        }

        private bool TryResurrectGroupMember()
        {
            if (_resurrect == null || _bot.InCombat || _resurrect.Value.Spell.Power > _bot.Mana
                || _bot.GetSkillDisabledDuration(_resurrect.Value.Spell) > 0)
                return false;

            // Bots get themselves back up; real players get the resurrection prompt.
            GamePlayer dead = SelectResurrectionTarget(_bot, GroupMembers());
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

        /// <summary>
        /// Dragon/NPC objectives: rez any dead same-realm player (bots too) nearby, even mid-fight.
        /// Bots accept on the spot (see ResurrectSpellHandler).
        /// </summary>
        private bool TryResurrectRaidAlly()
        {
            if (!SpreadsOut || _resurrect == null || _resurrect.Value.Spell.Power > _bot.Mana
                || _bot.GetSkillDisabledDuration(_resurrect.Value.Spell) > 0)
                return false;

            GamePlayer dead = SelectRaidResurrectionTarget(_bot);
            if (dead == null)
                return false;

            if (!_bot.IsWithinRadius(dead, Math.Max(200, _resurrect.Value.Spell.Range - 50)))
            {
                MoveTowards(new Vector3(dead.X, dead.Y, dead.Z), 150, ThinkInterval);
                LastTactic = $"walking to resurrect {dead.Name}";
                return true;
            }

            StopMoving();
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            LastTactic = $"resurrecting {dead.Name}";
            Cast(_resurrect.Value.Spell, _resurrect.Value.Line, dead);
            return true;
        }

        private readonly List<GamePlayer> _raidDead = new();

        /// <summary>Closest dead realm-mate within 1500 that nobody is already rezzing.</summary>
        internal GamePlayer SelectRaidResurrectionTarget(BotPlayer bot)
        {
            _raidDead.Clear();
            bot.CurrentRegion.GetInRadius(bot, eGameObjectType.PLAYER, 1500, _raidDead);
            GamePlayer best = null;
            float bestDistance = float.MaxValue;
            foreach (GamePlayer player in _raidDead)
            {
                if (player == bot || player.IsAlive || player.Realm != bot.Realm || player.HasPermanentDeathMode
                    || player.ObjectState != GameObject.eObjectState.Active
                    || player.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null
                    || IsBeingResurrectedByAnotherBot(player, bot))
                    continue;
                float distance = Vector3.DistanceSquared(new Vector3(player.X, player.Y, player.Z), new Vector3(bot.X, bot.Y, bot.Z));
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = player;
                }
            }
            _raidDead.Clear();
            return best;
        }

        private static bool IsBeingResurrectedByAnotherBot(GamePlayer dead, BotPlayer self)
        {
            foreach (GamePlayer other in dead.GetPlayersInRadius(1500))
                if (other is BotPlayer bot && bot != self && bot.IsAlive && bot.IsCasting && bot.TargetObject == dead)
                    return true;
            return false;
        }

        internal static GamePlayer SelectResurrectionTarget(BotPlayer bot, List<GameLiving> members)
        {
            foreach (GameLiving member in members)
            {
                if (member is GamePlayer player && player is not BotPlayer && !player.IsAlive
                    && player.CurrentRegion == bot.CurrentRegion && player.IsWithinRadius(bot, 1500))
                    return player;
            }
            return null;
        }

        private bool TryBuffGroup(long now)
        {
            if (now < _nextBuffCheck || _buffs.Count == 0)
                return false;
            _nextBuffCheck = now + BuffCheckMilliseconds;

            _buffMembers.Clear();
            foreach (GameLiving member in GroupMembers())
            {
                if (member.IsAlive && member.CurrentRegion == _bot.CurrentRegion && member.IsWithinRadius(_bot, 1500))
                    _buffMembers.Add(member);
            }
            List<GameLiving> members = _buffMembers;

            foreach ((Spell spell, SpellLine line) in _buffs)
            {
                if (!CanAfford(spell) || spell.Concentration > _bot.Concentration)
                    continue;

                GameLiving target = null;
                if (spell.Target == eSpellTarget.SELF)
                {
                    if (!HasEffectOf(_bot, spell))
                        target = _bot;
                }
                else if (spell.Target == eSpellTarget.GROUP)
                {
                    for (int i = 0; i < members.Count; i++)
                    {
                        if (!HasEffectOf(members[i], spell))
                        {
                            target = _bot;
                            break;
                        }
                    }
                }
                else
                {
                    int range = Math.Max(300, spell.Range - 50);
                    for (int i = 0; i < members.Count; i++)
                    {
                        GameLiving member = members[i];
                        if (WantsBuff(member, spell) && !HasEffectOf(member, spell) && _bot.IsWithinRadius(member, range))
                        {
                            target = member;
                            break;
                        }
                    }
                }
                if (target == null)
                    continue;

                // Moving interrupts a cast, and the buffs are worth the few seconds it costs.
                StopMoving();
                Cast(spell, line, target);
                // More buffs probably wait: look again as soon as this cast ends.
                _nextBuffCheck = now + 500;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Whether a groupmate gets a single-target buff. Concentration is scarce: acuity goes to casters
        /// and healers only, strength/dexterity/quickness/constitution to everyone but pure casters.
        /// </summary>
        private static bool WantsBuff(GameLiving member, Spell spell)
        {
            if (member is not GamePlayer player)
                return true;
            BotRole role = BotRoles.DefaultRole((eCharacterClass) player.CharacterClass.ID);
            return spell.SpellType switch
            {
                eSpellType.AcuityBuff => role is BotRole.Caster or BotRole.Healer,
                eSpellType.StrengthBuff or eSpellType.DexterityBuff or eSpellType.ConstitutionBuff
                    or eSpellType.StrengthConstitutionBuff or eSpellType.DexterityQuicknessBuff => role != BotRole.Caster,
                _ => true
            };
        }

        private void Rest(GamePlayer owner)
        {
            // Autonomous parties rest together when their plan says so, and stand when it says go.
            if (Party != null)
            {
                // The whole group sits together while it rests, as players do, and gets up when it moves on.
                // So does it through a long town stay, if this member is one to sit down.
                bool rest = (Party.Planner.Activity == BotActivity.Resting || (Party.Lingering && _bot.Habits.SitsWhileLingering))
                    && !Fighting && !_bot.IsMoving;
                if (rest != _bot.IsSitting)
                    _bot.Sit(rest);
                return;
            }

            bool low = _bot.HealthPercent < RestBelowPercent || (_bot.MaxMana > 0 && _bot.ManaPercent < RestBelowPercent);
            bool full = _bot.HealthPercent >= RestUntilPercent && (_bot.MaxMana == 0 || _bot.ManaPercent >= RestUntilPercent);

            if (!_bot.IsSitting && low && !Fighting && !owner.IsMoving)
                _bot.Sit(true);
            else if (_bot.IsSitting && (full || owner.IsMoving || Fighting))
                _bot.Sit(false);
        }

        private void StandUp()
        {
            if (_bot.IsSitting)
                _bot.Sit(false);
        }

        internal static bool HasDamageOverTimeEffect(GameLiving target, Spell spell)
        {
            foreach (ECSGameSpellEffect effect in target.effectListComponent.GetSpellEffects(eEffect.DamageOverTime))
            {
                Spell active = effect.SpellHandler?.Spell;
                if (!effect.IsActive || active == null) continue;
                if (active.ID == spell.ID) return true;
                // Match native DoT stacking: effect groups first, otherwise type and pulse frequency.
                if (spell.EffectGroup != 0 || active.EffectGroup != 0)
                {
                    if (spell.EffectGroup == active.EffectGroup) return true;
                }
                else if (active.SpellType == spell.SpellType && active.Frequency == spell.Frequency)
                    return true;
            }
            return false;
        }

        // Runs for every buff x group member on each buff check, so it scans in place rather than copying the effects.
        private static bool HasEffectOf(GameLiving living, Spell spell)
        {
            return living.effectListComponent.AnySpellEffect(static (effect, spell) =>
            {
                Spell active = effect.SpellHandler?.Spell;
                if (active == null)
                    return false;
                return active.ID == spell.ID || (spell.EffectGroup != 0 && active.EffectGroup == spell.EffectGroup)
                    || (active.SpellType == spell.SpellType && active.SpellType != eSpellType.Unknown && spell.IsBuff && active.IsBuff);
            }, spell);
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
            _travelSpeeds.Clear();
            _resurrect = null;
            ClearTactical();

            // List casters (wizards...) keep spells in list lines, worked out here from the bot's specs;
            // spec-line casters (clerics, healers, hybrids) have theirs among the usable skills, paired
            // with their line.
            BotSpellCatalog all = ListSpells();
            // The game reads a player's list spells to start reuse timers (DisableSpellAndSpellsOfSameGroup):
            // the bot's own list, so an instant heal with a 15 minute reuse isn't cast back to back.
            UsableListSpells = all.GroupListSpells();
            var usableSkills = _bot.GetAllUsableSkills(true);
            all.AppendUsableSkills(usableSkills);

            // Keep the strongest of each kind; lower ranks are only fallbacks for mana.
            all.SortByLevel();
            foreach (BotSpellCatalog.Entry entry in all.Entries)
            {
                Spell spell = entry.Spell;
                SpellLine line = entry.Line;
                if (IsUsableShot(spell))
                {
                    _shots.Add((spell, line));
                    continue;
                }

                switch (spell.SpellType)
                {
                    case eSpellType.SpeedEnhancement:
                        if (spell.Target is eSpellTarget.SELF or eSpellTarget.GROUP or eSpellTarget.REALM)
                            _travelSpeeds.Add((spell, line));
                        break;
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
                        if (ClassifyTactical(spell, line))
                            break;
                        if (IsUsefulBuff(spell) && !HasBuffKind(spell))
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

            AoeRadius = 0;
            foreach ((Spell spell, _) in _nukes)
                if (spell.Range > 0 && spell.Radius > AoeRadius) AoeRadius = spell.Radius;
            HasPointBlankAoe = _pbaes.Count > 0;

            // A healer or caster that found nothing read its spells before they were loaded (a bot just
            // restored or spawned): look again in a few seconds, not in five minutes. A healer with no
            // heals in the meantime meleed while its group died.
            bool missing = _bot.Role == BotRole.Healer ? _heals.Count == 0 && _groupHeals.Count == 0
                : _bot.Role == BotRole.Caster && _nukes.Count == 0 && _pbaes.Count == 0;
            if (missing)
                _spellsCachedAt = GameLoop.GameLoopTime - SpellCacheMilliseconds + EmptySpellRetryMilliseconds;

            CacheCombatAbilities(usableSkills);
        }

        private const int EmptySpellRetryMilliseconds = 5000;

        private bool HasBuffKind(Spell spell)
        {
            foreach ((Spell existing, _) in _buffs)
                if (existing.SpellType == spell.SpellType && existing.Target == spell.Target) return true;
            return false;
        }

        /// <summary>The bot's list spells by line, as the player skill list would hold them (see <see cref="BotPlayer.GetAllUsableListSpells"/>).</summary>
        internal List<(SpellLine, List<Skill>)> UsableListSpells { get; private set; } = new();

        /// <summary>The widest area nuke the bot can cast at range (0 for none): what lets it pull a pack.</summary>
        internal int AoeRadius { get; private set; }

        /// <summary>The bot has damage that hits everything around it.</summary>
        internal bool HasPointBlankAoe { get; private set; }

        /// <summary>Any area damage, at range or around itself.</summary>
        internal bool HasAoe => AoeRadius > 0 || HasPointBlankAoe;

        /// <summary>
        /// The spells of the bot's list lines, by the same rules the player skill list uses (base lines
        /// up to the bot's level, spec lines up to its spec; the class's own lines when it has any).
        /// Worked out here instead of read from the player's list: that list is built by writing each
        /// player's level into the shared spell line objects, which bots reading their spells at the
        /// same time on the game loop's workers got wrong, and an enchanter found no spells at all.
        /// </summary>
        private BotSpellCatalog ListSpells() => BotSpellCatalog.Read(_bot.GetSpecList(), _bot.CharacterClass.ID, _bot.Level,
            SkillBase.GetSpecsSpellLines, SkillBase.GetSpellList);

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
            // Concentration buffs (most buffer classes' stat and armor buffs) last as long as the caster
            // keeps them up; timed ones are worth casting from a minute.
            if (!spell.IsBuff || spell.IsPulsing || (!spell.IsConcentration && spell.Duration < 60000))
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

            // Old Thidranki: like a player, release to the realm's border keep unless a groupmate rezzes first.
            if (InThidranki && _bot.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia)
            {
                if (now - _diedAt >= ThidrankiReleaseMilliseconds)
                {
                    // The keep's own spot, as players release there: a random offset could land inside a wall.
                    _bot.ReleasingToThidrankiKeep = true;
                    try
                    {
                        if (RespawnAt(ThidrankiWarfront.BorderKeepSpot(_bot.Realm), frontier: false))
                            LastTactic = "released to the border keep";
                    }
                    finally
                    {
                        _bot.ReleasingToThidrankiKeep = false;
                    }
                }
                return;
            }

            // Objective members can be several zones apart. Recover each one near
            // its own body rather than releasing a split party at one member's spot.
            if (Party != null && _realmObjective == null && Party.ThinkDead(_bot, now - _diedAt))
                return;

            // Following an owner out of the region needs a living body.
            GamePlayer anchor = _anchor ?? Owner;
            bool ownerLeft = anchor != null && anchor != _bot && anchor.CurrentRegion != _bot.CurrentRegion && anchor.IsAlive;
            bool settled = now - _diedAt >= ReviveAfterDeathMilliseconds
                && !AnyGroupMemberInCombatWithin(ReviveAfterCombatMilliseconds);
            if (ownerLeft || settled)
            {
                // Over-cap players release to bind from a battleground (GamePlayer.Release); bots do too.
                if (IsOverBattlegroundCap(_bot) && BotFrontierRespawn.TryBind(_bot, out WorldPoint bind))
                {
                    RespawnAt(bind, frontier: false);
                    return;
                }
                if (Party != null && (!ownerLeft || BotFrontierRespawn.IsFrontier(_bot.CurrentZone)))
                {
                    bool frontier = BotFrontierRespawn.IsFrontier(_bot.CurrentZone);
                    WorldPoint spot;
                    if (frontier)
                    {
                        if (!BotFrontierRespawn.TryResolve(new WorldPoint(_bot.CurrentRegionID, new(_bot.X, _bot.Y, _bot.Z)), _bot.Realm, out spot)
                            && !BotFrontierRespawn.TryBind(_bot, out spot))
                        {
                            WaitForFrontierRespawn();
                            return;
                        }
                    }
                    else spot = Party.SafeSpotFor(_bot);
                    RespawnAt(spot, frontier);
                    return;
                }
                Revive();
            }
        }

        internal static bool IsOverBattlegroundCap(GamePlayer bot)
        {
            DbBattleground battleground = GameServer.KeepManager.GetBattleground(bot.CurrentZone?.ID == OldThidranki.ZoneId ? OldThidranki.ZoneId : bot.CurrentRegionID);
            return battleground != null && (bot.Level > battleground.MaxLevel || bot.RealmLevel > battleground.MaxRealmLevel);
        }

        /// <summary>Records where the bot gets up, relative to where it fell, for /autobot info and examine.</summary>
        internal void NoteGotUp(BotPlayer bot, WorldPoint spot)
        {
            float distance = spot.Region == bot.CurrentRegionID
                ? Vector2.Distance(new(bot.X, bot.Y), new(spot.Position.X, spot.Position.Y))
                : float.PositiveInfinity;
            LastTactic = float.IsPositiveInfinity(distance) ? $"got up in region {spot.Region}" : $"got up {distance:0} from where it fell";
        }

        internal void WaitForFrontierRespawn() => LastTactic = "waiting for a safe friendly frontier keep or border keep";

        internal bool RespawnAt(WorldPoint destination, bool frontier)
        {
            NoteGotUp(_bot, destination);
            // MoveTo forbids a corpse changing region. Restore health for the move, then publish revival.
            ReturningFromFrontierRespawn = frontier && Party?.Members.Count > 1;
            _bot.Health = System.Math.Max(1, _bot.MaxHealth / 2);
            if (!_bot.MoveTo(destination.Region, (int)destination.Position.X, (int)destination.Position.Y, (int)destination.Position.Z, _bot.Heading))
            {
                _bot.Health = 0;
                ReturningFromFrontierRespawn = false;
                LastTactic = "respawn move refused; remaining dead";
                return false;
            }
            Revive();
            return true;
        }

        /// <summary>Brings the bot back to life where it stands, as a resurrection would.</summary>
        internal void Revive()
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
            _bot.OnPositionUpdateFromPacket(_bot.movementComponent.PacketPosition);
            Say("I'm back on my feet.");
        }

        #endregion

        #region Movement

        private bool FollowOwner(GamePlayer owner, long elapsed)
        {
            int distance = (int) _bot.GetDistanceTo(owner);
            if (distance > TeleportToOwnerDistance && Party == null && !ReturningFromFrontierRespawn)
            {
                TeleportToOwner(owner);
                return true;
            }

            // Stranded where the navmesh has no way to the anchor at all (an island of mesh): walking
            // will never work, so rejoin the party instead of standing there for hours.
            if (Party != null && distance > StrandedFollowDistance
                && _pathResult.Status is not (PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound)
                && GameLoop.GameLoopTime - _lastMovementProgressAt > StrandedFollowMilliseconds)
            {
                LastTactic = $"no path to {owner.Name}: rejoined the party";
                TeleportToOwner(owner);
                return true;
            }

            // Keep running behind a leader on the move instead of stopping and starting every think,
            // which clients show as a figure sliding without its run animation.
            bool keepPace = _moving && owner.IsMoving && distance > FollowStopDistance(owner);
            if (!keepPace && distance <= FollowDistance + (_moving ? 0 : FollowSlack))
                return false;

            // Keep up with a sprinting leader.
            bool sprint = owner.IsSprinting && _bot.EndurancePercent > 15;
            if (sprint != _bot.IsSprinting)
                _bot.Sprint(sprint);

            // On the road, walk where the leader walked: it went round what would attack.
            // A path only ever covers one zone: a leader (or footstep) over a zone border, or on mesh this
            // zone can't reach, needs the walk to the border crossing and over it, as the leader did.
            if (Party?.NextFootstep(_bot) is Vector3 footstep && distance > FollowDistance * 2)
            {
                if (!FollowAcrossZones(footstep, owner.Name, elapsed))
                    MoveTowards(footstep, 40, elapsed);
                return true;
            }
            if (Party != null && FollowAcrossZones(new Vector3(owner.X, owner.Y, owner.Z), owner.Name, elapsed))
                return true;

            // Path to the owner, not to a spot beside them: in tunnels a side spot lies inside rock and
            // snaps onto the wrong corridor. Each bot stops a little further back so they don't stack.
            MoveTowards(new Vector3(owner.X, owner.Y, owner.Z), FollowStopDistance(owner), elapsed);
            return true;
        }

        private readonly BotZoneCrossingPlans _followCrossings = new();

        /// <summary>Walks towards a goal past a zone border or disconnected mesh; false when a plain path will do.</summary>
        private bool FollowAcrossZones(Vector3 goal, string towards, long elapsed)
        {
            Zone zone = _bot.CurrentZone;
            if (zone == null)
                return false;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            Vector3 here = _bot.movementComponent.PacketPosition;
            bool separated = zone.IsPointInZone(goal)
                && pathing.TryGetConnectivityComponent(zone, here, out ulong from, out bool fromComplete)
                && pathing.TryGetConnectivityComponent(zone, goal, out ulong to, out bool toComplete)
                && fromComplete && toComplete && from != to;
            if (zone.IsPointInZone(goal) && !separated)
                return false;

            if (!_followCrossings.TryGet(zone, here, goal, pathing, GameLoop.GameLoopTime, BotWrites.InBackground, out BotZoneNavigation.Portal crossing))
            {
                // Still searching, or there is no crossing: the stranded check rejoins the party if it lasts.
                StopMoving($"no zone crossing towards {towards} (yet)");
                return true;
            }
            bool localPassage = zone.IsPointInZone(crossing.Entry);
            if (Vector3.Distance(here, crossing.Exit) <= (localPassage ? 4 : 48))
                WalkStraightTo(crossing.Entry, localPassage ? 0 : 4, elapsed);
            else
                WalkTo(crossing.Exit, localPassage ? 0 : 24, elapsed);
            return true;
        }

        private bool HoldCamp(long elapsed)
        {
            Vector3 slot = Party.CampSlot(_bot);
            if (Vector2.Distance(new(_bot.X, _bot.Y), new(slot.X, slot.Y)) <= 120)
                return false;
            MoveTowards(slot, 60, elapsed);
            return true;
        }

        private int FollowStopDistance(GamePlayer owner)
        {
            IReadOnlyList<BotPlayer> bots = Party != null ? Party.Members : BotManager.GetSummoned(owner);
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
            if (ReturningFromFrontierRespawn)
            {
                StopMoving();
                return;
            }
            StandUp();
            _bot.attackComponent.StopAttack();
            _bot.MoveTo(owner.CurrentRegionID, owner.X, owner.Y, owner.Z, owner.Heading);
        }

        // A goal on another floor (a monster in the room below) is not reached by standing over it:
        // keep walking the path down. Slopes and stairs stay well inside this height.
        private const int StopHeightTolerance = 160;

        private static bool WithinStop(Vector3 position, Vector3 goal, int stopDistance) =>
            Vector2.Distance(new(position.X, position.Y), new(goal.X, goal.Y)) <= stopDistance
            && Math.Abs(goal.Z - position.Z) <= Math.Max(stopDistance, StopHeightTolerance);

        private void MoveTowards(Vector3 goal, int stopDistance, long elapsed)
        {
            // Committed to a ladder: the brain asks again once the bot is off it.
            if (_climb != null)
                return;
            if (_portalPassage is BotMovementSafety.PortalPassage passage && passage.End != goal)
            {
                SuspendWallPassage();
                _portalPassage = null;
            }
            StandUp();
            long now = GameLoop.GameLoopTime;
            Vector3 position = _bot.movementComponent.PacketPosition;
            _hasMoveRequest = true;
            _lastMoveAttemptAt = now;
            _moveGoal = goal;
            _moveStop = stopDistance;

            if (WithinStop(position, goal, stopDistance))
            {
                _lastMovementStop = "within requested stopping distance (XY, same floor)";
                StopMoving(_lastMovementStop);
                return;
            }

            // A far goal that moved a little (a walking leader, a running monster) doesn't need a new path
            // yet: allow it to drift a quarter of the way. Replotting every 160 was the costliest pathing.
            float goalDrift = Math.Max(PathReplotGoalMoved, Vector2.Distance(new(position.X, position.Y), new(goal.X, goal.Y)) / 4);
            // A goal the navmesh just found no way to is not asked again every think: failed searches are
            // the slowest ones, and thousands of bots retrying them four times a second added up.
            bool justFailed = _path.Count == 0 && now - _pathFailedAt < PathRetryMilliseconds
                && Vector3.Distance(goal, _pathFailedGoal) <= goalDrift;
            if (!justFailed && (_path.Count == 0 || Vector3.Distance(goal, _pathGoal) > goalDrift || now - _pathPlottedAt > PathReplotMilliseconds))
            {
                PlotPath(position, goal);
            }

            if (!_moving)
            {
                _stuckCheckPosition = position;
                _stuckCheckTime = now;
            }
            else if (now - _stuckCheckTime > StuckMilliseconds)
            {
                if (Vector3.Distance(position, _stuckCheckPosition) < 50)
                {
                    // A blocked route is not permission to teleport through the obstacle.
                    StuckCount++;
                }
                _stuckCheckPosition = position;
                _stuckCheckTime = now;
            }

            _moveRequestedAt = now;
            if (!_moving)
                _lastStepAt = now;
            _moving = true;
            _speed = _bot.MaxSpeed;
            _bot.CurrentSpeed = (short) _speed;
            Step(now);
        }

        // Where the bot is walking to; it steps there every game tick, not only on thinks, so clients see
        // it run smoothly instead of jumping four times a second.
        private Vector3 _moveGoal;
        // Max speed, read once per think: working it out every step of every bot cost real time.
        private int _speed;
        private int _moveStop;
        private long _moveRequestedAt;
        private long _lastStepAt;

        /// <summary>One game tick of walking along the path. Stops when the brain no longer asks to move.</summary>
        private void Step(long now)
        {
            if (!_moving || _climb != null)
                return;

            // The brain asks again every think while it wants to keep walking.
            if (now - _moveRequestedAt > ThinkInterval * 2)
            {
                StopMoving("movement request expired: brain stopped renewing it");
                return;
            }

            TakeReplot();
            long elapsed = Math.Clamp(now - _lastStepAt, 0, 500);
            _lastStepAt = now;
            Vector3 position = _bot.movementComponent.PacketPosition;

            if (WithinStop(position, _moveGoal, _moveStop))
            {
                StopMoving("within requested stopping distance (XY, same floor)");
                return;
            }
            if (_path.Count == 0)
            {
                StopMoving("no remaining path waypoints; check last path result");
                return;
            }

            float step = Math.Max(1, _speed) * elapsed / 1000f;
            Vector3 next = position;
            bool blocked = false;
            int skippedCorners = 0;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (TryUseDoor(now, position, _path[0]))
                return; // A keep door may have teleported the bot and cleared its path.
            while (step > 0 && _path.Count > 0)
            {
                if (_portalPassage == null && _links.Count > 0 && TryStartClimb(next, now))
                    break;
                Vector3 waypoint = _path[0];
                // Ground movement spends its budget in XY and gets its height from the checked surface
                // query below. Measuring a corner in 3D can spend every tick approaching a height which
                // the surface keeps correcting, until XY progress rounds to zero.
                float distance = _portalPassage.HasValue ? Vector3.Distance(next, waypoint)
                    : Vector2.Distance(new(next.X, next.Y), new(waypoint.X, waypoint.Y));
                if (distance == 0) // Preserve the speed limit for purely vertical segments.
                    distance = Vector3.Distance(next, waypoint);
                Vector3 requested = distance <= step ? waypoint : next + (waypoint - next) / distance * step;
                Vector3 accepted;
                bool allowed = _portalPassage is BotMovementSafety.PortalPassage passage
                    ? BotMovementSafety.TryConstrainPortalStep(_bot.CurrentRegion, pathing, passage, next, requested, out accepted)
                    : BotMovementSafety.TryConstrainStep(_bot.CurrentRegion, pathing, next, requested,
                        _bot.IsAutonomous && BotWrites.InBackground, out accepted);
                if (!allowed)
                {
                    // Corners a few units off that the surface will not step onto (a mesh edge right beside the
                    // bot, often two in a row) held bots on one spot for good, e.g. at Bledmeer Faste. Skip them and
                    // head for the corner after: that step is checked the same way, so it cannot cut through a wall.
                    if (!_portalPassage.HasValue && skippedCorners < 4 && _path.Count > 1 && distance <= 16)
                    {
                        skippedCorners++;
                        _path.RemoveAt(0);
                        continue;
                    }
                    next = accepted;
                    blocked = true;
                    break;
                }
                next = accepted;
                if (distance <= step)
                {
                    step -= distance;
                    _path.RemoveAt(0);
                    continue;
                }
                step = 0;
            }

            if (_climb != null)
            {
                if (next != position)
                    _bot.OnPositionUpdateFromPacket(next);
                return;
            }

            if (blocked)
            {
                StopMoving();
                NotePath("movement blocked by navigation or zone boundary: replanning");
            }

            if (next == position)
                return;

            _bot.Heading = _bot.GetHeading((int) next.X, (int) next.Y);
            _bot.CurrentSpeed = blocked ? (short) 0 : (short) _speed;
            _bot.OnPositionUpdateFromPacket(next);
            _bot.OnHeadingPacketReceived();
        }

        private bool TryUseDoor(long now, Vector3 position, Vector3 waypoint)
        {
            if (now < _nextDoorCheck || _bot.CurrentRegion == null)
                return false;
            _nextDoorCheck = now + 1000;
            _nearbyDoors.Clear();
            _bot.CurrentRegion.GetInRadius(new Point3D(position.X, position.Y, position.Z), eGameObjectType.DOOR, 200, _nearbyDoors);
            foreach (GameDoorBase door in _nearbyDoors)
            {
                if (door.State != eDoorState.Closed || !door.IsWithinRadius(_bot, door.InteractDistance)
                    || !DoorAhead(position, waypoint, new Vector3(door.X, door.Y, door.Z)))
                    continue;
                // Ordinary doors use the door request's realm and lock rules. The generic
                // attack rules can classify neutral door fixtures as hostile.
                if (door is GameDoor)
                {
                    if (door.CanBeOpenedViaInteraction && (door.Realm == _bot.Realm || door.Realm == eRealm.Door))
                        door.Open(_bot);
                    continue;
                }
                if (GameServer.ServerRules.IsAllowedToAttack(_bot, door, true))
                    continue;
                // Posterns can be unattackable even when they belong to an enemy.
                if (door is GameKeepDoor keep && GameServer.KeepManager.IsEnemy(keep, _bot))
                    continue;
                if (door is GameRelicDoor && !GameServer.ServerRules.IsSameRealm(_bot, door, true))
                    continue;
                if (door.CanBeOpenedViaInteraction)
                    door.Open(_bot);
                else
                    door.Interact(_bot);
                return _bot.movementComponent.PacketPosition != position;
            }
            return false;
        }

        internal static bool DoorAhead(Vector3 position, Vector3 waypoint, Vector3 door)
        {
            Vector2 direction = new(waypoint.X - position.X, waypoint.Y - position.Y);
            Vector2 offset = new(door.X - position.X, door.Y - position.Y);
            if (direction.LengthSquared() < 1 || Math.Abs(door.Z - position.Z) > 100)
                return false;
            direction = Vector2.Normalize(direction);
            float forward = Vector2.Dot(offset, direction);
            return forward > 0 && Math.Abs(offset.X * direction.Y - offset.Y * direction.X) <= 80;
        }

        /// <summary>The spells this bot found, for /bot debug.</summary>
        public string SpellSummary => $"{_heals.Count} heals, {_groupHeals.Count} group heals, {_nukes.Count} nukes, {_pbaes.Count} pbaoe, {_shots.Count} shots, {_buffs.Count} buffs, rez: {(_resurrect != null ? "yes" : "no")}";

        /// <summary>What the last path request did, for /bot debug.</summary>
        // Kept as data and only turned into text when someone looks: formatting it for every path of
        // thousands of bots was a steady stream of garbage.
        public string LastPathInfo => _pathNote ?? _pathResult.ToString();
        private string _pathNote = "no path requested yet";
        private PathInfo _pathResult;

        private readonly record struct PathInfo(PathfindingStatus Status, int NodeCount, Vector3 Start, Vector3 RawGoal, Vector3 Goal, Vector3? Next)
        {
            public override string ToString() =>
                $"{Status}, {NodeCount} nodes; start {Fmt(Start)}, goal {Fmt(RawGoal)}->{Fmt(Goal)}{(Next is Vector3 next ? $"; next {Fmt(next)}" : string.Empty)}";
        }

        private void NotePath(string note) => _pathNote = note;
        private Zone _noMeshNoteZone;

        private void NotePath(PathInfo result)
        {
            _pathNote = null;
            _pathResult = result;
        }

        private void NotePathFailed(Vector3 goal)
        {
            _pathFailedGoal = goal;
            _pathFailedAt = GameLoop.GameLoopTime;
        }

        private void PlotPath(Vector3 start, Vector3 goal)
        {
            long pathStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            try
            {
                PlotPathNow(start, goal);
            }
            finally
            {
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Path", pathStarted);
            }
        }

        private void PlotPathNow(Vector3 start, Vector3 goal)
        {
            _portalPassage = null;
            // Never walk anywhere outside every zone: that is off the map (or a hole in it), and a
            // straight walk without a navmesh would take the bot (and its pet) there.
            if (_bot.CurrentRegion?.GetZone((int) goal.X, (int) goal.Y) == null)
            {
                _pathGeneration++;
                _path.Clear();
                _links.Clear();
                _pathGoal = goal;
                _pathPlottedAt = GameLoop.GameLoopTime;
                NotePath($"goal {Fmt(goal)} is off the map: not going");
                NotePathFailed(goal);
                return;
            }

            Zone zone = _bot.CurrentZone;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            bool navmesh = zone != null && pathing.IsAvailable && pathing.HasNavmesh(zone);

            // Already walking somewhere: keep at it while the new path is found off the game loop.
            // Tests run everything in line, as they do BotWrites.
            if (navmesh && _path.Count > 0 && BotWrites.InBackground)
            {
                ReplotInBackground(pathing, zone, start, goal);
                return;
            }

            _pathGeneration++;
            _path.Clear();
            _links.Clear();
            _pathGoal = goal;
            _pathPlottedAt = GameLoop.GameLoopTime;

            if (zone == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
            {
                if (_bot.IsAutonomous && BotWrites.InBackground)
                {
                    // Not asked again every think (as a failed search is not), and the note is only rebuilt for
                    // a new zone: bots standing in a zone without a mesh did both four times a second.
                    if (_noMeshNoteZone != zone || _pathNote == null)
                    {
                        _noMeshNoteZone = zone;
                        NotePath($"zone {zone?.ID} (skin {zone?.ZoneSkinID}) has no navmesh: not walking blindly");
                    }
                    NotePathFailed(goal);
                    return;
                }
                // Companions and the explicit no-mesh test world retain their fallback.
                _path.Add(goal);
                NotePath($"zone {zone?.ID} (skin {zone?.ZoneSkinID}) has no navmesh: walking straight");
                return;
            }

            List<Vector3> found = FindPath(pathing, zone, start, goal, out PathInfo info, out List<OffMeshLink> links);
            NotePath(info);
            if (found != null) // Never cut through walls; the stuck check teleports the bot if this lasts.
            {
                _path.AddRange(found);
                if (links != null)
                    _links.AddRange(links);
            }
            else
                NotePathFailed(goal);
        }

        /// <summary>
        /// A new path for a bot already walking one, found on a worker thread (navmesh queries are per
        /// thread): thousands of bots replotting on the game loop was its biggest bot cost. The bot keeps
        /// its old path until <see cref="TakeReplot"/> picks the new one up.
        /// </summary>
        private void ReplotInBackground(IPathfindingMgr pathing, Zone zone, Vector3 start, Vector3 goal)
        {
            if (_stopped || _replotting || !ReplotAdmission.Wait(0))
                return;
            _replotting = true;
            int generation = ++_pathGeneration;
            _pathGoal = goal;
            _pathPlottedAt = GameLoop.GameLoopTime;
            // The worker must not keep a removed bot (and its whole player/world graph) alive
            // merely because a navmesh query is still finishing.
            WeakReference<BotBrain> brainReference = _selfReference;
            try
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        if (!brainReference.TryGetTarget(out BotBrain brain) || brain._stopped)
                            return;

                        List<Vector3> found = FindPath(pathing, zone, start, goal, out PathInfo info, out List<OffMeshLink> links);
                        if (brainReference.TryGetTarget(out brain) && !brain._stopped)
                            brain._replotted = new Replot(generation, found, links, info, null);
                    }
                    catch (Exception e)
                    {
                        if (brainReference.TryGetTarget(out BotBrain brain) && !brain._stopped)
                            brain._replotted = new Replot(generation, null, null, default, $"replot failed: {e.Message}");
                    }
                    finally
                    {
                        if (brainReference.TryGetTarget(out BotBrain brain))
                            brain._replotting = false;
                        ReplotAdmission.Release();
                    }
                });
            }
            catch
            {
                _replotting = false;
                ReplotAdmission.Release();
                throw;
            }
        }

        private sealed record Replot(int Generation, List<Vector3> Path, List<OffMeshLink> Links, PathInfo Info, string Failure);
        private volatile Replot _replotted;
        private volatile bool _replotting;
        private volatile bool _stopped;
        // Bumped whenever the path is set or cleared here, so a late replot for an older goal is dropped.
        private int _pathGeneration;

        private void TakeReplot()
        {
            if (_stopped)
                return;

            Replot replot = System.Threading.Interlocked.Exchange(ref _replotted, null);
            if (replot == null || replot.Generation != _pathGeneration)
                return;
            if (replot.Failure != null)
                NotePath(replot.Failure);
            else
                NotePath(replot.Info);
            if (replot.Path is not { Count: > 0 })
            {
                NotePathFailed(_pathGoal);
                ClearPath();
                StopMoving();
                return;
            }

            _path.Clear();
            _path.AddRange(replot.Path);
            _links.Clear();
            if (replot.Links != null)
                _links.AddRange(replot.Links);

            // An asynchronous result starts at an older position. Distance to a later corner cannot
            // prove the earlier corner was passed: a wall may separate them. Keep every unvisited turn.
            Vector3 at = _bot.movementComponent.PacketPosition;
            BotMovementSafety.RemoveReachedCorners(_path, at);
        }

        /// <summary>The navmesh path from start to goal, without the start node; null when there is none.</summary>
        // One node buffer per thread, reused: a new 512-node array per path was most of the server's garbage.
        [ThreadStatic]
        private static WrappedPathfindingNode[] _nodeBuffer;

        private static List<Vector3> FindPath(IPathfindingMgr pathing, Zone zone, Vector3 start, Vector3 goal, out PathInfo info,
            out List<OffMeshLink> links)
        {
            links = null;
            // Pass the real positions, as NPCs do: Detour finds the polygon under each with its own small
            // search box. Snapping with a big range first can pick a tunnel above or below in a layered
            // dungeon, and the bot then walks through rock to reach it.
            Vector3 rawGoal = goal;
            WrappedPathfindingNode[] nodes = _nodeBuffer ??= new WrappedPathfindingNode[512]; // Same size the NPC pathfinder uses.
            PathfindingResult result = pathing.GetPathStraight(zone, start, goal, pathing.BlockingDoorAvoidanceFilters, nodes);

            // A friendly closed gate needs interaction; its polygon is blocking until then.
            // Use the ordinary route only when avoidance cannot reach the destination. Each
            // movement step still enforces blocking doors, including hostile ones.
            if (result.Status != PathfindingStatus.PathFound)
            {
                PathfindingResult throughDoors = pathing.GetPathStraight(zone, start, goal, pathing.DefaultFilters, nodes);
                if (throughDoors.Status == PathfindingStatus.PathFound)
                    result = throughDoors;
                else
                    result = pathing.GetPathStraight(zone, start, goal, pathing.BlockingDoorAvoidanceFilters, nodes);
            }

            // A target standing just off the mesh (e.g. against a wall): retry with it nudged onto the mesh nearby.
            if (result.Status is not (PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound)
                && pathing.TrySnapToMesh(zone, ref goal, 64))
                result = pathing.GetPathStraight(zone, start, goal, pathing.BlockingDoorAvoidanceFilters, nodes);

            // BufferTooSmall leaves the buffer unfilled, so it is a failure here, not a usable path.
            info = new PathInfo(result.Status, result.NodeCount, start, rawGoal, goal, null);
            if (result.Status is not (PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound))
                return null;

            int count = Math.Min(result.NodeCount, nodes.Length);
            List<Vector3> path = new(Math.Max(0, count - 1));
            for (int i = 1; i < count; i++) // Node 0 is the start.
                path.Add(nodes[i].Position);
            links = FindLinks(nodes, count);
            if (path.Count > 0)
                info = info with { Next = path[0] };
            return path;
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

        private void StopMoving(string reason = "brain halted movement")
        {
            if (!_moving)
                return;

            _lastMovementStop = reason;
            _moving = false;
            SuspendWallPassage();
            ClearPath();
            _bot.CurrentSpeed = 0;
            if (_bot.CurrentRegion?.GetZone(_bot.X, _bot.Y) != null)
                _bot.OnPositionUpdateFromPacket(_bot.movementComponent.PacketPosition);
        }

        private void ClearPath()
        {
            _portalPassage = null;
            _pathGeneration++;
            _path.Clear();
            _links.Clear();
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

        private List<GameLiving> _groupThisThink;
        private readonly List<GameLiving> _groupList = new();
        private readonly List<GameLiving> _buffMembers = new();

        /// <summary>
        /// The bot's group, read once per think into the bot's own list. Group.GetMembersInTheGroup hands
        /// out a list pooled for the current tick only (and was costly at this scale); autonomous bots
        /// read their party instead.
        /// </summary>
        private List<GameLiving> GroupMembers()
        {
            if (_groupThisThink != null)
                return _groupThisThink;
            _groupList.Clear();
            if (Party != null && _bot.Group != null)
            {
                IReadOnlyList<BotPlayer> members = Party.Members;
                for (int i = 0; i < members.Count; i++)
                {
                    BotPlayer member = members[i];
                    if (member.Group == _bot.Group)
                        _groupList.Add(member);
                }
            }
            else if (_bot.Group != null)
                _groupList.AddRange(_bot.Group.GetMembersInTheGroup());
            else
            {
                _groupList.Add(_bot);
                if (Owner != null)
                    _groupList.Add(Owner);
            }
            return _groupThisThink = _groupList;
        }

        /// <summary>Autonomous bots go by whether they are really still fighting; companions keep the game's combat timer.</summary>
        private bool Fighting => Party != null ? BotParty.IsFighting(_bot) : _bot.InCombat;

        private bool AnyGroupMemberInCombat()
        {
            foreach (GameLiving member in GroupMembers())
                if (member.IsAlive && member.InCombat && member.CurrentRegion == _bot.CurrentRegion)
                    return true;
            return false;
        }

        private bool AnyGroupMemberInCombatWithin(int milliseconds)
        {
            foreach (GameLiving member in GroupMembers())
            {
                if (member == _bot || !member.IsAlive || !member.InCombatInLast(milliseconds))
                    continue;
                // The raid can keep fighting long after a distant straggler dies.
                // Only nearby combat delays an objective member's local recovery.
                if (_realmObjective != null && (member.CurrentRegion != _bot.CurrentRegion || !member.IsWithinRadius(_bot, 5000)))
                    continue;
                return true;
            }
            return false;
        }

        #endregion

        #region Autonomous party leader

        /// <summary>Times the bot was stuck in place while walking with nobody to catch up with.</summary>
        internal int StuckCount { get; set; }

        internal bool IsWalking => _moving;

        /// <summary>One step of walking to <paramref name="goal"/> on the navmesh.</summary>
        internal void WalkTo(Vector3 goal, int stopDistance, long elapsed) => MoveTowards(goal, stopDistance, elapsed);

        internal void Halt() => StopMoving();

        /// <summary>A short step in a straight line, e.g. over a zone border where neither navmesh reaches.</summary>
        private BotMovementSafety.PortalPassage? _portalPassage;
        private BotMovementSafety.PortalPassage? _suspendedWallPassage;

        private void SuspendWallPassage()
        {
            if (_portalPassage is BotMovementSafety.PortalPassage passage && passage.From == passage.To)
                _suspendedWallPassage = Vector3.DistanceSquared(_bot.movementComponent.PacketPosition, passage.End) > 4 * 4 ? passage : null;
        }

        private bool ResumeWallPassage(long elapsed)
        {
            if (_portalPassage != null || _suspendedWallPassage is not BotMovementSafety.PortalPassage passage)
                return false;
            _suspendedWallPassage = null;
            Vector3 position = _bot.movementComponent.PacketPosition;
            if (Vector3.DistanceSquared(position, passage.End) <= 4 * 4
                || !BotMovementSafety.TryConstrainPortalStep(_bot.CurrentRegion, PathfindingProvider.Instance, passage, position, position, out _))
                return false;
            _portalPassage = passage;
            WalkStraightTo(passage.End, 0, elapsed);
            return true;
        }

        internal void WalkStraightTo(Vector3 goal, int stopDistance, long elapsed)
        {
            if (_climb != null)
                return;
            if (_portalPassage == null && (BotMovementSafety.TryCreatePortalPassage(_bot.CurrentRegion, PathfindingProvider.Instance,
                _bot.movementComponent.PacketPosition, goal, out BotMovementSafety.PortalPassage passage)
                || BotWallPassages.TryCreate(_bot.CurrentRegion, PathfindingProvider.Instance, _bot.movementComponent.PacketPosition, goal, out passage)))
                _portalPassage = passage;
            _pathGeneration++;
            _path.Clear();
            _links.Clear();
            if (_portalPassage is BotMovementSafety.PortalPassage verified)
                BotMovementSafety.AppendPassagePath(_path, verified, _bot.movementComponent.PacketPosition);
            else
                _path.Add(goal);
            _pathGoal = goal;
            _pathPlottedAt = GameLoop.GameLoopTime;
            MoveTowards(goal, stopDistance, elapsed);
        }

        internal void FaceObject(GameObject target) => Face(target);

        /// <summary>Re-reads the bot's spells on the next think, e.g. after a level up.</summary>
        internal void ForgetSpells() => _spellsCachedAt = null;

        /// <summary>The last error its tick threw, for /autobot info.</summary>
        public string LastError { get; internal set; } = string.Empty;

        /// <summary>The last thing the bot said, for /autobot info.</summary>
        public string LastSaid { get; private set; } = string.Empty;

        internal void Say(string text)
        {
            LastSaid = text;
            Owner?.Out.SendMessage($"{_bot.Name} says to the group, \"{text}\"", PacketHandler.eChatType.CT_Group, PacketHandler.eChatLoc.CL_ChatWindow);
            // Players grouped with an autonomous party read it in group chat, as from any player.
            if (Owner == null && Party != null && _bot.Group is Group group && HasPlayerIn(group))
                group.SendMessageToGroupMembers(_bot, text, PacketHandler.eChatType.CT_Group, PacketHandler.eChatLoc.CL_ChatWindow);
        }

        private static bool HasPlayerIn(Group group)
        {
            foreach (GamePlayer player in group.GetPlayersInTheGroup())
            {
                if (player is not BotPlayer)
                    return true;
            }
            return false;
        }

        #endregion
    }
}
