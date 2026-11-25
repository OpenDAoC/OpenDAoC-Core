using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Database;

namespace DOL.GS.Bots
{
    public enum BotPartyKind
    {
        Solo,
        Duo,
        Group,
        /// <summary>A lone bot that roams, hunts as a soloer and joins a group of its level it comes across.</summary>
        Wanderer,
        /// <summary>A funded solo specialist that remains at its workshop.</summary>
        Crafter
    }

    /// <summary>
    /// A band of autonomous bots (one to eight) playing on their own. The brains fight, heal and
    /// follow; the party decides where the band goes through its <see cref="ActivityPlanner"/>, and
    /// its leader walks there: hunting spots suited to its level, home to train and shop, Time Trials.
    /// </summary>
    public sealed partial class BotParty
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const int PlanIntervalMilliseconds = 1000;
        private const int ArriveRadius = 500;
        private const int TownArriveRadius = 600;
        private const int TownSearchRadius = 6000;
        private const int SprintBeyond = 3000;
        /// <summary>How much further the puller walks for a monster of the party's own con colours.</summary>
        private const float PreferredConBonus = 600;
        private const int GatherRadius = 1500;
        private const int MaxGatherWaitMilliseconds = 10_000;
        // Ready to pull exactly when the planner would not send the party to rest, so they never wait on each other.
        private const int ReadyHealthPercent = ActivityPlanner.RestBelowHealthPercent;
        private const int ReadyManaPercent = ActivityPlanner.RestBelowManaPercent;
        private const int ReleaseAfterMilliseconds = 20_000;
        private const int TrialEmptyMilliseconds = 60_000;
        private static readonly (int Slack, double Scale)[] SpotRankTiers = { (0, 1.0), (0, 0.5), (1, 0.5) };
        private static readonly int[] DetourExtraDistances = { 0, 400, 900 };
        /// <summary>A group does at most one Time Trial in this long.</summary>
        public static readonly TimeSpan TimeBetweenTrials = TimeSpan.FromHours(3);

        /// <summary>Where each realm's bots level: the classic home regions.</summary>
        public static ushort HomeRegion(eRealm realm) => realm switch
        {
            eRealm.Albion => 1,
            eRealm.Midgard => 100,
            eRealm.Hibernia => 200,
            _ => 1
        };

        private BotPlayer[] _members = Array.Empty<BotPlayer>();
        private long _nextPlan;
        private long _nextSpotSearch;
        private long _activitySince;
        private Group _group;

        /// <summary>Where the party's time goes.</summary>
        internal TimeLog Time { get; } = new();

        /// <summary>Adds this tick to <see cref="Time"/> under what the party is doing.</summary>
        internal void AccountTime(long now)
        {
            UpdateQuests(now);
            Time.Add(WhatItIsDoing(now), now);
            long elapsed = _lastAccountAt < 0 ? 0 : Math.Clamp(now - _lastAccountAt, 0, 1000);
            _lastAccountAt = now;
            _huntingExperience.Add(System.Threading.Interlocked.Exchange(ref _pendingHuntingExperience, 0),
                MeasuringHunting ? elapsed : 0, now);
            if (Planner.Activity == BotActivity.Hunting && Spot != null && elapsed > 0)
                BotLearning.CampTime(Spot, Level, elapsed);
            WatchForAdds();
        }

        private long _lastAccountAt = -1;
        private bool _addsNoted;

        /// <summary>More monsters on the party than it meant to take: an incident, once a fight.</summary>
        private void WatchForAdds()
        {
            if (!AnyFighting)
            {
                _addsNoted = false;
                return;
            }
            if (_addsNoted || Planner.Activity != BotActivity.Hunting)
                return;
            List<GameNPC> onUs = Threats();
            int meant = Math.Max(1, PackPullSize);
            if (onUs.Count <= meant + 1)
                return;
            _addsNoted = true;
            BotLearning.Record(IncidentKind.Adds, this, Leader, onUs.FirstOrDefault(npc => !IsPullTarget(npc)) ?? onUs[0],
                $"{onUs.Count} on us, meant {meant}: {string.Join(", ", onUs.Take(6).Select(npc => $"{npc.Name} {npc.Level}"))}; {Context()}");
        }

        /// <summary>The picture at the time of an incident, for the report.</summary>
        internal string Context(BotPlayer about = null)
        {
            List<string> parts = new()
            {
                $"pull: {PullInfo}",
                $"health {string.Join("/", _members.Select(member => member.IsAlive ? member.HealthPercent : 0))}",
            };
            List<BotPlayer> casters = _members.Where(member => member.Role is BotRole.Healer or BotRole.Caster && member.MaxMana > 0).ToList();
            if (casters.Count > 0)
                parts.Add($"power {string.Join("/", casters.Select(member => $"{member.CharacterClass?.Name} {member.ManaPercent}"))}");
            BotPlayer leader = Leader;
            if (leader != null)
            {
                List<GameNPC> about2 = AggressiveNear(leader, 1500);
                if (about2.Count > 0)
                    parts.Add($"aggressive within 1500: {string.Join(", ", about2.Take(5).Select(npc => $"{npc.Name} {npc.Level}"))}");
            }
            if (about != null)
            {
                parts.Add($"{about.Name} tactic: {about.Brain.LastTactic}");
                if (about.Client?.Out is DummyPacketLib packets)
                    parts.Add($"heard: {string.Join(" | ", packets.RecentMessages().TakeLast(3))}");
            }
            parts.Add($"settings: {Policy.Serialize()}");
            return string.Join("; ", parts);
        }

        #region Self-tuning settings

        /// <summary>The settings this party plays by (see <see cref="BotPolicy"/>).</summary>
        internal BotPolicy Policy { get; private set; }

        /// <summary>When the party took up its current settings, and its tallies then, to judge them.</summary>
        internal long PolicySince { get; private set; }
        private int _policyKillsAtStart;
        private int _policyDeathsAtStart;
        private int _deaths;

        internal void AdoptPolicy(BotPolicy policy, long now)
        {
            Policy = policy;
            Row.Policy = policy.Serialize();
            PolicySince = now;
            _policyKillsAtStart = Kills.Total;
            _policyDeathsAtStart = _deaths;
        }

        internal double PolicyKillsPerMinute(long now) => (Kills.Total - _policyKillsAtStart) / Math.Max(1.0, (now - PolicySince) / 60_000.0);
        internal double PolicyDeathsPerMinute(long now) => (_deaths - _policyDeathsAtStart) / Math.Max(1.0, (now - PolicySince) / 60_000.0);

        #endregion

        private string WhatItIsDoing(long now)
        {
            if (Leader is BotPlayer leader && AutoBotObjectives.For(leader) is AutoBotObjective objective)
                return objective.Phase switch
                {
                    BotObjectivePhase.Gathering => "objective gathering",
                    BotObjectivePhase.Attacking => "objective attacking",
                    _ => "objective complete"
                };
            if (_members.All(member => !member.IsAlive))
                return "all dead";
            bool fighting = AnyFighting;
            switch (Planner.Activity)
            {
                case BotActivity.Hunting:
                    if (fighting)
                        return "fighting";
                    if (now < RetreatUntil)
                        return "running away";
                    if (_pullTarget is { IsAlive: true } && now - _pullStartedAt < MaxPullMilliseconds)
                        return "pulling";
                    string info = PullInfo ?? string.Empty;
                    if (info.StartsWith("waiting:"))
                    {
                        if (info.Contains("% power"))
                            return "waiting for power";
                        if (info.Contains("% health"))
                            return "waiting for health";
                        if (info.Contains("too far"))
                            return "waiting to gather";
                        if (info.Contains("sitting"))
                            return "waiting (sitting)";
                        if (info.Contains("dead"))
                            return "waiting for the dead";
                        return "waiting";
                    }
                    if (info.StartsWith("nothing"))
                        return "camp empty";
                    return "between pulls";
                case BotActivity.Resting:
                    return _members.Any(member => !member.IsAlive) ? "resting (someone dead)" : "resting";
                case BotActivity.Questing:
                    return fighting ? "quest combat" : "questing";
                case BotActivity.TravellingToSpot:
                case BotActivity.Wandering:
                    return fighting ? "fighting on the way" : "travelling to camp";
                case BotActivity.ChoosingSpot:
                case BotActivity.Idle:
                    return "choosing a camp";
                case BotActivity.TravellingToTown:
                case BotActivity.InTown:
                    return "town";
                case BotActivity.StartingTrial:
                case BotActivity.InTrial:
                    return "time trial";
                default:
                    return Planner.Activity.ToString();
            }
        }

        /// <summary>Monsters the party killed, for its kills per minute.</summary>
        internal KillRate Kills { get; } = new(GameLoop.GameLoopTime);

        public BotParty(DBAutoBotParty row)
        {
            Row = row;
            Policy = string.IsNullOrEmpty(row.Policy) ? new BotPolicy().Mutated(() => Util.RandomDouble()) : BotPolicy.Parse(row.Policy);
            Row.Policy = Policy.Serialize();
            PolicySince = GameLoop.GameLoopTime;
            _kind = Enum.TryParse(row.Kind, true, out BotPartyKind kind) ? kind : BotPartyKind.Solo;
        }

        private BotPartyKind _kind;

        public DBAutoBotParty Row { get; }
        public string Id => Row.PartyId;
        public BotPartyKind Kind
        {
            get => _kind;
            private set
            {
                _kind = value;
                Row.Kind = value.ToString();
            }
        }

        public bool IsWanderer => Kind == BotPartyKind.Wanderer;
        public bool IsDedicatedCrafter => Kind == BotPartyKind.Crafter;
        public eRealm Realm => (eRealm) Row.Realm;
        public ActivityPlanner Planner { get; } = new();
        public HuntingSpot Spot { get; private set; }
        public WorldPoint Town => new((ushort) Row.TownRegion, new Vector3(Row.TownX, Row.TownY, Row.TownZ), "town");

        /// <summary>Set by /autobot pause: the bots still fight back and heal, but go nowhere.</summary>
        public bool Paused { get; set; }

        /// <summary>Whether groups may start Time Trials on their own.</summary>
        public bool TrialsEnabled { get; set; } = true;

        /// <summary>Members in party order; the first living one leads.</summary>
        public IReadOnlyList<BotPlayer> Members => _members;

        public string Describe()
        {
            if (Leader is BotPlayer leader && AutoBotObjectives.For(leader) is AutoBotObjective objective)
                return $"{Kind} {Id[..6]} lvl {Level}: objective {objective.Name} ({objective.Phase}, {objective.Arrived}/{objective.Participants} at rally)";
            string where = Spot != null && Planner.Activity is BotActivity.TravellingToSpot or BotActivity.Hunting ? $" at {Spot}" : string.Empty;
            string joining = _joinTarget != null ? $" joining {_joinTarget.Leader?.Name}'s {_joinTarget.Kind.ToString().ToLowerInvariant()}" : string.Empty;
            return $"{Kind} {Id[..6]} lvl {Level}: {Planner.Activity} ({Planner.Reason}){where}{joining}{(Paused ? " [paused]" : string.Empty)}";
        }

        internal void AppendDiagnostics(List<string> lines, long now)
        {
            lines.Add($"Activity for {Math.Max(0, now - _activitySince) / 1000.0:0.0}s; leader: {Leader?.Name ?? "none"}; paused: {Paused}");
            if (Planner.Activity == BotActivity.Questing)
                lines.Add($"Quest: {QuestInfo}; no progress for {Math.Max(0, now - _questProgressAt) / 1000.0:0.0}s; combat pause: {AnyFighting}");
            else
                lines.Add($"Pull: {PullInfo}");
            if (Planner.Activity == BotActivity.Questing)
                AppendQuestDiagnostics(lines, now);
            Leader?.Brain.AppendLeaderDiagnostics(lines, now);
            AppendDigDiagnostics(lines);
            if (Paused)
                lines.Add("Party plans are paused by a GM; bots still defend themselves and heal.");
            if (Planner.Activity == BotActivity.Resting || PullInfo?.StartsWith("waiting:", StringComparison.Ordinal) == true)
            {
                foreach (BotPlayer member in _members)
                    lines.Add($"Readiness {member.Name}: alive {member.IsAlive}, health {member.HealthPercent}%, power {(member.MaxMana > 0 ? member.ManaPercent.ToString() + "%" : "unused")}, sitting {member.IsSitting}");
            }
            if (now < RetreatUntil)
                lines.Add($"Retreat from {RetreatFrom?.Name}: {(RetreatUntil - now) / 1000.0:0.0}s remaining");
            if (_routed)
            {
                lines.Add($"Travel: {RouteInfo}, destination region {_travelGoal.Region} {_travelGoal.Position}");
                if (_legs != null && _legIndex < _legs.Count)
                    lines.Add($"Leg {_legIndex + 1}/{_legs.Count}: {_legs[_legIndex].Kind} {_legs[_legIndex].Option}; boarded: {_legBoarded}");
                if (_detour.HasValue)
                    lines.Add($"Detour: {_detour.Value}");
            }
            if (_gatherSince >= 0)
                lines.Add($"Gather wait: {Math.Max(0, now - _gatherSince) / 1000.0:0.0}s / {MaxGatherWaitMilliseconds / 1000}s; radius {GatherRadius}");
            if (Planner.Activity == BotActivity.InTown)
            {
                lines.Add($"Town step {_townStep}/{TownSteps}: NPC {_townNpc?.Name ?? "none"}; best distance {_townBestDistance:0}");
                if (_townNpc != null)
                    lines.Add($"Town NPC region {_townNpc.CurrentRegionID} ({_townNpc.X},{_townNpc.Y},{_townNpc.Z}); approach {Math.Max(0, now - _townApproachAt) / 1000.0:0.0}s; no progress {Math.Max(0, now - _townProgressAt) / 1000.0:0.0}s");
            }
        }

        internal void Add(BotPlayer bot)
        {
            bot.Party = this;
            _members = _members.Append(bot).OrderBy(member => member.AutoBot?.PartySlot ?? 0).ToArray();
        }

        internal void Remove(BotPlayer bot)
        {
            _members = _members.Where(member => member != bot).ToArray();
            if (ReferenceEquals(bot?.Party, this))
                bot.Party = null;
        }

        /// <summary>
        /// Releases the world graph after a party has been despawned. The party row remains available
        /// for persistence/restoration, but the in-memory party must not retain bots, players or NPCs.
        /// </summary>
        internal void ReleaseAfterDespawn()
        {
            _members = Array.Empty<BotPlayer>();
            _group = null;
            _aoePuller = null;
            _joinTarget = null;
            Spot = null;
            _levels.Clear();
            _levels.TrimExcess();
            _restReason = string.Empty;
            _restSpot = null;
            _wipedAt.Clear();
            _wipedAt.TrimExcess();

            _roadside = null;
            _roadsideIgnored.Clear();
            _roadsideIgnored.TrimExcess();
            _nearestCandidates.Clear();
            _nearestCandidates.TrimExcess();
            _threats.Clear();
            _threats.TrimExcess();
            _threatSet.Clear();
            _threatSet.TrimExcess();
            _sideTarget = null;
            _pullTarget = null;
            _pullCandidates.Clear();
            _pullCandidates.TrimExcess();
            PackPullTarget = null;
            PackPullSize = 0;
            _aggressiveAround?.Clear();
            _aggressiveAround?.TrimExcess();
            _aggressiveAround = null;
            _danger = null;
            _ranFrom = null;
            RetreatFrom = null;
            RetreatUntil = 0;
            _routeDanger.Clear();
            _routeDanger.TrimExcess();
            _nearbyAggressive.Clear();
            _nearbyAggressive.TrimExcess();
            _trail.Clear();
            _trail.TrimExcess();
            _zoneCrossings.Clear();
            _townNpc = null;
            _travelProgress.Reset();

            _deferredQuests.Clear();
            _deferredQuests.TrimExcess();
            _questParticipants.Clear();
            _questParticipants.TrimExcess();
            _questTemplate = null;
            _questTarget = null;
            _questInteractionNpc = null;
            _questInteractionMember = null;
            _questCombatGoal = null;
            _questCombatProgress = null;
            _consideredQuestIds.Clear();
            _consideredQuestIds.TrimExcess();
            _estimatedAlternativeGroups.Clear();
            _estimatedAlternativeGroups.TrimExcess();
            ReleaseEconomyAfterDespawn();

            lock (_playerAggressionLock)
            {
                _playerAggressors?.Clear();
                _playerAggressors = null;
                _playerRetaliationTarget = null;
            }
        }

        public int Level => MemberLevel(_members);

        private static int MemberLevel(BotPlayer[] members)
        {
            if (members.Length == 0) return 0;
            double sum = 0;
            foreach (BotPlayer member in members) sum += member.Level;
            return (int) Math.Round(sum / members.Length);
        }

        public bool InWorld => _members.Any(member => member.ObjectState == GameObject.eObjectState.Active);

        /// <summary>The member who leads: the first one alive and in the world.</summary>
        public BotPlayer Leader
        {
            get
            {
                // While hunting, a member with an area nuke pulls (the leader pulls): it can bring a few at
                // once for the group's area damage to finish together.
                if (Planner.Activity == BotActivity.Hunting && AoePuller() is BotPlayer aoe && !aoe.Brain.ReturningFromFrontierRespawn)
                    return aoe;
                // A returning former leader must not pull surviving members back to its keep.
                foreach (BotPlayer member in _members)
                    if (member.IsAlive && member.ObjectState == GameObject.eObjectState.Active && !member.Brain.ReturningFromFrontierRespawn)
                        return member;
                foreach (BotPlayer member in _members)
                    if (member.IsAlive && member.ObjectState == GameObject.eObjectState.Active)
                        return member;
                return _members.Length > 0 ? _members[0] : null;
            }
        }

        #region Pack pulls

        private BotPlayer _aoePuller;
        private long _aoePullerCheckedAt = -1;
        private long _lastDeathAt = long.MinValue / 2;
        private const int AoePullerCheckMilliseconds = 5000;
        /// <summary>After a death, single pulls again for a while.</summary>
        private const int PackCooldownAfterDeathMilliseconds = 10 * 60_000;
        private const int MaxPackSize = 4;
        private const int PackHealthPercent = 85;
        private const int PackManaPercent = 70;
        /// <summary>How much further the puller walks for each extra monster a pack brings.</summary>
        private const float PackBonusPerMonster = 450;

        internal void NoteDeath(BotPlayer bot, GameObject killer)
        {
            _lastDeathAt = GameLoop.GameLoopTime;
            _deaths++;
            GameNPC mob = killer as GameNPC;
            // A pet's kill is its master's.
            if (mob?.Brain is DOL.AI.Brain.IControlledBrain pet && pet.Owner is GameNPC master)
                mob = master;
            if (mob != null)
                BotLearning.MobKilledABot(mob.Name, Level, _members.Length);
            if (Planner.Activity == BotActivity.Hunting && Spot != null)
                BotLearning.CampDeath(Spot, Level);
            BotLearning.Record(IncidentKind.Death, this, bot, mob, Context(bot));
        }

        /// <summary>A monster the party killed: the camp and the kind of monster both remember it.</summary>
        internal void OnKill(GameNPC npc)
        {
            BotLearning.MobKilled(npc.Name, Level, _members.Length);
            if (Planner.Activity == BotActivity.Hunting && Spot != null)
                BotLearning.CampKill(Spot, Level);
        }

        /// <summary>
        /// The member that pulls packs: one with an area nuke (a caster before a hybrid), in a group of
        /// three or more that can take a pack at all. Null for single pulls by the first member.
        /// </summary>
        private BotPlayer AoePuller()
        {
            long now = GameLoop.GameLoopTime;
            if (now < _aoePullerCheckedAt || now - _aoePullerCheckedAt >= AoePullerCheckMilliseconds)
            {
                _aoePullerCheckedAt = now;
                _aoePuller = null;
                if (PackCapacity() >= 2)
                {
                    int bestRole = int.MaxValue;
                    int bestRadius = -1;
                    foreach (BotPlayer member in _members)
                    {
                        if (!member.IsAlive || member.ObjectState != GameObject.eObjectState.Active || member.Brain.AoeRadius <= 0)
                            continue;

                        int role = member.Role == BotRole.Caster ? 0 : 1;
                        int radius = member.Brain.AoeRadius;
                        // Keep the first member when both keys are equal, just like stable OrderBy.
                        if (_aoePuller == null || role < bestRole || role == bestRole && radius > bestRadius)
                        {
                            _aoePuller = member;
                            bestRole = role;
                            bestRadius = radius;
                        }
                    }
                }
            }
            return _aoePuller is { IsAlive: true, ObjectState: GameObject.eObjectState.Active } ? _aoePuller : null;
        }

        /// <summary>
        /// How many monsters at once the party can take: one, plus one for each member with area damage,
        /// up to four. Only groups of three or more with a healer, and never soon after someone died.
        /// </summary>
        internal int PackCapacity()
        {
            if (_members.Length < 3 || GameLoop.GameLoopTime - _lastDeathAt < PackCooldownAfterDeathMilliseconds)
                return 1;
            if (!_members.Any(member => member.IsAlive && member.Role == BotRole.Healer))
                return 1;
            int aoe = _members.Count(member => member.IsAlive && member.Brain.HasAoe);
            return Math.Min(Math.Min(MaxPackSize, Policy.MaxPack), 1 + aoe);
        }

        /// <summary>Everyone fresh enough to take a pack: health and the casters' and healers' power well up.</summary>
        private bool FreshForPack() => _members.All(member => member.IsAlive && member.HealthPercent >= PackHealthPercent
            && (member.Role is not (BotRole.Caster or BotRole.Healer) || member.MaxMana == 0 || member.ManaPercent >= PackManaPercent));

        /// <summary>The pull being opened on a pack, and how many it brings: the puller opens with its area nuke.</summary>
        internal GameLiving PackPullTarget { get; private set; }
        internal int PackPullSize { get; private set; }

        /// <summary>
        /// The number of monsters a pull on <paramref name="npc"/> brings: those within the area nuke's reach
        /// and the aggressive ones close by. Zero when one of them is no fit for a pack (red, named, too strong).
        /// </summary>
        private int PackSize(GameNPC npc, int aoeRadius)
        {
            if (!FitsAPack(npc))
                return 0;

            int size = 1;
            foreach (GameNPC other in npc.GetNPCsInRadius((ushort) Math.Max(aoeRadius, HuntingSpots.PackRadius)))
            {
                if (other == npc || !other.IsAlive || other.Realm != eRealm.None || (other.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0
                    || other is GameTrainer or GameMerchant or GameTeleporter or GameTrainingDummy)
                    continue;
                bool inBlast = other.IsWithinRadius(npc, aoeRadius);
                bool joins = other.IsWithinRadius(npc, HuntingSpots.PackRadius) && AggroRangeOf(other) > 0;
                if (inBlast || joins)
                {
                    if (!FitsAPack(other))
                        return 0;
                    size++;
                }
            }
            return size;
        }

        /// <summary>Careful: only blues to oranges go in a pack, never anything named or too strong.</summary>
        private bool FitsAPack(GameNPC npc)
        {
            int con = HuntingSpots.ConOf(Level, npc.Level);
            return !npc.IsNamed && con >= HuntingSpots.Blue && con <= (HuntingSpots.BlueYellowOnly(Level) ? HuntingSpots.Yellow : HuntingSpots.Orange) && !IsTooStrong(npc)
                && !(npc.InCombat && !IsFightingUs(npc));
        }

        #endregion

        /// <summary>Who <paramref name="bot"/> keeps close to: the leader, or itself when it leads.</summary>
        public GamePlayer AnchorFor(BotPlayer bot) => Leader ?? bot;

        #region World entry

        /// <summary>Called once a member is in the world; puts the band in one group when all are.</summary>
        internal void OnMemberEntered(BotPlayer bot)
        {
            // New bodies and corrected restore positions are saved straight away.
            if (bot.NeedsFirstSave)
                AutoBotManager.SaveCharacter(bot);

            bot.TempProperties.SetProperty(GamePlayer.SUPPRESS_NEWS_PROPERTY, true);
            FormGroup();
        }

        /// <summary>Puts the band in one group once every member is in the world.</summary>
        private void FormGroup()
        {
            if (_members.Length < 2 || _members.Any(member => member.ObjectState != GameObject.eObjectState.Active))
                return;

            BotPlayer leader = _members[0];
            if (leader.Group == null)
            {
                _group = new Group(leader);
                GroupMgr.AddGroup(_group);
                _group.AddMember(leader);
                // Autonomous bots take coin, not items.
                _group.AutosplitLoot = false;
            }
            else
                _group = leader.Group;

            foreach (BotPlayer member in _members)
            {
                if (member.Group == null)
                    _group.AddMember(member);
            }
        }

        #endregion

        #region Wanderers

        /// <summary>A wanderer joins a party within this many levels of its own.</summary>
        public const int JoinLevelRange = 3;
        /// <summary>A wanderer in a party leaves once this many levels from the rest of it.</summary>
        public const int LeaveLevelRange = 5;
        /// <summary>How far around it a wanderer looks for a party to join.</summary>
        public const int JoinSearchRadius = 3000;
        /// <summary>Close enough to a party's leader to join it.</summary>
        public const int JoinRadius = 400;
        private const int JoinSearchMilliseconds = 5000;
        private const int RoamMinDistance = 2500;
        private const int RoamMaxDistance = 6000;

        private BotParty _joinTarget;
        private long _nextJoinSearch;
        private WorldPoint? _roamPoint;
        private bool _arrivedAtRoamPoint;

        /// <summary>The party this wanderer is walking over to join, if any.</summary>
        public BotParty JoinTarget => _joinTarget;

        /// <summary>
        /// May a wanderer of <paramref name="level"/> join a party of <paramref name="memberLevels"/>: it
        /// has room, it is within <see cref="JoinLevelRange"/> levels of the party, and the party cons
        /// blue to orange to it (con colours climb steeply at low levels, where three levels up is
        /// already purple: the monsters such a party hunts would be too strong for it). Pure.
        /// </summary>
        public static bool CanJoin(int level, IReadOnlyList<int> memberLevels, int maxSize)
        {
            if (memberLevels.Count == 0 || memberLevels.Count >= maxSize)
                return false;
            int partyLevel = AverageLevel(memberLevels);
            int con = HuntingSpots.ConOf(level, partyLevel);
            return Math.Abs(level - partyLevel) <= JoinLevelRange && con >= HuntingSpots.Blue && con <= HuntingSpots.Orange;
        }

        /// <summary>A wanderer of <paramref name="level"/> has drifted too far from the rest of its party. Pure.</summary>
        public static bool ShouldLeave(int level, IReadOnlyList<int> otherLevels)
        {
            return otherLevels.Count > 0 && Math.Abs(level - AverageLevel(otherLevels)) > LeaveLevelRange;
        }

        private static int AverageLevel(IReadOnlyList<int> levels)
        {
            double sum = 0;
            foreach (int level in levels)
                sum += level;
            return (int) Math.Round(sum / levels.Count);
        }

        /// <summary>Takes a wanderer in, last in party order, and into the group. On the game loop.</summary>
        internal void Join(BotPlayer bot)
        {
            int slot = 0;
            foreach (BotPlayer member in _members)
                slot = Math.Max(slot, (member.AutoBot?.PartySlot ?? 0) + 1);
            if (bot.AutoBot != null)
                bot.AutoBot.PartySlot = slot;
            bot.Group?.RemoveMember(bot);
            Add(bot);
            if (!IsWanderer)
                Kind = BotComposition.KindFor(_members.Length);
            _members[0].Brain.Say($"Welcome, {bot.Name}!");
            FormGroup();
        }

        /// <summary>Lets a wanderer go off on its own again. On the game loop.</summary>
        internal void Leave(BotPlayer bot)
        {
            Remove(bot);
            bot.Group?.RemoveMember(bot);
            if (!IsWanderer)
                Kind = BotComposition.KindFor(_members.Length);
            bot.Brain.Say("I'm off on my own again. Good hunting!");
        }

        /// <summary>
        /// A lone wanderer looks for a party nearby to join (now and then) and walks over to it; once at
        /// its leader it asks the manager to move it in. True while walking over.
        /// </summary>
        private bool SeekGroup(BotBrain brain, BotPlayer leader, long elapsed, long now)
        {
            if (_joinTarget != null && !IsJoinable(_joinTarget, leader, JoinSearchRadius * 2))
                _joinTarget = null;

            if (_joinTarget == null)
            {
                if (now < _nextJoinSearch)
                    return false;
                _nextJoinSearch = now + JoinSearchMilliseconds;
                _joinTarget = FindPartyToJoin(leader);
                if (_joinTarget == null)
                    return false;
                leader.Brain.Say($"Room for one more, {_joinTarget.Leader.Name}?");
                _travelProgress.Reset();
            }

            BotPlayer theirs = _joinTarget.Leader;
            if (leader.IsWithinRadius(theirs, JoinRadius))
            {
                brain.Halt();
                AutoBotManager.RequestJoin(this, _joinTarget);
                return true;
            }
            return Walk(brain, leader, new Vector3(theirs.X, theirs.Y, theirs.Z), JoinRadius / 2, elapsed, now);
        }

        /// <summary>The nearest party around that would take this wanderer in.</summary>
        private BotParty FindPartyToJoin(BotPlayer leader)
        {
            BotParty best = null;
            float bestDistance = float.MaxValue;
            foreach (BotParty other in AutoBotManager.LiveParties)
            {
                if (!IsJoinable(other, leader, JoinSearchRadius))
                    continue;
                float distance = leader.GetDistanceTo(other.Leader);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = other;
                }
            }
            return best;
        }

        private readonly List<int> _levels = new();

        private bool IsJoinable(BotParty other, BotPlayer leader, int radius)
        {
            if (other == this || other.Kind is not (BotPartyKind.Duo or BotPartyKind.Group) || other.Realm != Realm)
                return false;
            if (other.Planner.Activity is BotActivity.StartingTrial or BotActivity.InTrial or BotActivity.Dead)
                return false;
            BotPlayer theirs = other.Leader;
            if (theirs == null || !theirs.IsAlive || theirs.ObjectState != GameObject.eObjectState.Active
                || theirs.CurrentRegion != leader.CurrentRegion || !leader.IsWithinRadius(theirs, radius))
                return false;

            _levels.Clear();
            foreach (BotPlayer member in other.Members)
                _levels.Add(member.Level);
            return CanJoin(leader.Level, _levels, AutoBotManager.MaxPartySize);
        }

        /// <summary>Wanderers in this party that have drifted out of its levels go off alone again.</summary>
        private void LetDriftersGo()
        {
            if (_members.Length < 2 || AnyFighting)
                return;
            foreach (BotPlayer member in _members)
            {
                if (member.AutoBot is not { Wanderer: true })
                    continue;
                _levels.Clear();
                foreach (BotPlayer other in _members)
                {
                    if (other != member)
                        _levels.Add(other.Level);
                }
                if (ShouldLeave(member.Level, _levels))
                    AutoBotManager.RequestLeave(this, member);
            }
        }

        /// <summary>
        /// Somewhere new for a wanderer to head: a point a few thousand away in the realm's home region,
        /// on the navmesh and clear of monsters too strong for it. Home first when it is elsewhere.
        /// </summary>
        private WorldPoint? ChooseRoamPoint(BotPlayer leader)
        {
            ushort home = HomeRegion(Realm);
            Region region = leader.CurrentRegion;
            if (leader.CurrentRegionID != home || region == null || region.IsInstance)
                return Town.Region == home ? Town : null;

            Vector2 from = new(leader.X, leader.Y);
            List<GameNPC> around = new();
            for (int attempt = 0; attempt < 12; attempt++)
            {
                double angle = Util.RandomDouble() * 2 * Math.PI;
                float distance = Util.Random(RoamMinDistance, RoamMaxDistance);
                Vector2 point = from + new Vector2((float) Math.Cos(angle), (float) Math.Sin(angle)) * distance;
                if (SnapToMesh(leader, new Vector3(point.X, point.Y, leader.Z)) is not Vector3 spot)
                    continue;

                around.Clear();
                region.GetInRadius(new Point3D((int) spot.X, (int) spot.Y, (int) spot.Z), eGameObjectType.NPC, (ushort) (ArriveRadius + DetourMargin + 1000), around);
                bool safe = true;
                foreach (GameNPC npc in around)
                {
                    if (npc.IsAlive && npc.Realm == eRealm.None && AggroRangeOf(npc) > 0 && IsTooStrong(npc)
                        && Vector2.Distance(new(npc.X, npc.Y), new(spot.X, spot.Y)) < AggroRangeOf(npc) + ArriveRadius + DangerMargin)
                    {
                        safe = false;
                        break;
                    }
                }
                if (safe)
                    return new WorldPoint(region.ID, spot, "somewhere new");
            }
            return null;
        }

        #endregion

        #region Planning

        /// <summary>The leader's turn: plan, then carry out the plan. True when the leader moved or acted.</summary>
        internal bool ThinkLeader(BotBrain brain, long elapsed)
        {
            BotPlayer leader = Leader;
            long now = GameLoop.GameLoopTime;

            if (IsDedicatedCrafter) return ThinkDedicatedCrafter(brain, elapsed, now);

            if (now >= _nextPlan)
            {
                long planStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
                _nextPlan = now + PlanIntervalMilliseconds;
                UpdateEconomy(now);
                UpdateQuests(now);
                BotActivity before = Planner.Activity;
                Planner.Update(Snapshot(leader, now));
                if (Planner.Changed)
                    OnActivityChanged(before, now);
                LetDriftersGo();
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Plan", planStarted);
            }

            if (Paused)
                return false;

            if (leader.Economy.WaitingForEnhancement)
            {
                brain.Halt();
                return true;
            }

            // A lone wanderer drops what it is doing to go and join a party it has found.
            if (IsWanderer && _members.Length == 1 && Planner.Activity is not (BotActivity.Dead or BotActivity.Resting)
                && SeekGroup(brain, leader, elapsed, now))
                return true;

            if (Planner.Activity is BotActivity.Hunting or BotActivity.Resting or BotActivity.InTrial or BotActivity.Questing)
                TryLoot(leader, now);

            switch (Planner.Activity)
            {
                case BotActivity.Questing:
                    return DoQuest(brain, leader, elapsed, now);
                case BotActivity.Resting when WatchRestThenGo(brain, leader, elapsed, now):
                    return true;

                case BotActivity.ChoosingSpot:
                    if (Spot == null && now >= _nextSpotSearch)
                    {
                        _nextSpotSearch = now + 5_000;
                        long chooseStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
                        try { ChooseSpot(leader); }
                        finally { ECS.Debug.Diagnostics.EndPerfCounter("Bots.ChooseSpot", chooseStarted); }
                        if (LeaveSpentDungeon(leader))
                            return true;
                    }
                    return false;

                case BotActivity.TravellingToSpot when UnderAttack(leader):
                case BotActivity.TravellingToTown when UnderAttack(leader):
                case BotActivity.Wandering when UnderAttack(leader):
                    // Something came for the party on the way: stand and deal with it, then carry on.
                    brain.Halt();
                    return true;

                case BotActivity.TravellingToSpot:
                    return Spot != null && Travel(brain, leader, new WorldPoint(Spot.Region, Spot.Center), ArriveRadius, elapsed, ref _arrivedAtSpot);

                case BotActivity.Hunting:
                    // Drift back to the middle of the camp after chasing a pull.
                    if (Spot != null && leader.CurrentRegionID == Spot.Region && !IsFighting(leader)
                        && Vector2.Distance(new(leader.X, leader.Y), new(Spot.Center.X, Spot.Center.Y)) > (_members.Length >= 2 ? 250 : HuntingSpots.CampRadius * 0.6f))
                    {
                        brain.WalkTo(Spot.Center, 200, elapsed);
                        return true;
                    }
                    return false;

                case BotActivity.TravellingToTown:
                    return Travel(brain, leader, TownDestination, TownArriveRadius, elapsed, ref _arrivedInTown);

                case BotActivity.Wandering:
                    if (_roamPoint == null && !_arrivedAtRoamPoint && now >= _nextSpotSearch)
                    {
                        _nextSpotSearch = now + 10_000;
                        _roamPoint = ChooseRoamPoint(leader);
                        if (_roamPoint == null && LeaveDungeon(leader, "Nothing left for us down here; heading out."))
                            return true;
                        // Nowhere to go: look for a camp around here instead.
                        _arrivedAtRoamPoint = _roamPoint == null;
                    }
                    return _roamPoint is WorldPoint roam && Travel(brain, leader, roam, ArriveRadius, elapsed, ref _arrivedAtRoamPoint);

                case BotActivity.InTown:
                    return DoTownErrands(brain, leader, elapsed, now);

                case BotActivity.StartingTrial:
                    StartTrial(leader);
                    return false;

                case BotActivity.InTrial:
                    WatchTrial(leader, now);
                    return false;

                default:
                    return false;
            }
        }

        private PartySnapshot Snapshot(BotPlayer leader, long now)
        {
            PartySnapshot s = new()
            {
                Size = _members.Length,
                Level = Level,
                LevelAtLastTown = Row.LevelAtLastTown,
                LowestHealthPercent = 100,
                LowestManaPercent = 100,
                RestBelowManaPercent = Policy.RestBelowMana,
                RestUntilHealthPercent = Policy.RestUntilHealth,
                RestUntilManaPercent = Policy.RestUntilMana,
                AllDead = _members.All(member => !member.IsAlive),
                AnyDead = _members.Any(member => !member.IsAlive),
                InCombat = AnyFighting,
                HasSpot = Spot != null,
                HasQuest = CanQuest && _questId != 0,
                SpotLevel = Spot?.AverageLevel ?? 0,
                SpotOutlevelled = Spot != null && HuntingSpots.ConOf(Level, Spot.AverageLevel) < HuntingSpots.ConBand(_members.Length, Level).Min - Spot.ConSlack,
                // Fewer than this left to pull and the camp is spent: a few stragglers don't keep a party busy.
                PreyToStay = Math.Max(2, HuntingSpots.MinimumPrey(_members.Length) / 3),
                ArrivedAtSpot = _arrivedAtSpot,
                ArrivedInTown = _arrivedInTown,
                TownErrandsDone = _townStep >= TownSteps && now >= _lingerUntil,
                TownVisitDeferred = now < _townRetryAt,
                EconomyVisitWanted = WantsEconomyVisit(now),
                InTrialRegion = leader?.CurrentRegion is TimeTrialInstance,
                Wanders = IsWanderer,
                ArrivedAtRoamPoint = _arrivedAtRoamPoint,
                MillisecondsInActivity = now - _activitySince
            };

            foreach (BotPlayer member in _members)
            {
                if (!member.IsAlive)
                    continue;
                s.LowestHealthPercent = Math.Min(s.LowestHealthPercent, member.HealthPercent);
                if (member.Role is BotRole.Caster or BotRole.Healer && member.MaxMana > 0)
                    s.LowestManaPercent = Math.Min(s.LowestManaPercent, member.ManaPercent);
            }

            if (Planner.Activity == BotActivity.Hunting && leader != null)
            {
                s.PreyAtSpot = CountPrey(leader);
                s.MillisecondsNothingPullable = _noPullSince < 0 ? 0 : now - _noPullSince;
            }

            if (Planner.Activity is BotActivity.Idle or BotActivity.Hunting)
                s.TrialWanted = WantsTrial();

            return s;
        }

        /// <summary>Switches activity from outside the planner, e.g. /autobot or a release.</summary>
        public void SetActivity(BotActivity activity, string reason)
        {
            BotActivity before = Planner.Activity;
            Planner.Set(activity, reason);
            OnActivityChanged(before, GameLoop.GameLoopTime);
        }

        private string _restReason = string.Empty;

        /// <summary>
        /// Where the party rests when where it stands is dangerous; null to rest where it is. Half of all
        /// deaths came while resting, most to purple monsters wandering into a group sat down beside them.
        /// </summary>
        private WorldPoint? _restSpot;
        private const int RestDangerRadius = 2500;
        private const int RestSpotMaxDistance = 6000;
        private const int RestWatchMilliseconds = 3000;
        /// <summary>Danger this close while resting: get up and move.</summary>
        private const int RestDangerTooClose = 2000;
        private long _nextRestWatch;

        /// <summary>While resting, now and then: danger come close (a patrol, a respawn)? Then move away.</summary>
        private void WatchRest(BotPlayer leader, long now)
        {
            if (now < _nextRestWatch)
                return;
            foreach (BotPlayer member in _members)
            {
                if (!member.IsAlive)
                    return;
            }
            _nextRestWatch = now + RestWatchMilliseconds;
            if (_restSpot is WorldPoint going && Vector2.Distance(new(leader.X, leader.Y), new(going.Position.X, going.Position.Y)) > 150)
                return; // Already on the way somewhere.
            bool dangerNearby = false;
            foreach (GameNPC npc in leader.GetNPCsInRadius(RestDangerTooClose))
            {
                if (!IsDangerFor(npc) || npc.InCombat)
                    continue;
                dangerNearby = true;
                break;
            }
            if (!dangerNearby)
                return;
            WorldPoint? spot = NearestSafeSpot(leader, leader.CurrentRegionID, new Vector3(leader.X, leader.Y, leader.Z));
            if (spot is WorldPoint found && Vector2.Distance(new(leader.X, leader.Y), new(found.Position.X, found.Position.Y)) <= RestSpotMaxDistance)
            {
                _restSpot = found;
                leader.Brain.Say("Something nasty is coming. Move!");
            }
        }

        private WorldPoint? SafeRestSpot(BotPlayer leader)
        {
            bool danger = false;
            foreach (GameNPC npc in leader.GetNPCsInRadius(RestDangerRadius))
            {
                if (!npc.IsAlive || npc.Realm != eRealm.None || npc.InCombat)
                    continue;
                int aggro = AggroRangeOf(npc);
                if (aggro <= 0)
                    continue;
                if (IsDangerFor(npc) || leader.IsWithinRadius(npc, aggro + 300))
                {
                    danger = true;
                    break;
                }
            }
            if (!danger)
                return null;

            Vector3 here = new(leader.X, leader.Y, leader.Z);
            WorldPoint? spot = NearestSafeSpot(leader, leader.CurrentRegionID, here);
            if (spot is WorldPoint found && Vector2.Distance(new(here.X, here.Y), new(found.Position.X, found.Position.Y)) <= RestSpotMaxDistance)
                return found;
            return null;
        }

        private bool WatchRestThenGo(BotBrain brain, BotPlayer leader, long elapsed, long now)
        {
            WatchRest(leader, now);
            return GoToRestSpot(brain, leader, elapsed, now);
        }

        /// <summary>While resting: the leader walks to the safe spot first; true while on the way.</summary>
        private bool GoToRestSpot(BotBrain brain, BotPlayer leader, long elapsed, long now)
        {
            if (_restSpot is not WorldPoint spot || spot.Region != leader.CurrentRegionID)
                return false;
            if (Vector2.Distance(new(leader.X, leader.Y), new(spot.Position.X, spot.Position.Y)) <= 150)
                return false;
            return Walk(brain, leader, spot.Position, 100, elapsed, now);
        }

        /// <summary>Moving to a safe rest spot: the others follow the leader rather than hold camp.</summary>
        internal bool RestingAway => _restSpot != null && Planner.Activity == BotActivity.Resting;
        private const long LongRestMilliseconds = 120_000;

        private void OnActivityChanged(BotActivity before, long now)
        {
            BotPlayer leader = Leader;
            long spent = now - _activitySince;
            _activitySince = now;
            _noPullSince = -1;

            if (before == BotActivity.TravellingToSpot && Planner.Activity == BotActivity.Hunting && Spot != null)
                BotLearning.CampArrival(Spot, Level, spent);
            if (before == BotActivity.Hunting && Spot != null && Planner.Reason == "camp is empty")
            {
                BotLearning.CampEmpty(Spot, Level);
                BotLearning.Record(IncidentKind.CampEmpty, this, leader, null, $"camp {Spot} after {spent / 60_000.0:0.0} min; {Context()}");
            }
            if (Planner.Activity == BotActivity.Resting)
            {
                _restReason = Context();
                _restSpot = leader != null && !_members.Any(member => !member.IsAlive) ? SafeRestSpot(leader) : null;
                if (_restSpot != null)
                    leader.Brain.Say("Not here, too dangerous to sit. Over there.");
            }
            else
                _restSpot = null;
            if (before == BotActivity.InTown)
                EndTownLinger();
            if (before == BotActivity.Resting && spent > LongRestMilliseconds)
                BotLearning.Record(IncidentKind.LongRest, this, leader, null, $"rested {spent / 1000} s; at the start: {_restReason}");
            switch (Planner.Activity)
            {
                case BotActivity.Questing:
                    PullInfo = "questing; see quest status";
                    ResetTravel();
                    break;
                case BotActivity.ChoosingSpot:
                    if (before == BotActivity.TravellingToSpot && Spot != null)
                        _unreachableCamps.Add((Spot.Region, Spot.Center, now));
                    if (before == BotActivity.TravellingToTown)
                    {
                        _townRetryAt = now + TownRetryMilliseconds;
                        ResetTravel();
                    }
                    Spot = null;
                    // Look at once: waiting out the last search's timer cost every camp change seconds.
                    _nextSpotSearch = 0;
                    break;
                case BotActivity.TravellingToSpot:
                    _arrivedAtSpot = false;
                    ResetTravel();
                    leader?.Brain.Say($"Heading out to hunt (level {Spot?.AverageLevel} monsters).");
                    break;
                case BotActivity.Hunting:
                    leader?.Brain.Say("Let's camp here.");
                    break;
                case BotActivity.TravellingToTown:
                    _arrivedInTown = false;
                    _workshopTown = EconomyEnabled && leader != null
                        ? BotWorkshopSites.Choose(leader, _members, Town, now) : null;
                    ResetTravel();
                    leader?.Brain.Say(_workshopTown.HasValue ? "Heading to a workshop with the tools we need." : "Back to town.");
                    break;
                case BotActivity.Wandering:
                    _roamPoint = null;
                    _arrivedAtRoamPoint = false;
                    _nextSpotSearch = 0;
                    ResetTravel();
                    leader?.Brain.Say("Let's see what's over the next hill.");
                    break;
                case BotActivity.InTown:
                    if (before == BotActivity.Resting && Planner.ResumeAfterRest == BotActivity.InTown)
                    {
                        // Rest pauses an errand, including its approach and interaction timers.
                        if (_townNpc != null)
                        {
                            _townApproachAt += spent;
                            _townProgressAt += spent;
                            if (_townStepAt != 0)
                                _townStepAt += spent;
                        }
                    }
                    else
                    {
                        ResetTravel();
                        _townStep = 0;
                        _townNpc = null;
                        _gatherSince = -1;
                    }
                    break;
                case BotActivity.StartingTrial:
                    _trialRequested = false;
                    break;
                case BotActivity.InTrial:
                    _trialEmptySince = -1;
                    break;
                case BotActivity.Idle when before == BotActivity.InTrial:
                    Row.LastTrialAt = DateTime.UtcNow;
                    break;
            }

            AutoBotManager.SaveParty(this);
        }

        #endregion

        #region Hunting

        private void ChooseSpot(BotPlayer leader)
        {
            _choseOwnCamp = false;
            if (leader == null)
                return;

            long now = GameLoop.GameLoopTime;
            for (int i = _unreachableCamps.Count - 1; i >= 0; i--)
                if (now - _unreachableCamps[i].At >= UnreachableCampRetryMilliseconds)
                    _unreachableCamps.RemoveAt(i);

            // One membership/level snapshot for this decision, rather than averaging
            // the party again for every monster, candidate and fallback tier.
            BotPlayer[] members = _members;
            int level = MemberLevel(members);
            int size = members.Length;

            List<HuntingSpot> spots = new();
            HashSet<ushort> regions = new() { HomeRegion(Realm) };
            if (leader.CurrentRegion is { IsInstance: false } && !(leader.CurrentRegion is TimeTrialInstance))
                regions.Add(leader.CurrentRegionID);

            Vector3 here = new(leader.X, leader.Y, leader.Z);
            List<(ushort Region, Vector3 From, List<SpotMob> Mobs)> scans = new();
            long phaseStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            foreach (ushort regionId in regions)
            {
                Region region = WorldMgr.GetRegion(regionId);
                if (region == null)
                    continue;
                // Another region's spots are scored from its town end: far is far either way.
                Vector3 from = regionId == leader.CurrentRegionID ? here : Town.Region == regionId ? Town.Position : here;
                scans.Add((regionId, from, HuntingSpots.Scan(region, leader)));
            }

            // Dungeons whose monsters suit the party, with an entrance in a region it hunts: scored from
            // where the entrance lands, after the walk to the entrance.
            Dictionary<ushort, float> dungeonApproach = new();
            // Getting to another open region at all costs this much walking on top of the camp's distance
            // from its town end: scored from town alone, far-off camps there looked nearer than ones beside
            // the party, and parties crossed zones (by horse) past closer camps.
            const float OtherRegionLeadIn = 30_000;
            float LeadIn(ushort regionId) => regionId == leader.CurrentRegionID || dungeonApproach.ContainsKey(regionId) ? 0 : OtherRegionLeadIn;
            HashSet<ushort> doorRegions = new(regions) { Town.Region };
            foreach (BotDungeons.Candidate dungeon in BotDungeons.Candidates(members, Realm, level, size, doorRegions, new WorldPoint(leader.CurrentRegionID, here), Town))
            {
                if (regions.Contains(dungeon.Landing.Region) || WorldMgr.GetRegion(dungeon.Landing.Region) is not Region region)
                    continue;
                dungeonApproach[dungeon.Landing.Region] = dungeon.Approach;
                scans.Add((dungeon.Landing.Region, dungeon.Landing.Position, HuntingSpots.Scan(region, leader)));
            }
            ECS.Debug.Diagnostics.EndPerfCounter("Bots.Camp.Scan", phaseStarted);

            // A camp of its own first: full-sized in the party's colours, else a smaller one, else a colour
            // either side - but only one within a reasonable walk. With hundreds of parties the near
            // camps are taken and they crossed whole zones (100,000 and more) for a free one: half of
            // all groups' time was travel. Nothing free near: share the best camp near. Nothing near
            // at all: the old way, a free camp anywhere, else the least crowded one.
            phaseStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            List<(ushort, Vector3)> occupied = Occupied();
            ECS.Debug.Diagnostics.EndPerfCounter("Bots.Camp.Occupied", phaseStarted);
            List<List<HuntingSpot>> tiers = new();

            // Danger in the regions scanned (known killers, purple aggressive), to keep camps clear of.
            phaseStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            Dictionary<ushort, CampDangerIndex> danger = new();
            foreach ((ushort regionId, _, List<SpotMob> mobs) in scans)
                danger[regionId] = DangerIn(regionId, mobs, level, size);
            ECS.Debug.Diagnostics.EndPerfCounter("Bots.Camp.Danger", phaseStarted);
            bool Safe(HuntingSpot spot) => !danger.TryGetValue(spot.Region, out CampDangerIndex index) || index.IsSafe(spot.Region, spot.Center);

            bool Near(HuntingSpot spot)
            {
                foreach ((ushort regionId, Vector3 from, _) in scans)
                {
                    if (regionId == spot.Region)
                        return Vector2.Distance(new(from.X, from.Y), new(spot.Center.X, spot.Center.Y))
                            + dungeonApproach.GetValueOrDefault(regionId) + LeadIn(regionId) <= Policy.NearCamp;
                }
                return false;
            }

            // Rank the next fallback only if no earlier tier has a free safe camp
            // nearby. Usually the first tier succeeds; ranking all three up front
            // made a single camp choice exceed the game-loop tick budget.
            foreach ((int slack, double scale) in SpotRankTiers)
            {
                List<HuntingSpot> tier = new();
                phaseStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
                foreach ((ushort regionId, Vector3 from, List<SpotMob> mobs) in scans)
                {
                    List<HuntingSpot> ranked = HuntingSpots.RankShared(regionId, mobs, level, size, from, () => Util.RandomDouble(), slack, scale);
                    if (dungeonApproach.TryGetValue(regionId, out float approach))
                        foreach (HuntingSpot spot in ranked)
                            spot.Score += DungeonCampBonus - approach / HuntingSpots.DistancePerPoint;
                    tier.AddRange(ranked);
                }
                // Exclude failed destinations from every fallback, including the shared-camp tier.
                for (int i = tier.Count - 1; i >= 0; i--)
                    if (CampDeferred(tier[i], now))
                        tier.RemoveAt(i);
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Camp.Rank", phaseStarted);
                phaseStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
                foreach (HuntingSpot spot in tier)
                    spot.Score += BotLearning.CampScoreAdjustment(spot.Region, spot.Center, level) - LeadIn(spot.Region) / HuntingSpots.DistancePerPoint;
                tier.Sort((a, b) => b.Score.CompareTo(a.Score));
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Camp.Adjust", phaseStarted);
                spots.AddRange(tier);
                tiers.Add(tier);
                foreach (HuntingSpot spot in tier)
                {
                    if (Near(spot) && !HuntingSpots.IsTaken(spot, occupied) && Safe(spot))
                    {
                        Spot = spot;
                        _choseOwnCamp = true;
                        return;
                    }
                }
            }

            List<HuntingSpot> near = new();
            foreach (HuntingSpot spot in spots)
                if (Near(spot) && Safe(spot)) near.Add(spot);
            if (near.Count > 0)
            {
                Spot = HuntingSpots.Choose(near, occupied);
                return;
            }

            foreach (List<HuntingSpot> tier in tiers)
            {
                foreach (HuntingSpot spot in tier)
                {
                    if (!HuntingSpots.IsTaken(spot, occupied) && Safe(spot))
                    {
                        Spot = spot;
                        return;
                    }
                }
            }
            // Only with nothing safe anywhere: the old choice.
            List<HuntingSpot> safe = new();
            foreach (HuntingSpot spot in spots)
                if (Safe(spot)) safe.Add(spot);
            Spot = HuntingSpots.Choose(safe.Count > 0 ? safe : spots, occupied);
        }

        /// <summary>
        /// Score a dungeon camp gets over an open-field one: packed monsters, no adds wandering in from
        /// the side, as players go below once they find one that suits them. About 10 good prey.
        /// </summary>
        internal const double DungeonCampBonus = 10;

        /// <summary>How far a party walks for a camp of its own before it shares one nearer (about 100 seconds).</summary>
        private const float NearCampDistance = 25_000;

        internal const long UnreachableCampRetryMilliseconds = 10 * 60_000;
        private readonly List<(ushort Region, Vector3 Center, long At)> _unreachableCamps = new();

        internal bool CampDeferred(HuntingSpot spot, long now)
        {
            foreach (var failed in _unreachableCamps)
                if (failed.Region == spot.Region && now - failed.At < UnreachableCampRetryMilliseconds
                    && Vector2.DistanceSquared(new(failed.Center.X, failed.Center.Y), new(spot.Center.X, spot.Center.Y)) <= HuntingSpots.CampRadius * HuntingSpots.CampRadius)
                    return true;
            return false;
        }

        /// <summary>Where real players are, and the camps other bot parties hold.</summary>
        private readonly List<(ushort Region, Vector3 Center, long At)> _wipedAt = new();
        private const long AvoidWipedCampMilliseconds = 30 * 60_000;

        private List<(ushort Region, Vector3 Position)> Occupied()
        {
            List<(ushort, Vector3)> occupied = new();
            long now = GameLoop.GameLoopTime;
            _wipedAt.RemoveAll(wipe => now - wipe.At > AvoidWipedCampMilliseconds);
            foreach ((ushort region, Vector3 center, _) in _wipedAt)
                occupied.Add((region, center));
            occupied.AddRange(RealPlayerPositions());
            foreach (BotParty other in AutoBotManager.Parties)
            {
                // A camp is taken the moment a party picks it, before it sets off: parties that spawned
                // together choose at almost the same time and used to all pick the same one.
                if (other != this && other.Spot != null && other.Planner.Activity is not (BotActivity.TravellingToTown or BotActivity.InTown or BotActivity.InTrial or BotActivity.StartingTrial or BotActivity.Dead))
                    occupied.Add((other.Spot.Region, other.Spot.Center));
            }
            return occupied;
        }

        private static readonly BotSnapshotCache<int, List<(ushort, Vector3)>> _realPlayerPositions = new(1_000);

        /// <summary>Forgets shared camp danger and real player positions (with <see cref="HuntingSpots.ClearCaches"/>).</summary>
        internal static void ClearCampCaches()
        {
            _campDanger.Clear();
            _realPlayerPositions.Clear();
        }

        /// <summary>
        /// Where the real players are, shared for a second: finding the few among 19,000 online, nearly all
        /// bots, took most of the 2 ms of each camp choice's occupied check. Other parties' camps stay live.
        /// </summary>
        private static List<(ushort, Vector3)> RealPlayerPositions() =>
            _realPlayerPositions.GetOrCreate(0, GameLoop.GameLoopTime, 0, static _ =>
            {
                List<(ushort, Vector3)> found = new();
                foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                {
                    if (player is not Commands.FakePlayer && player.ObjectState == GameObject.eObjectState.Active && player.CurrentRegion != null)
                        found.Add((player.CurrentRegionID, new Vector3(player.X, player.Y, player.Z)));
                }
                return found;
            });

        /// <summary>
        /// While hunting with others, fights happen at camp: the puller brings monsters back and the
        /// rest wait. True for a monster close enough to camp to fight, or whenever there is no camp.
        /// </summary>
        public bool IsAtCamp(GameLiving target)
        {
            if (_members.Length < 2 || Planner.Activity != BotActivity.Hunting || Spot == null || target.CurrentRegionID != Spot.Region)
                return true;
            return Vector2.Distance(new(target.X, target.Y), new(Spot.Center.X, Spot.Center.Y)) <= BringBackRadius;
        }

        private const int BringBackRadius = 700;

        /// <summary>While the party hunts, everyone but the puller waits at camp instead of following it out.</summary>
        public bool HoldsCamp(BotPlayer bot)
        {
            return _members.Length >= 2 && Spot != null && bot != Leader && bot.CurrentRegionID == Spot.Region
                && Planner.Activity is BotActivity.Hunting or BotActivity.Resting && !RestingAway;
        }

        /// <summary>Each member's own place in a ring around the camp, so they don't stand in one heap.</summary>
        public Vector3 CampSlot(BotPlayer bot)
        {
            int index = Math.Max(0, Array.IndexOf(_members, bot));
            double angle = index * 2 * Math.PI / Math.Max(1, _members.Length);
            return Spot.Center + new Vector3((float) (Math.Cos(angle) * 150), (float) (Math.Sin(angle) * 150), 0);
        }

        /// <summary>
        /// A monster the leader pulled and is walking back to camp: the others wait for it there. Anything
        /// attacking someone else, or already at camp, is fought where it is.
        /// </summary>
        public bool IsBeingBroughtBack(GameLiving target)
        {
            if (IsDefensiveThreat(target) || target == null || target != _pullTarget || !target.IsAlive || IsAtCamp(target))
                return false;

            long now = GameLoop.GameLoopTime;
            if (now - _pullStartedAt > MaxPullMilliseconds)
                return false;
            // Once the walk back has had its time (a monster that won't follow, a caster mob standing off),
            // it is fought where it is.
            return _bringBackStartedAt == 0 || now - _bringBackStartedAt < MaxBringBackMilliseconds;
        }

        /// <summary>The puller has its monster's attention away from camp: walk it back to the others.</summary>
        internal bool ShouldBringBack(BotPlayer bot, GameLiving target, out Vector3 camp)
        {
            camp = Spot?.Center ?? default;
            if (IsDefensiveThreat(target) || bot != Leader || target is not GameNPC || target.TargetObject != bot || IsAtCamp(target)
                || Vector2.Distance(new(bot.X, bot.Y), new(camp.X, camp.Y)) <= 200)
                return false;

            if (target != _pullTarget)
                StartPull(target);
            if (_bringBackStartedAt == 0)
                _bringBackStartedAt = GameLoop.GameLoopTime;
            return GameLoop.GameLoopTime - _bringBackStartedAt < MaxBringBackMilliseconds;
        }

        private const int RoadsideRange = 1000;
        private const int RoadsideSearchMilliseconds = 1000;
        private GameNPC _roadside;
        private long _roadsideSince;
        private readonly Dictionary<GameNPC, long> _roadsideIgnored = new();
        private const int RoadsideGiveUpMilliseconds = 30_000;
        private const int RoadsideIgnoreMilliseconds = 120_000;
        private const int MaxRoadsideIgnored = 128;
        private long _nextRoadsideSearch;

        /// <summary>
        /// While travelling, the leader takes on monsters blue or above within 1000 of it, as players kill
        /// what they pass; the others join its fight. Only when the party is fit, and never what's too
        /// strong, in someone else's fight, near real players, or in a pack.
        /// </summary>
        internal GameNPC RoadsideTarget(BotPlayer bot)
        {
            if (IsDedicatedCrafter || bot != Leader || Planner.Activity is not (BotActivity.TravellingToSpot or BotActivity.TravellingToTown or BotActivity.Wandering) || Paused || _joinTarget != null)
                return null;
            if (GameLoop.GameLoopTime < RetreatUntil)
                return null;

            long now = GameLoop.GameLoopTime;
            // Do this before evaluating the current target; otherwise a dead/out-of-range target can
            // prevent expired NPC references from ever being released. Dictionary.Remove cannot be
            // called during enumeration on the .NET runtime used by the server.
            List<GameNPC> expiredIgnored = null;
            foreach (KeyValuePair<GameNPC, long> entry in _roadsideIgnored)
                if (now >= entry.Value)
                    (expiredIgnored ??= GameLoop.GetListForTick<GameNPC>()).Add(entry.Key);

            if (expiredIgnored != null)
                foreach (GameNPC expired in expiredIgnored)
                    _roadsideIgnored.Remove(expired);

            if (_roadside is { IsAlive: true } current && bot.IsWithinRadius(current, RoadsideRange + 500) && !IsTooStrong(current))
            {
                // One it can't get to (up a cliff, no path): no fight within half a minute, leave it be.
                if (now - _roadsideSince < RoadsideGiveUpMilliseconds || IsFightingUs(current))
                    return current;
                if (_roadsideIgnored.Count >= MaxRoadsideIgnored)
                    _roadsideIgnored.Clear();
                _roadsideIgnored[current] = now + RoadsideIgnoreMilliseconds;
            }
            _roadside = null;

            if (now < _nextRoadsideSearch)
                return null;
            _nextRoadsideSearch = now + RoadsideSearchMilliseconds;

            if (!IsReady(bot, out _))
                return null;

            _nearestCandidates.Clear();
            foreach (GameNPC npc in bot.GetNPCsInRadius(RoadsideRange))
            {
                if (!npc.IsAlive || npc.Realm != eRealm.None || npc.IsNamed
                    || HuntingSpots.ConOf(Level, npc.Level) < HuntingSpots.Blue || IsTooStrong(npc)
                    || (HuntingSpots.OnlyBlues(Level, _members.Length) && HuntingSpots.ConOf(Level, npc.Level) != HuntingSpots.Blue)
                    || (HuntingSpots.BlueYellowOnly(Level) && HuntingSpots.ConOf(Level, npc.Level) is not (HuntingSpots.Blue or HuntingSpots.Yellow))
                    || (npc.InCombat && !IsFightingUs(npc))
                    || (_roadsideIgnored.TryGetValue(npc, out long ignoredUntil) && now < ignoredUntil)
                    // The camp it is heading to is hunted once there, not picked off from the road.
                    || (Planner.Activity == BotActivity.TravellingToSpot && Spot != null
                        && Vector2.Distance(new(npc.X, npc.Y), new(Spot.Center.X, Spot.Center.Y)) <= HuntingSpots.CampRadius))
                    continue;

                AddNearestCandidate(npc, bot.GetDistanceTo(npc));
            }

            foreach ((GameNPC npc, float _) in _nearestCandidates)
            {
                if (WhyNotThoroughlyOk(bot, npc) && NeighboursOf(npc) <= HuntingSpots.MaxNeighbours(_members.Length))
                {
                    _roadside = npc;
                    _roadsideSince = now;
                    PullInfo = $"killing {npc.Name} on the way";
                    return npc;
                }
            }
            return null;
        }

        /// <summary>The costly pull checks (players near it, attack rules) without the con band.</summary>
        private bool WhyNotThoroughlyOk(BotPlayer bot, GameNPC npc)
        {
            if ((npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0 || npc is GameTrainer or GameMerchant or GameTeleporter or GameTrainingDummy)
                return false;
            foreach (GamePlayer player in npc.GetPlayersInRadius(800))
            {
                if (player is not Commands.FakePlayer)
                    return false;
            }
            return GameServer.ServerRules.IsAllowedToAttack(bot, npc, true);
        }

        /// <summary>A monster the party can take on is coming for it (ones too strong are run from instead).</summary>
        private bool UnderAttack(BotPlayer leader) => Threats().Count > 0;

        private readonly List<GameNPC> _threats = new();
        private readonly HashSet<GameNPC> _threatSet = new();
        private long _threatsAt = -200;
        private const int ThreatsRadius = 2500;
        private const int ThreatsRefreshMilliseconds = 200;

        internal void InvalidateThreats() => _threatsAt = -ThreatsRefreshMilliseconds;

        internal bool IsDefensiveThreat(GameLiving target)
        {
            if (target is not GameNPC npc) return false;
            Threats();
            return _threatSet.Contains(npc);
        }

        // Each member can be attacked away from the leader. Share one bounded scan and deduplicate adds.
        internal List<GameNPC> Threats()
        {
            long now = GameLoop.GameLoopTime;
            if (now - _threatsAt < ThreatsRefreshMilliseconds) return _threats;
            _threatsAt = now;
            _threats.Clear();
            _threatSet.Clear();
            foreach (BotPlayer member in _members)
            {
                if (!member.IsAlive || member.ObjectState != GameObject.eObjectState.Active) continue;
                foreach (GameLiving attacker in member.attackComponent.AttackerTracker.Attackers)
                {
                    if (attacker is GameNPC npc && npc.IsAlive && npc.ObjectState == GameObject.eObjectState.Active
                        && npc.CurrentRegion == member.CurrentRegion && member.IsWithinRadius(npc, ThreatsRadius)
                        && _threatSet.Add(npc)) _threats.Add(npc);
                }
            }
            // Members mostly stand together: one widened scan per cluster instead of one per member, which
            // walked the same monsters up to eight times, five times a second, for every party.
            foreach (BotPlayer centre in ScanCentres(skipPassive: false))
            {
                foreach (GameNPC npc in centre.GetNPCsInRadius(ThreatsRadius + ScanClusterRadius))
                {
                    if (!npc.IsAlive || !(npc.InCombat || npc.attackComponent.AttackState) || _threatSet.Contains(npc)) continue;
                    bool attacking = npc.TargetObject is BotPlayer { Party: var party } && party == this
                        || npc.TargetObject is GameNPC { Brain: DOL.AI.Brain.IControlledBrain pet }
                            && pet.Owner is BotPlayer { Party: var petParty } && petParty == this;
                    if (attacking && NearActiveMember(npc, ThreatsRadius) && _threatSet.Add(npc)) _threats.Add(npc);
                }
            }
            return _threats;
        }

        // Members this close share one radius scan, widened by this much so it still covers each of them.
        private const int ScanClusterRadius = 500;
        private readonly List<BotPlayer> _scanCentres = new();

        /// <summary>Living members to scan around, leaving out any within <see cref="ScanClusterRadius"/> of one already taken.</summary>
        private List<BotPlayer> ScanCentres(bool skipPassive)
        {
            _scanCentres.Clear();
            foreach (BotPlayer member in _members)
            {
                if (!member.IsAlive || member.ObjectState != GameObject.eObjectState.Active || member.CurrentRegion == null
                    || (skipPassive && member.Stance == BotStance.Passive)) continue;
                bool covered = false;
                foreach (BotPlayer centre in _scanCentres)
                {
                    if (centre.CurrentRegion == member.CurrentRegion && centre.IsWithinRadius(member, ScanClusterRadius))
                    {
                        covered = true;
                        break;
                    }
                }
                if (!covered) _scanCentres.Add(member);
            }
            return _scanCentres;
        }

        /// <summary>The exact per-member radius test that a widened cluster scan still owes each find.</summary>
        private bool NearActiveMember(GameObject obj, int radius)
        {
            foreach (BotPlayer member in _members)
            {
                if (member.IsAlive && member.ObjectState == GameObject.eObjectState.Active
                    && member.CurrentRegion == obj.CurrentRegion && member.IsWithinRadius(obj, radius)) return true;
            }
            return false;
        }

        /// <summary>A monster fighting one of the party or a member's pet, or one a member is attacking.</summary>
        public bool IsFightingUs(GameLiving target)
        {
            bool onUs = target.TargetObject switch
            {
                BotPlayer { Party: var party } => party == this,
                GameNPC { Brain: DOL.AI.Brain.IControlledBrain pet } => pet.Owner is BotPlayer { Party: var owner } && owner == this,
                _ => false
            };
            if (onUs) return true;
            foreach (BotPlayer member in _members)
                if (member.IsAlive && member.TargetObject == target
                    && (member.attackComponent.AttackState || member.IsCasting)) return true;
            return false;
        }

        /// <summary>How far from camp followers go for a monster of their own while the puller is busy.</summary>
        public const int SideTargetRange = 1500;
        private GameNPC _sideTarget;
        private long _nextSideSearch;
        private const int SideSearchIntervalMilliseconds = 1500;

        /// <summary>The monster idle followers are on while the puller is busy, if any.</summary>
        public GameNPC CurrentSideTarget => _sideTarget is { IsAlive: true } ? _sideTarget : null;

        /// <summary>
        /// While the puller is out fetching or fighting, followers at camp don't stand idle: they take a
        /// monster close to camp themselves, all the same one. Healers stay at camp to heal.
        /// </summary>
        internal GameNPC SideTarget(BotPlayer follower)
        {
            if (IsDedicatedCrafter || !HoldsCamp(follower) || follower.Role == BotRole.Healer || !IsReadyToFight(follower))
                return null;

            BotPlayer leader = Leader;
            bool pullerBusy = leader != null && (IsFighting(leader) || (_pullTarget is { IsAlive: true } && GameLoop.GameLoopTime - _pullStartedAt < MaxPullMilliseconds));
            if (!pullerBusy)
                return null;

            if (_sideTarget is { IsAlive: true } current && current != _pullTarget && follower.IsWithinRadius(current, SideTargetRange + 500))
                return current;

            // Searching is costly; while nothing qualifies, look again only now and then.
            long now = GameLoop.GameLoopTime;
            if (now < _nextSideSearch)
                return null;
            _nextSideSearch = now + SideSearchIntervalMilliseconds;

            _sideTarget = null;
            GameNPC best = null;
            Vector2 camp = new(Spot.Center.X, Spot.Center.Y);
            _nearestCandidates.Clear();
            foreach (GameNPC npc in follower.GetNPCsInRadius(SideTargetRange))
            {
                if (npc == _pullTarget || npc == leader.TargetObject
                    || Vector2.Distance(new(npc.X, npc.Y), camp) > SideTargetRange
                    || WhyNotPullable(follower, npc, checkCamp: false, thorough: false) != null)
                    continue;

                AddNearestCandidate(npc, Vector2.Distance(new(npc.X, npc.Y), camp));
            }

            foreach ((GameNPC npc, float _) in _nearestCandidates)
            {
                if (IsPullable(follower, npc, checkCamp: false) && NeighboursOf(npc) <= HuntingSpots.MaxNeighbours(_members.Length))
                {
                    best = npc;
                    break;
                }
            }

            _sideTarget = best;
            return best;
        }

        private bool IsReadyToFight(BotPlayer member)
        {
            return member.IsAlive && member.HealthPercent >= ReadyHealthPercent
                && (member.Role is not (BotRole.Caster or BotRole.Healer) || member.MaxMana == 0 || member.ManaPercent >= Policy.RestBelowMana);
        }

        private GameLiving _pullTarget;
        private readonly List<(GameNPC Npc, float Distance)> _pullCandidates = new();
        // The roadside and side-target searches only inspect their six nearest candidates. Keep their
        // small stable sorted buffer on the party instead of allocating an OrderBy buffer every search.
        private readonly List<(GameNPC Npc, float Distance)> _nearestCandidates = new(6);

        /// <summary>The monster the puller went for (still being brought back, or fought at camp).</summary>
        internal bool IsPullTarget(GameLiving npc) => npc != null && npc == _pullTarget;
        private long _pullStartedAt;
        private long _bringBackStartedAt;
        /// <summary>Walking out to a pull and back: after this it is just a fight.</summary>
        private const int MaxPullMilliseconds = 25_000;
        private const int MaxBringBackMilliseconds = 8_000;

        private void StartPull(GameLiving target)
        {
            _pullTarget = target;
            _pullStartedAt = GameLoop.GameLoopTime;
            _bringBackStartedAt = 0;
        }

        private int CountPrey(BotPlayer leader)
        {
            if (Spot == null || leader.CurrentRegionID != Spot.Region)
                return 0;

            int count = 0;
            foreach (GameNPC npc in leader.GetNPCsInRadius(HuntingSpots.CampRadius + 500))
            {
                if (WhyNotPullable(leader, npc, checkCamp: true, thorough: false) == null)
                    count++;
            }
            return count;
        }

        private bool IsPullable(BotPlayer bot, GameNPC npc, bool checkCamp) => WhyNotPullable(bot, npc, checkCamp) == null;

        /// <summary>Why a monster isn't pulled, or null when it can be.</summary>
        /// <param name="thorough">
        /// Also the costly checks (players near it, its pack, attack rules), which search around the
        /// monster. Cheap checks come first so the costly ones only run for the few nearest candidates.
        /// </param>
        private string WhyNotPullable(BotPlayer bot, GameNPC npc, bool checkCamp = true, bool thorough = true)
        {
            if (!npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active || (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0)
                return "not attackable";
            if (npc.Realm != eRealm.None || npc is GameTrainer or GameMerchant or GameTeleporter or GameTrainingDummy)
                return "not a monster";
            // At a camp taken for want of better, its colours are fair game too.
            if (!HuntingSpots.IsPrey(new SpotMob(Vector3.Zero, npc.Level, false, npc.IsNamed), Level, _members.Length, Spot?.ConSlack ?? 0))
                return $"level {npc.Level} out of band";
            // Leave other people's fights alone, and what real players nearby may be about to pull.
            if (npc.InCombat && !(npc.TargetObject is BotPlayer { Party: var party } && party == this))
                return "in someone else's fight";
            if (checkCamp && Spot != null && Vector2.Distance(new(npc.X, npc.Y), new(Spot.Center.X, Spot.Center.Y)) > HuntingSpots.CampRadius)
                return "outside the camp";
            if (!thorough)
                return null;
            foreach (GamePlayer player in npc.GetPlayersInRadius(800))
            {
                if (player is not Commands.FakePlayer)
                    return $"{player.Name} is near it";
            }
            // Pulling into a pack brings the friends along: leave packs bigger than the party can take.
            if (checkCamp && NeighboursOf(npc) > HuntingSpots.MaxNeighbours(_members.Length))
                return "in a pack";
            return GameServer.ServerRules.IsAllowedToAttack(bot, npc, true) ? null : "not allowed to attack";
        }

        /// <summary>
        /// Still in a fight: attacking something alive, casting a harmful spell, or hit a moment ago. Not
        /// <see cref="GameLiving.InCombat"/>, which stays set for ten seconds after the last blow and
        /// left the party standing idle after every kill.
        /// </summary>
        public static bool IsFighting(GamePlayer member)
        {
            if (!member.IsAlive)
                return false;
            if (member.attackComponent.AttackState && member.TargetObject is GameLiving { IsAlive: true })
                return true;
            // Idle buffs, heals and summons must not freeze the planner or continually reset the
            // quest-stall deadline. Support during a fight is covered by the party's hostile actions.
            return member.castingComponent?.SpellHandler?.Spell.IsHarmful == true
                || GameLoop.GameLoopTime - member.LastAttackedByEnemyTick < FightingAfterHitMilliseconds;
        }

        private const int FightingAfterHitMilliseconds = 1500;

        public bool AnyFighting
        {
            get
            {
                for (int i = 0; i < _members.Length; i++)
                    if (IsFighting(_members[i]))
                        return true;
                return false;
            }
        }

        /// <summary>Aggressive monsters standing close enough to join a fight with <paramref name="npc"/>.</summary>
        private static int NeighboursOf(GameNPC npc)
        {
            int count = 0;
            foreach (GameNPC other in npc.GetNPCsInRadius(HuntingSpots.PackRadius))
            {
                if (other != npc && other.IsAlive && other.Realm == eRealm.None && !other.InCombat
                    && (other.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) == 0
                    && other.Brain is DOL.AI.Brain.StandardMobBrain { AggroLevel: > 0, AggroRange: > 0 })
                    count++;
            }
            return count;
        }

        /// <summary>The leader pulls; everyone else assists it.</summary>
        public bool IsPuller(BotPlayer bot)
        {
            return !IsDedicatedCrafter && !Paused && bot == Leader && _joinTarget == null && Planner.Activity is BotActivity.Hunting or BotActivity.InTrial;
        }

        public bool IsObjective(GameLiving target)
        {
            return Planner.Activity == BotActivity.InTrial && target is GameNPC npc
                && TimeTrialService.Instance.GetLivingObjectives(npc.CurrentRegion).Contains(npc);
        }

        /// <summary>The next monster to pull, once everyone is ready for it; null to wait.</summary>
        /// <summary>Why the puller last did or didn't pull, for /autobot info.</summary>
        public string PullInfo { get; private set; } = "no pull yet";

        /// <summary>The puller may leave the fight for the next pull: see <see cref="CanChainPull"/>.</summary>
        private const int ChainPullBelowHealthPercent = 50;
        /// <summary>A monster still on the puller must be this far gone before it walks off.</summary>
        private const int ChainPullOffPullerBelowHealthPercent = 25;
        private const int ChainPullerHealthPercent = 70;
        private const int ChainPullQuietMilliseconds = 2000;

        /// <summary>
        /// Whether the puller can go for the next monster while the group finishes the last: hunting,
        /// the puller healthy and not being hit, every monster on the group half dead or worse and
        /// someone else fighting it (one still on the puller a quarter or less), and fewer of them
        /// than the group can take at once.
        /// </summary>
        internal bool CanChainPull(BotPlayer puller)
        {
            if (Planner.Activity != BotActivity.Hunting || !AnyFighting || GameLoop.GameLoopTime < RetreatUntil)
                return false;
            if (puller.HealthPercent < ChainPullerHealthPercent || GameLoop.GameLoopTime - puller.LastAttackedByEnemyTick < ChainPullQuietMilliseconds)
                return false;

            List<GameNPC> onUs = Threats();
            if (onUs.Count == 0 || onUs.Count >= Math.Max(2, PackCapacity()))
                return false;
            foreach (GameNPC npc in onUs)
            {
                int limit = npc.TargetObject == puller ? Math.Min(ChainPullOffPullerBelowHealthPercent, Policy.ChainPullHealth) : Policy.ChainPullHealth;
                if (npc.HealthPercent > limit)
                    return false;
                bool held = _members.Any(member => member != puller && member.IsAlive && member.TargetObject == npc
                    && (member.attackComponent.AttackState || member.IsCasting));
                if (!held)
                    return false;
            }
            return true;
        }

        internal GameNPC NextPull(BotPlayer puller, bool chaining = false)
        {
            long pullStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            try
            {
                // The monster being finished off at camp is no longer the pull: look for the next one.
                if (chaining && _pullTarget is GameNPC fought && IsFightingUs(fought) && IsAtCamp(fought))
                    _pullTarget = null;
                return FindNextPull(puller);
            }
            finally
            {
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.NextPull", pullStarted);
            }
        }

        private GameNPC FindNextPull(BotPlayer puller)
        {
            if (GameLoop.GameLoopTime < RetreatUntil)
            {
                PullInfo = $"running from {RetreatFrom?.Name}";
                return null;
            }

            // Once a pull has started, see it through: the puller walking out past the group is not a
            // reason to turn round (it used to, and never reached anything far from camp).
            if (_pullTarget is GameNPC current && current.IsAlive && GameLoop.GameLoopTime - _pullStartedAt < MaxPullMilliseconds
                && Planner.Activity != BotActivity.InTrial && IsPullable(puller, current, checkCamp: true))
            {
                PullInfo = $"pulling {current.Name}";
                return current;
            }

            if (!IsReady(puller, out string waiting))
            {
                PullInfo = $"waiting: {waiting}";
                return null;
            }

            _pullCandidates.Clear();
            bool inTrial = Planner.Activity == BotActivity.InTrial;
            if (inTrial)
            {
                foreach (GameNPC npc in TimeTrialService.Instance.GetLivingObjectives(puller.CurrentRegion))
                {
                    if (npc.IsAlive)
                        AddPullCandidate(puller, npc);
                }
            }
            else
            {
                foreach (GameNPC npc in puller.GetNPCsInRadius(HuntingSpots.CampRadius * 2))
                {
                    if (WhyNotPullable(puller, npc, checkCamp: true, thorough: false) != null)
                        continue;

                    AddPullCandidate(puller, npc);
                    if (_pullCandidates.Count > 12)
                        _pullCandidates.RemoveAt(12);
                }
            }

            // A puller with an area nuke and a party fresh enough brings a small pack, as many as the
            // party's area damage can finish together, and never more.
            int capacity = Planner.Activity == BotActivity.Hunting && puller.Brain.AoeRadius > 0 && FreshForPack() ? PackCapacity() : 1;

            // Nearest by walking distance among the nearest few in a straight line (layered dungeons), with
            // the party's own con colours worth a little extra walk, and a fitting pack more.
            GameNPC best = null;
            int bestPack = 1;
            float bestScore = float.MaxValue;
            float bonusCap = PreferredConBonus + (capacity - 1) * PackBonusPerMonster;
            int acceptedCandidates = 0;
            int candidateCount = _pullCandidates.Count;
            for (int index = 0; index < candidateCount && acceptedCandidates < 8; index++)
            {
                GameNPC npc = _pullCandidates[index].Npc;
                if (!npc.IsAlive || (!inTrial && (!IsPullable(puller, npc, checkCamp: true) || !ClearWayTo(puller, npc, AggressiveAround(puller)))))
                    continue;
                acceptedCandidates++;
                if (puller.GetDistanceTo(npc) - bonusCap >= bestScore)
                    break;
                float walk = BotTrialMode.WalkingDistance(puller, npc);
                bool preferred = HuntingSpots.PreyWeight(HuntingSpots.ConOf(Level, npc.Level), _members.Length, Level) >= 10;
                int pack = 1;
                if (capacity > 1)
                {
                    int packSize = PackSize(npc, puller.Brain.AoeRadius);
                    if (packSize > capacity)
                        continue; // More than the party can take at once.
                    if (packSize > 0)
                        pack = packSize;
                }
                float score = walk - (preferred ? PreferredConBonus : 0) - (pack - 1) * PackBonusPerMonster;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = npc;
                    bestPack = pack;
                }
            }

            PackPullTarget = bestPack > 1 ? best : null;
            PackPullSize = bestPack;
            // Not cleared by fights: pets killing whatever wanders in must not hold the party at a camp it can't pull from.
            if (best != null)
                _noPullSince = -1;
            else if (_noPullSince < 0)
                _noPullSince = GameLoop.GameLoopTime;
            PullInfo = best == null ? DescribeNoPull(puller) : bestPack > 1 ? $"pulling {best.Name} and {bestPack - 1} more (pack of {bestPack}, can take {capacity})" : $"pulling {best.Name}";
            if (best != null && best != _pullTarget)
                StartPull(best);
            return best;
        }

        private void AddPullCandidate(BotPlayer puller, GameNPC npc)
        {
            float distance = puller.GetDistanceTo(npc);
            int index = _pullCandidates.Count;
            while (index > 0 && distance < _pullCandidates[index - 1].Distance)
                index--;
            _pullCandidates.Insert(index, (npc, distance));
        }

        private void AddNearestCandidate(GameNPC npc, float distance)
        {
            int index = _nearestCandidates.Count;
            while (index > 0 && distance < _nearestCandidates[index - 1].Distance)
                index--;

            if (_nearestCandidates.Count < 6)
            {
                _nearestCandidates.Insert(index, (npc, distance));
                return;
            }

            // OrderBy is stable: a later candidate at the same distance does not displace an earlier
            // candidate already in Take(6).
            if (index >= 6)
                return;

            _nearestCandidates.Insert(index, (npc, distance));
            _nearestCandidates.RemoveAt(6);
        }

        private long _noPullSince = -1;

        private string DescribeNoPull(BotPlayer puller)
        {
            int near = 0;
            List<string> reasons = new();
            foreach (GameNPC npc in puller.GetNPCsInRadius(HuntingSpots.CampRadius * 2))
            {
                if (!npc.IsAlive || npc.Realm != eRealm.None)
                    continue;
                near++;
                if (reasons.Count < 3)
                    reasons.Add($"{npc.Name}: {WhyNotPullable(puller, npc)}");
            }
            return near == 0 ? "nothing in reach" : $"nothing pullable ({string.Join("; ", reasons)})";
        }

        /// <summary>At camp while hunting (the puller may be out fetching), else near the puller.</summary>
        private bool IsGathered(BotPlayer member, BotPlayer puller)
        {
            if (Spot != null && Planner.Activity == BotActivity.Hunting && member.CurrentRegionID == Spot.Region)
                return Vector2.Distance(new(member.X, member.Y), new(Spot.Center.X, Spot.Center.Y)) <= 900;
            return member.IsWithinRadius(puller, 900);
        }

        /// <summary>The walk to a pull doesn't cross another aggressive monster's range (it would come too).</summary>
        private List<GameNPC> _aggressiveAround;
        private long _aggressiveAroundAt = -1;

        /// <summary>Aggressive monsters around the puller, scanned once per pull search and shared by every candidate.</summary>
        private List<GameNPC> AggressiveAround(BotPlayer puller)
        {
            long now = GameLoop.GameLoopTime;
            if (_aggressiveAround == null || now != _aggressiveAroundAt)
            {
                _aggressiveAroundAt = now;
                _aggressiveAround ??= new();
                FillAggressiveNear(puller, HuntingSpots.CampRadius * 2 + 800, _aggressiveAround);
                _aggressiveAround.RemoveAll(IsFightingUs);
            }
            return _aggressiveAround;
        }

        private bool ClearWayTo(BotPlayer puller, GameNPC target, List<GameNPC> aggressive)
        {
            Vector2 from = new(puller.X, puller.Y);
            Vector2 to = new(target.X, target.Y);
            // As many hangers-on as the party takes on from a pack; none for a soloer.
            int crossed = aggressive.Count(npc => npc != target && DistanceToSegment(new(npc.X, npc.Y), from, to) < AggroRangeOf(npc));
            return crossed <= HuntingSpots.MaxNeighbours(_members.Length) - 1;
        }

        private bool IsReady(BotPlayer puller, out string waiting)
        {
            foreach (BotPlayer member in _members)
            {
                waiting = member.Name;
                if (!member.IsAlive)
                    waiting += " is dead";
                else if (member != puller && (member.CurrentRegion != puller.CurrentRegion || !IsGathered(member, puller)))
                    waiting += " is too far";
                else if (member.HealthPercent < ReadyHealthPercent)
                    waiting += $" at {member.HealthPercent}% health";
                else if (member.IsSitting)
                    waiting += " is sitting";
                else if (member.Role is BotRole.Healer or BotRole.Caster && member.MaxMana > 0 && member.ManaPercent < Policy.RestBelowMana)
                    waiting += $" at {member.ManaPercent}% power";
                else
                    continue;
                return false;
            }
            waiting = string.Empty;
            return true;
        }

        #endregion

        #region Travel

        private bool _arrivedAtSpot;
        private bool _arrivedInTown;
        private WorldPoint _travelGoal;
        private bool _routed;
        private bool _ported;
        private readonly BotTravelProgress _travelProgress = new();
        internal const long TownRetryMilliseconds = 5 * 60_000;
        private long _townRetryAt;
        private long _gatherSince = -1;

        private void ResetTravel()
        {
            _zoneCrossings.Clear();
            _routed = false;
            _ported = false;
            _gatherSince = -1;
            _travelProgress.Reset();
            _legs = null;
            _legBoarded = false;
        }

        /// <summary>One step of the leader's journey. Sets <paramref name="arrived"/> on arrival.</summary>
        private bool TravelDirect(BotBrain brain, BotPlayer leader, WorldPoint goal, int arriveRadius, long elapsed, ref bool arrived)
        {
            long now = GameLoop.GameLoopTime;
            WorldPoint here = new(leader.CurrentRegionID, new Vector3(leader.X, leader.Y, leader.Z));

            UnlockPassedTeleporters(now);

            if (!_routed || _travelGoal != goal)
            {
                _routed = true;
                _ported = false;
                _travelGoal = goal;
                PlanJourney(leader, here, goal, now);
                _travelProgress.Reset();
            }

            if (_legs == null && here.Region != goal.Region)
            {
                // Nothing the whole party can take leads there: go the way a player recalls home.
                leader.Brain.Say("Recalling.");
                MoveEveryone(goal);
                _routed = false;
                return true;
            }

            if (_legs != null && _legIndex < _legs.Count && _legs[_legIndex].Kind != TravelLegKind.Walk)
                return TakeLeg(brain, leader, here, elapsed, now);

            if (here.Region != goal.Region)
            {
                // Ported somewhere unexpected: plan again from here.
                _routed = false;
                return true;
            }

            if (here.DistanceTo(goal) <= arriveRadius)
            {
                if (leader.IsSprinting)
                    leader.Sprint(false);
                arrived = true;
                brain.Halt();
                return false;
            }

            // Don't run off from members still catching up.
            if (!Gathered(leader, now))
            {
                brain.Halt();
                return true;
            }

            return Walk(brain, leader, goal.Position, arriveRadius / 2, elapsed, now);
        }

        /// <summary>
        /// Walks towards a goal on the navmesh, as monsters do: a path within the current zone, and for a
        /// goal in another zone a path to the border crossing, a step over, then onwards. Never walks
        /// straight through what the navmesh doesn't allow (it used to, off cliffs and the edge of the map).
        /// </summary>
        private bool Walk(BotBrain brain, BotPlayer leader, Vector3 goal, int stopDistance, long elapsed, long now)
        {
            Vector3 here = new(leader.X, leader.Y, leader.Z);
            float remaining = Vector2.Distance(new(here.X, here.Y), new(goal.X, goal.Y));

            // Sprint the long stretches while endurance lasts, as players do; followers match the leader.
            bool sprint = remaining > SprintBeyond && leader.EndurancePercent > (leader.IsSprinting ? 15 : 50);
            if (sprint != leader.IsSprinting)
                leader.Sprint(sprint);

            RecordTrail(leader);

            // Judge actual movement, not shrinking straight-line distance: a valid detour may go sideways.
            // Stuck is not permission to teleport through a wall or onto disconnected mesh: give up the camp.
            if (_travelProgress.Observe(here, now))
            {
                _travelProgress.Reset();
                GameNPC blockedBy = _danger;
                _detour = null;
                _danger = null;
                leader.Brain.Say("Been stuck in place for a minute; finding somewhere else.");
                BotLearning.Record(IncidentKind.Stall, this, leader, blockedBy, $"{remaining:0} from {goal}; path: {leader.Brain.LastPathInfo}; {Context(leader)}");
                brain.Halt();
                _zoneCrossings.Clear();
                // Stuck in a dungeon: its halls rarely have a navmesh to walk out by, so take the exit at once.
                if (LeaveDungeon(leader, "Can't find a way through down here; heading out."))
                    return true;
                if (_legs != null && _legIndex < _legs.Count && !_legBoarded
                    && _legs[_legIndex].Kind != TravelLegKind.Walk)
                    FailLeg(leader, _legs[_legIndex], now, "boarding point out of reach");
                else if (Planner.Activity == BotActivity.TravellingToSpot)
                    SetActivity(BotActivity.ChoosingSpot, "camp out of reach");
                else if (Planner.Activity is BotActivity.TravellingToTown or BotActivity.Wandering)
                    SetActivity(BotActivity.ChoosingSpot, "destination out of reach");
                return true;
            }

            // Never walk into the aggro range of something that would attack: go round it.
            if (TryDetour(brain, leader, goal, elapsed, now))
                return true;

            Zone zone = leader.CurrentZone;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            bool separated = zone != null && zone.IsPointInZone(goal)
                && pathing.TryGetConnectivityComponent(zone, here, out ulong from, out bool fromComplete)
                && pathing.TryGetConnectivityComponent(zone, goal, out ulong to, out bool toComplete)
                && fromComplete && toComplete && from != to;
            if (zone != null && (!zone.IsPointInZone(goal) || separated))
            {
                if (!TryZoneCrossing(zone, here, goal, out Vector3 exit, out Vector3 entry))
                {
                    brain.Halt();
                    return true;
                }
                bool localPassage = zone.IsPointInZone(entry);
                if (Vector3.Distance(here, exit) <= (localPassage ? 4 : 48))
                    brain.WalkStraightTo(entry, localPassage ? 0 : 4, elapsed);
                else
                    brain.WalkTo(exit, localPassage ? 0 : 24, elapsed);
            }
            else
                brain.WalkTo(goal, Math.Min(stopDistance, 100), elapsed);
            return true;
        }

        #region Danger

        private const int DangerScanRadius = 2500;
        /// <summary>The berth the route gives danger, on top of its aggro range.</summary>
        private const int DangerBerth = 250;
        private const int DangerLookAhead = 1200;
        private const int DangerMargin = 250;
        private const int DetourMargin = 450;
        private const int DangerCheckMilliseconds = 500;
        private GameNPC _danger;
        private long _nextDangerCheck;
        private Vector3? _detour;

        /// <summary>A monster the party has no business fighting: above its con band, or a named one at its top.</summary>
        public bool IsTooStrong(GameNPC npc)
        {
            int con = HuntingSpots.ConOf(Level, npc.Level);
            int max = HuntingSpots.ConBand(_members.Length, Level).Max;
            // Con colours climb steeply at low levels (three levels up can already be purple), so a
            // real level gap is needed too, wider the bigger the party.
            int above = npc.Level - Level;
            return (con > max && above >= TooStrongLevels) || (npc.IsNamed && con >= max && above >= TooStrongLevels - 1)
                // Learned: this kind of monster keeps killing bots of this level and party size.
                || BotLearning.IsKnownKiller(npc.Name, Level, _members.Length);
        }

        private int TooStrongLevels => _members.Length switch { 1 => 2, 2 => 3, _ => 4 };
        private int OverpoweringLevels => _members.Length switch { 1 => 3, 2 => 4, _ => 6 };

        /// <summary>
        /// So strong the party should run the moment it is attacked: red or purple alone or in a duo,
        /// purple for a group. Monsters give up the chase after a while.
        /// </summary>
        public bool IsOverpowering(GameNPC npc)
        {
            int con = HuntingSpots.ConOf(Level, npc.Level);
            return con >= HuntingSpots.ConBand(_members.Length, Level).Max + (_members.Length >= 3 ? 1 : 2)
                && npc.Level - Level >= OverpoweringLevels;
        }

        private GameNPC _ranFrom;
        private long _ranFromAt;
        private const int StandAfterRunningMilliseconds = 30_000;

        /// <summary>
        /// Already ran from this one and it is still on us: running didn't work, so fight it rather than
        /// run all over again (monsters as fast as the party never give up).
        /// </summary>
        public bool AlreadyRanFrom(GameNPC npc) => npc == _ranFrom && GameLoop.GameLoopTime - _ranFromAt < StandAfterRunningMilliseconds;

        /// <summary>The party is running from this monster, until <see cref="RetreatUntil"/>.</summary>
        public GameNPC RetreatFrom { get; private set; }
        public long RetreatUntil { get; private set; }

        private long _lastRetreatIncidentAt = long.MinValue / 2;
        private const long RetreatIncidentMilliseconds = 30_000;

        internal void Retreat(GameNPC from, long now, long milliseconds)
        {
            if (RetreatFrom == from && now < RetreatUntil)
                return;
            if (AlreadyRanFrom(from))
                return;
            RetreatFrom = from;
            RetreatUntil = now + milliseconds;
            _ranFrom = from;
            _ranFromAt = now;
            Leader?.Brain.Say($"Run! {from.Name} is too strong!");
            // Running from several at once switches between them: one incident per run, not per switch.
            if (now - _lastRetreatIncidentAt >= RetreatIncidentMilliseconds)
            {
                _lastRetreatIncidentAt = now;
                BotLearning.Record(IncidentKind.Retreat, this, Leader, from, Context());
            }
        }

        /// <summary>
        /// An aggressive monster too strong for the party whose aggro range the next stretch of the walk
        /// would cross: the party steps round it, wide of its range, on the navmesh.
        /// </summary>
        private bool TryDetour(BotBrain brain, BotPlayer leader, Vector3 goal, long elapsed, long now)
        {
            if (now >= _nextDangerCheck)
            {
                _nextDangerCheck = now + DangerCheckMilliseconds;
                GameNPC danger = DangerOnRoute(leader, goal);
                // Finish an existing side step instead of choosing a different side every half second.
                bool keepDetour = danger != null && danger == _danger && _detour.HasValue
                    && Vector2.Distance(new(leader.X, leader.Y), new(_detour.Value.X, _detour.Value.Y)) > 80;
                _danger = danger;
                if (!keepDetour)
                    _detour = danger != null ? DetourAround(leader, danger, goal) : null;
                if (_danger != null && _detour == null)
                    PullInfo = $"no way round {_danger.Name}";
            }

            if (_danger == null || _detour == null || !_danger.IsAlive)
                return false;

            Vector3 detour = _detour.Value;
            if (Vector2.Distance(new(leader.X, leader.Y), new(detour.X, detour.Y)) <= 80)
            {
                // Reached the side step: look again from here.
                _nextDangerCheck = 0;
                return false;
            }

            brain.WalkTo(detour, 60, elapsed);
            PullInfo = $"going round {_danger.Name} (level {_danger.Level})";
            return true;
        }

        /// <summary>
        /// Aggressive monsters around <paramref name="center"/> that would attack the party: anything that
        /// isn't grey to it (greys leave players alone). <paramref name="except"/> is left out, e.g. a pull.
        /// </summary>
        internal List<GameNPC> AggressiveNear(GameObject center, int radius, GameNPC except = null)
        {
            List<GameNPC> mobs = new();
            FillAggressiveNear(center, radius, mobs, except);
            return mobs;
        }

        private void FillAggressiveNear(GameObject center, int radius, List<GameNPC> mobs, GameNPC except = null)
        {
            mobs.Clear();
            foreach (GameNPC npc in center.GetNPCsInRadius(radius))
            {
                if (npc == except || !npc.IsAlive || npc.Realm != eRealm.None || AggroRangeOf(npc) <= 0)
                    continue;
                if (HuntingSpots.ConOf(Level, npc.Level) <= -3)
                    continue;
                mobs.Add(npc);
            }
        }

        internal static int AggroRangeOf(GameNPC npc) =>
            npc.Brain is DOL.AI.Brain.StandardMobBrain { AggroLevel: > 0, AggroRange: > 0 } brain ? brain.AggroRange : 0;

        /// <summary>The nearest of <paramref name="mobs"/> whose aggro range the stretch from a to b crosses.</summary>
        internal static GameNPC Blocking(Vector2 a, Vector2 b, List<GameNPC> mobs, int margin = DangerMargin)
        {
            GameNPC worst = null;
            float closest = float.MaxValue;
            foreach (GameNPC npc in mobs)
            {
                float distance = DistanceToSegment(new(npc.X, npc.Y), a, b);
                if (distance < AggroRangeOf(npc) + margin && distance < closest)
                {
                    closest = distance;
                    worst = npc;
                }
            }
            return worst;
        }

        /// <summary>Clear of every aggro range in <paramref name="mobs"/>.</summary>
        internal static bool IsSafe(Vector2 point, List<GameNPC> mobs, int margin = DangerMargin)
        {
            foreach (GameNPC npc in mobs)
            {
                if (Vector2.Distance(point, new(npc.X, npc.Y)) < AggroRangeOf(npc) + margin)
                    return false;
            }
            return true;
        }

        private GameNPC DangerOnRoute(BotPlayer leader, Vector3 goal)
        {
            Vector2 from = new(leader.X, leader.Y);
            Vector2 to = new(goal.X, goal.Y);
            float length = Vector2.Distance(from, to);
            if (length < 1)
                return null;
            Vector2 end = from + (to - from) / length * Math.Min(length, DangerLookAhead);

            // Ordinary mobs are handled in combat, not by repeatedly diverting the whole route.
            _nearbyAggressive.Clear();
            FillAggressiveNear(leader, DangerScanRadius, _nearbyAggressive);
            for (int index = _nearbyAggressive.Count - 1; index >= 0; index--)
            {
                GameNPC npc = _nearbyAggressive[index];
                if (IsFightingUs(npc) || !IsTooStrong(npc)) _nearbyAggressive.RemoveAt(index);
            }
            _routeDanger.Clear();
            foreach (GameNPC npc in _nearbyAggressive)
                if (IsDangerFor(npc)) _routeDanger.Add(npc);
            return Blocking(from, end, _routeDanger, DangerBerth) ?? Blocking(from, end, _nearbyAggressive);
        }

        private readonly List<GameNPC> _routeDanger = new();
        private List<GameNPC> _nearbyAggressive = new();

        /// <summary>A point beside the monster, clear of every aggro range about, on the side away from the route.</summary>
        private Vector3? DetourAround(BotPlayer leader, GameNPC npc, Vector3 goal)
        {
            Vector2 from = new(leader.X, leader.Y);
            Vector2 to = new(goal.X, goal.Y);
            Vector2 mob = new(npc.X, npc.Y);
            Vector2 direction = to - from;
            direction = direction.LengthSquared() > 0 ? Vector2.Normalize(direction) : new Vector2(1, 0);
            Vector2 side = new(-direction.Y, direction.X);
            // Pass on the side of the route the monster isn't on.
            if (Vector2.Dot(mob - from, side) > 0)
                side = -side;

            int range = AggroRangeOf(npc) + (IsDangerFor(npc) ? DangerBerth : 0);
            foreach (int extra in DetourExtraDistances)
            {
                for (int sideChoice = 0; sideChoice < 2; sideChoice++)
                {
                    Vector2 choice = sideChoice == 0 ? side : -side;
                    Vector2 point = mob + choice * (range + DetourMargin + extra) + direction * 150;
                    if (!IsSafe(point, _nearbyAggressive))
                        continue;
                    if (SnapToMesh(leader, new Vector3(point.X, point.Y, npc.Z)) is Vector3 detour)
                        return detour;
                }
            }
            return null;
        }

        /// <summary>The point on the navmesh near <paramref name="point"/>, or the point itself where there is no navmesh.</summary>
        internal static Vector3? SnapToMesh(GameObject near, Vector3 point, float range = 300)
            => SnapToMesh(near, near.CurrentRegion, point, range);

        internal static Vector3? SnapToMesh(GameObject near, Region region, Vector3 point, float range = 300)
        {
            Vector3? candidate = SnapToMesh(region, point, range);
            if (!candidate.HasValue || near.CurrentRegion != region)
                return candidate;
            Zone zone = region.GetZone((int) candidate.Value.X, (int) candidate.Value.Y);
            if (zone != near.CurrentZone)
                return candidate;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            Vector3 source = near is BotPlayer bot ? bot.movementComponent.PacketPosition : new(near.X, near.Y, near.Z);
            // Safe-spot and detour searches must not put a walking bot on an isolated
            // roof, ledge, or mesh island. Prefer the same ground-link component;
            // an off-mesh jump is not an ordinary walking recovery route.
            if (pathing.TryGetConnectivityComponent(zone, source, out ulong from, out _)
                && pathing.TryGetConnectivityComponent(zone, candidate.Value, out ulong to, out _) && from != to)
                return null;
            return candidate;
        }

        internal static Vector3? SnapToMesh(Region region, Vector3 point, float range = 300)
        {
            Zone zone = region?.GetZone((int) point.X, (int) point.Y);
            // Outside every zone is off the map: never a place to stand.
            if (zone == null)
                return null;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (pathing.IsAvailable && pathing.HasNavmesh(zone) && !pathing.TrySnapToMesh(zone, ref point, range))
                return null;
            // A death/rest/detour candidate can be on terrain outside the client's walls.
            // Such a point must never reintroduce the exterior save repaired at login.
            return ClientZoneBoundaries.TryClassifyPlayablePosition(zone, point, out bool inside) && !inside ? null : point;
        }

        /// <summary>
        /// Where a fallen member should get up: beside a groupmate who isn't fighting, else the nearest
        /// point clear of every aggressive monster around, else town. Getting up where it fell put it
        /// back in the camp that killed it.
        /// </summary>
        internal WorldPoint SafeSpotFor(BotPlayer fallen)
        {
            Vector3 fell = new(fallen.X, fallen.Y, fallen.Z);
            if (BotFrontierRespawn.TryResolve(new WorldPoint(fallen.CurrentRegionID, fell), fallen.Realm, out WorldPoint keep))
                return keep;
            return NearestSafeSpot(fallen, fallen.CurrentRegionID, fell)
                ?? ClearSpotAround(fallen, fallen.CurrentRegionID, fell, HostileNear(fallen.CurrentRegion, fell))
                ?? SafeTownSpot(fallen);
        }

        #region Danger to keep clear of

        /// <summary>How far from danger a party sits down, gets up after dying, or camps.</summary>
        public const int DangerClearRadius = 2500;

        /// <summary>
        /// A monster the party must keep well clear of, not only avoid pulling: one that keeps killing
        /// bots of its level (learned), or an aggressive one too strong for it or purple. The second report
        /// showed most deaths were away from fights - resting, travelling, getting up - to such monsters.
        /// </summary>
        internal bool IsDangerFor(GameNPC npc)
        {
            if (!npc.IsAlive || npc.Realm != eRealm.None || (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0)
                return false;
            if (BotLearning.IsKnownKiller(npc.Name, Level, _members.Length))
                return true;
            return AggroRangeOf(npc) > 0 && (IsTooStrong(npc) || HuntingSpots.ConOf(Level, npc.Level) >= 3);
        }

        /// <summary>For tests and diagnostics.</summary>
        internal bool IsDanger(GameNPC npc) => IsDangerFor(npc);

        private readonly record struct CampDangerKey(ushort Region, List<SpotMob> Mobs, int Level, int Size, object Killers);
        private static readonly BotSnapshotCache<CampDangerKey, CampDangerIndex> _campDanger = new(15_000);

        /// <summary>
        /// Where the danger is among a region's scanned monsters, for a party of this level and size.
        /// Parties of the same level and size choosing a camp from the same scan (the scan is shared for a
        /// while) and the same known killers get the same answer, so it is worked out once: each camp choice
        /// looked at every monster in the region (3 ms on average, up to 25 ms in one tick). The index of
        /// those monsters is shared too, read only: building it for each choice was 5 MB/s of garbage.
        /// </summary>
        private static CampDangerIndex DangerIn(ushort region, List<SpotMob> mobs, int level, int size) =>
            _campDanger.GetOrCreate(new CampDangerKey(region, mobs, level, size, BotLearning.KillersVersion), GameLoop.GameLoopTime,
                (region, mobs, level, size), static request =>
                {
                    CampDangerIndex found = new(DangerClearRadius);
                    foreach (SpotMob mob in request.mobs)
                        if (IsDangerFor(mob, request.level, request.size))
                            found.Add(request.region, mob.Position);
                    return found;
                });

        private static bool IsDangerFor(SpotMob mob, int level, int size) =>
            BotLearning.IsKnownKiller(mob.Name, level, size) || (mob.Aggressive && HuntingSpots.ConOf(level, mob.Level) >= 3);

        /// <summary>The nearest spot clear of monsters (1,000) and of danger (2,500): where to get up or rest.</summary>
        internal WorldPoint? NearestSafeSpot(GameObject on, ushort regionId, Vector3 center) =>
            NearestClearSpot(on, regionId, center, IsDangerFor);

        #endregion

        /// <summary>How far from where it fell a bot may get up, and how clear of monsters that spot must be.</summary>
        public const int ReviveSearchRadius = 20_000;
        public const int ReviveClearRadius = 1_000;

        /// <summary>
        /// The closest spot to <paramref name="center"/>, within 20,000, with no live monster within
        /// 1,000: where a fallen bot gets up. Null when there is none (it then takes the spot furthest
        /// from monsters).
        /// </summary>
        internal static WorldPoint? NearestClearSpot(GameObject on, ushort regionId, Vector3 center, Func<GameNPC, bool> isDanger = null)
        {
            Region region = WorldMgr.GetRegion(regionId);
            if (region == null)
                return null;

            // Every monster that could be near a candidate, bucketed by 1,000 so each check looks at a few.
            List<GameNPC> found = new();
            region.GetInRadius(new Point3D((int) center.X, (int) center.Y, (int) center.Z), eGameObjectType.NPC,
                (ushort) Math.Min((int) ushort.MaxValue, ReviveSearchRadius + DangerClearRadius), found);
            Dictionary<(int, int), List<Vector2>> cells = new();
            // Danger is kept further off than other monsters; there are few of them, so a plain list.
            List<Vector2> danger = new();
            foreach (GameNPC npc in found)
            {
                if (!npc.IsAlive || npc.Realm != eRealm.None || (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0)
                    continue;
                if (isDanger != null && isDanger(npc))
                    danger.Add(new Vector2(npc.X, npc.Y));
                (int, int) key = ((int) Math.Floor(npc.X / (float) ReviveClearRadius), (int) Math.Floor(npc.Y / (float) ReviveClearRadius));
                if (!cells.TryGetValue(key, out List<Vector2> list))
                    cells[key] = list = new List<Vector2>();
                list.Add(new Vector2(npc.X, npc.Y));
            }

            bool Clear(Vector2 point)
            {
                foreach (Vector2 threat in danger)
                {
                    if (Vector2.DistanceSquared(point, threat) < DangerClearRadius * (float) DangerClearRadius)
                        return false;
                }
                int cx = (int) Math.Floor(point.X / ReviveClearRadius);
                int cy = (int) Math.Floor(point.Y / ReviveClearRadius);
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (!cells.TryGetValue((cx + dx, cy + dy), out List<Vector2> list))
                            continue;
                        foreach (Vector2 mob in list)
                        {
                            if (Vector2.DistanceSquared(point, mob) < ReviveClearRadius * (float) ReviveClearRadius)
                                return false;
                        }
                    }
                }
                return true;
            }

            Vector2 at = new(center.X, center.Y);
            const int ringStep = 250;
            for (int radius = 0; radius <= ReviveSearchRadius; radius += ringStep)
            {
                int points = Math.Max(1, (int) (2 * Math.PI * radius / ringStep));
                for (int step = 0; step < points; step++)
                {
                    double angle = step * 2 * Math.PI / points;
                    Vector2 point = at + new Vector2((float) Math.Cos(angle), (float) Math.Sin(angle)) * radius;
                    if (!Clear(point))
                        continue;
                    if (SnapToMesh(on, region, new Vector3(point.X, point.Y, center.Z), 200) is Vector3 spot && Clear(new Vector2(spot.X, spot.Y)))
                        return new WorldPoint(regionId, spot);
                }
            }
            return null;
        }

        /// <summary>
        /// Where a wiped party gets up: its home town (where it was spawned), or the nearest clear spot to
        /// it when monsters stand there; a party spawned out in the field would otherwise get up in the
        /// camp that killed it.
        /// </summary>
        internal WorldPoint SafeTownSpot(BotPlayer member)
        {
            WorldPoint town = Town;
            Region region = WorldMgr.GetRegion(town.Region);
            List<GameNPC> hostile = HostileNear(region, town.Position);
            Vector3? floor = SnapToMesh(region, town.Position);
            if (floor.HasValue && IsClear(new(floor.Value.X, floor.Value.Y), hostile))
                return new WorldPoint(town.Region, floor.Value);
            return ClearSpotAround(member, town.Region, town.Position, hostile)
                ?? (floor.HasValue ? new WorldPoint(town.Region, floor.Value) : town);
        }

        private const int HostileScanRadius = 8000;
        private const int ClearSearchRadius = 6000;
        /// <summary>How far a fallen bot gets up from a monster that doesn't aggro on sight.</summary>
        private const int PassiveClearance = 800;

        /// <summary>Every live monster near a point: aggressive or not, any of them may have done the killing.</summary>
        private static List<GameNPC> HostileNear(Region region, Vector3 point)
        {
            List<GameNPC> found = new();
            if (region == null)
                return found;
            region.GetInRadius(new Point3D((int) point.X, (int) point.Y, (int) point.Z), eGameObjectType.NPC, HostileScanRadius, found);
            found.RemoveAll(npc => !npc.IsAlive || npc.Realm != eRealm.None || (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0
                || npc is GameTrainer or GameMerchant or GameTeleporter or GameTrainingDummy);
            return found;
        }

        /// <summary>Out of every aggro range, and well clear of monsters that only fight back.</summary>
        private static bool IsClear(Vector2 point, List<GameNPC> hostile)
        {
            foreach (GameNPC npc in hostile)
            {
                int clearance = Math.Max(AggroRangeOf(npc) + DangerMargin + 200, PassiveClearance);
                if (Vector2.Distance(point, new(npc.X, npc.Y)) < clearance)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// The nearest clear spot around <paramref name="center"/>; where nothing is fully clear (a forest
        /// thick with monsters), the spot furthest from them. Never null while the navmesh offers a spot:
        /// falling back to "town" put bots spawned in the field back in the camp that killed them.
        /// </summary>
        private static WorldPoint? ClearSpotAround(GameObject on, ushort region, Vector3 center, List<GameNPC> hostile)
        {
            Vector2 at = new(center.X, center.Y);
            Vector3? best = null;
            float bestMargin = float.MinValue;
            for (int radius = 400; radius <= ClearSearchRadius; radius += 400)
            {
                for (int step = 0; step < 16; step++)
                {
                    double angle = step * Math.PI / 8;
                    Vector2 point = at + new Vector2((float) Math.Cos(angle), (float) Math.Sin(angle)) * radius;
                    float margin = ClearMargin(point, hostile);
                    if (margin <= bestMargin && margin < 0)
                        continue;
                    if (SnapToMesh(on, WorldMgr.GetRegion(region), new Vector3(point.X, point.Y, center.Z)) is not Vector3 spot)
                        continue;
                    if (margin >= 0)
                        return new WorldPoint(region, spot);
                    bestMargin = margin;
                    best = spot;
                }
            }
            return best is Vector3 furthest ? new WorldPoint(region, furthest) : null;
        }

        /// <summary>How far a point is outside the closest monster's clearance (negative: inside it).</summary>
        private static float ClearMargin(Vector2 point, List<GameNPC> hostile)
        {
            float margin = float.MaxValue;
            foreach (GameNPC npc in hostile)
            {
                int clearance = Math.Max(AggroRangeOf(npc) + DangerMargin + 200, PassiveClearance);
                margin = Math.Min(margin, Vector2.Distance(point, new(npc.X, npc.Y)) - clearance);
            }
            return margin;
        }

        #region Trail

        private readonly List<Vector3> _trail = new();
        private const int TrailSpacing = 200;
        private const int TrailLength = 40;

        /// <summary>The leader's recent footsteps while travelling, for followers to walk in.</summary>
        private void RecordTrail(BotPlayer leader)
        {
            Vector3 here = new(leader.X, leader.Y, leader.Z);
            if (_trail.Count > 0 && Vector2.Distance(new(here.X, here.Y), new(_trail[^1].X, _trail[^1].Y)) < TrailSpacing)
                return;
            _trail.Add(here);
            if (_trail.Count > TrailLength)
                _trail.RemoveAt(0);
        }

        /// <summary>
        /// The next footstep of the leader's for a follower to walk to: the one after the footstep nearest
        /// it. Following the leader's own way round dangers instead of cutting straight across to it.
        /// Null when there's no trail to follow (not travelling, or already close behind).
        /// </summary>
        internal Vector3? NextFootstep(BotPlayer follower)
        {
            if (_trail.Count < 2 || Planner.Activity is not (BotActivity.TravellingToSpot or BotActivity.TravellingToTown or BotActivity.Wandering))
                return null;

            Vector2 at = new(follower.X, follower.Y);
            int nearest = 0;
            float best = float.MaxValue;
            for (int i = 0; i < _trail.Count; i++)
            {
                float distance = Vector2.Distance(at, new(_trail[i].X, _trail[i].Y));
                if (distance < best)
                {
                    best = distance;
                    nearest = i;
                }
            }
            // Too far from the trail to be following it: let normal following catch up.
            if (best > 800 || nearest >= _trail.Count - 1)
                return null;
            return _trail[nearest + 1];
        }

        #endregion

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = ab.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(point - a, ab) / ab.LengthSquared(), 0, 1) : 0;
            return Vector2.Distance(point, a + ab * t);
        }

        #endregion

        private readonly BotZoneCrossingPlans _zoneCrossings = new();
        internal bool IsZoneRoutePending(Zone zone) => _zoneCrossings.IsPending(zone);

        /// <summary>
        /// The first verified opening on a route through connected zone meshes.
        /// </summary>
        internal bool TryZoneCrossing(Zone zone, Vector3 position, Vector3 goal, out Vector3 exit, out Vector3 entry)
        {
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            bool found = _zoneCrossings.TryGet(zone, position, goal, pathing, GameLoop.GameLoopTime, BotWrites.InBackground, out BotZoneNavigation.Portal portal);
            exit = portal.Exit;
            entry = portal.Entry;
            return found;
        }

        private bool Gathered(BotPlayer leader, long now)
        {
            bool gathered = _members.All(member => !member.IsAlive || member == leader
                || (member.CurrentRegion == leader.CurrentRegion && member.IsWithinRadius(leader, GatherRadius)));
            if (gathered)
            {
                _gatherSince = -1;
                return true;
            }

            if (_gatherSince < 0)
                _gatherSince = now;
            // Stragglers teleport to the leader by themselves once far enough behind; don't wait forever.
            return now - _gatherSince > MaxGatherWaitMilliseconds;
        }

        private void MoveEveryone(WorldPoint point)
        {
            foreach (BotPlayer member in _members)
            {
                if (!member.IsAlive)
                    continue;
                member.attackComponent.StopAttack();
                member.MoveTo(point.Region, (int) point.Position.X, (int) point.Position.Y, (int) point.Position.Z, member.Heading);
            }
        }

        internal static List<WorldPoint> Teleporters(BotPlayer leader)
        {
            List<WorldPoint> teleporters = new();
            Region region = leader.CurrentRegion;
            if (region == null)
                return teleporters;

            foreach (GameObject obj in region.Objects)
            {
                if (obj is GameTeleporter teleporter && teleporter.ObjectState == GameObject.eObjectState.Active
                    && (teleporter.Realm == leader.Realm || teleporter.Realm == eRealm.None))
                    teleporters.Add(new WorldPoint(region.ID, new Vector3(teleporter.X, teleporter.Y, teleporter.Z), teleporter.Name));
            }
            return teleporters;
        }

        private static readonly Dictionary<eRealm, List<WorldPoint>> _destinations = new();

        /// <summary>Where a realm's teleporters send people, limited to the realm's home region.</summary>
        internal static List<WorldPoint> Destinations(eRealm realm)
        {
            lock (_destinations)
            {
                if (_destinations.TryGetValue(realm, out List<WorldPoint> cached))
                    return cached;

                ushort home = HomeRegion(realm);
                List<WorldPoint> list = GameServer.Database.SelectAllObjects<DbTeleport>()
                    .Where(teleport => teleport.Realm == (int) realm && teleport.RegionID == home)
                    .Select(teleport => new WorldPoint((ushort) teleport.RegionID, new Vector3(teleport.X, teleport.Y, teleport.Z), teleport.TeleportID))
                    .ToList();
                _destinations[realm] = list;
                return list;
            }
        }

        #endregion

        #region Town

        private const int TownSteps = 3;
        internal const long TownNoProgressMilliseconds = 30_000;
        internal const long TownApproachTimeoutMilliseconds = 120_000;
        private int _townStep;
        private GameNPC _townNpc;
        private long _townStepAt;
        private long _townApproachAt;
        private long _townProgressAt;
        private float _townBestDistance;
        private long _lingerUntil;

        /// <summary>Errands done, the party is staying on in town a while before it heads out.</summary>
        internal bool Lingering => Planner.Activity == BotActivity.InTown && _townStep >= TownSteps && GameLoop.GameLoopTime < _lingerUntil;

        /// <summary>Players someone in the party greeted lately, so the whole party doesn't wave at once.</summary>
        internal Dictionary<string, long> GreetedPlayers { get; } = new();

        /// <summary>Merchant (new gear if it can be afforded), workshop, then done. Specs rise in the field on level-up, so no trainer stop.</summary>
        private bool DoTownErrands(BotBrain brain, BotPlayer leader, long elapsed, long now)
        {
            // Recover parties already left in the old timeout state by an earlier server build.
            if (new WorldPoint(leader.CurrentRegionID, new Vector3(leader.X, leader.Y, leader.Z))
                .DistanceTo(TownDestination) > TownSearchRadius + WorldMgr.INTERACT_DISTANCE)
            {
                brain.Halt();
                SetActivity(BotActivity.TravellingToTown, "retrying unfinished town journey");
                return true;
            }
            if (_townStep >= TownSteps)
                return false;

            if (_townStep == 0 && _townNpc == null && _townStepAt == 0)
                BindInTown(leader);

            if (_townStep == 0)
                FinishTownStep(leader);

            if (_townStep == 2 && DoWorkshop(brain, elapsed, now))
                return true;

            if (_townStep < 2)
            {
                if (_townNpc == null)
                {
                    _townNpc = FindTownNpc(leader, _townStep == 0 ? typeof(GameTrainer) : typeof(GameMerchant));
                    _townStepAt = 0;
                    _townApproachAt = now;
                    _townProgressAt = now;
                    _townBestDistance = float.MaxValue;
                    if (_townNpc == null)
                    {
                        FinishTownStep(leader);
                        return false;
                    }
                }

                if (!_townNpc.IsAlive || _townNpc.ObjectState != GameObject.eObjectState.Active
                    || _townNpc.CurrentRegion != leader.CurrentRegion)
                {
                    brain.Halt();
                    FinishTownStep(leader);
                    return true;
                }

                if (!leader.IsWithinRadius(_townNpc, WorldMgr.INTERACT_DISTANCE))
                {
                    // Use 3D distance like the interaction check: stopping below an NPC on another
                    // floor must count as stalled even though the walking code has reached its XY.
                    float remaining = Vector3.Distance(new(leader.X, leader.Y, leader.Z), new(_townNpc.X, _townNpc.Y, _townNpc.Z));
                    if (_townBestDistance - remaining >= 50)
                    {
                        _townBestDistance = remaining;
                        _townProgressAt = now;
                    }
                    if (now - _townProgressAt >= TownNoProgressMilliseconds
                        || now - _townApproachAt >= TownApproachTimeoutMilliseconds)
                    {
                        brain.Halt();
                        brain.Say($"Can't reach {_townNpc.Name}; moving on.");
                        FinishTownStep(leader);
                        return true;
                    }
                    if (!Gathered(leader, now))
                    {
                        brain.Halt();
                        return true;
                    }
                    brain.WalkTo(new Vector3(_townNpc.X, _townNpc.Y, _townNpc.Z), 40, elapsed);
                    return true;
                }

                brain.Halt();
                brain.FaceObject(_townNpc);
                if (_townStepAt == 0)
                {
                    _townStepAt = now;
                    leader.Brain.Say(_townStep == 0 ? $"Training with {_townNpc.Name}." : $"Shopping with {_townNpc.Name}.");
                }
                else if (now - _townStepAt > 4000)
                    FinishTownStep(leader);
                return true;
            }

            FinishTownStep(leader);
            return false;
        }

        private void FinishTownStep(BotPlayer leader)
        {
            if (_townStep == 2)
            {
                Row.LevelAtLastTown = Level;
                AutoBotManager.Save(this);
                StartTownLinger(GameLoop.GameLoopTime);
            }
            _townStep++;
            _townNpc = null;
        }

        /// <summary>Players don't always leave the moment they're done: sometimes the party hangs about a minute or two.</summary>
        private void StartTownLinger(long now)
        {
            if (!BotHabits.Enabled || !Util.Chance(BotHabits.TownLingerPercent))
                return;
            _lingerUntil = now + Util.Random(45_000, 150_000);
            foreach (BotPlayer member in _members)
                member.Habits.StartLinger(now, _lingerUntil);
        }

        private void EndTownLinger()
        {
            _lingerUntil = 0;
            foreach (BotPlayer member in _members)
                member.Habits.EndLinger();
        }

        #region Loot

        private const int LootIntervalMilliseconds = 2000;
        private const int LootRadius = 1000;
        private long _nextLoot;

        /// <summary>
        /// Between fights, look over what the party's kills dropped and give each item to the member it
        /// is the biggest upgrade for, who wears it. Items nobody wants are left for players.
        /// </summary>
        internal void TryLoot(BotPlayer leader, long now)
        {
            if (now < _nextLoot || AnyFighting)
                return;
            _nextLoot = now + LootIntervalMilliseconds;
            long lootStarted = ECS.Debug.Diagnostics.BeginPerfCounter();
            try
            {
                LootDrops(leader);
            }
            finally
            {
                ECS.Debug.Diagnostics.EndPerfCounter("Bots.Loot", lootStarted);
            }
        }

        private void LootDrops(BotPlayer leader)
        {

            // GetItemsInRadius returns a game-loop pooled snapshot. Do not copy it again for every
            // party every two seconds; taking an item changes the world, not this returned list.
            foreach (GameStaticItem floor in leader.GetItemsInRadius(LootRadius))
            {
                if (floor is not WorldInventoryItem drop || drop.Item == null || drop.ObjectState != GameObject.eObjectState.Active)
                    continue;
                if (!_members.Any(member => drop.IsOwner(member)))
                    continue;

                BotPlayer taker = null;
                eInventorySlot slot = eInventorySlot.Invalid;
                int bestGain = 0;
                foreach (BotPlayer member in _members)
                {
                    if (!member.IsAlive || member.CurrentRegion != leader.CurrentRegion || !member.IsWithinRadius(drop, LootRadius + 500))
                        continue;
                    (eInventorySlot memberSlot, int gain) = member.UpgradeFor(drop.Item);
                    if (memberSlot != eInventorySlot.Invalid && gain > bestGain)
                    {
                        bestGain = gain;
                        taker = member;
                        slot = memberSlot;
                    }
                }

                if (taker != null && taker.TakeAndWear(drop, slot))
                {
                    taker.Brain.Say($"Nice, {drop.Item.Name}!");
                    LootedItems++;
                }
                else if (taker == null && EconomyEnabled && drop.Item.IsTradable && !QuestItemProtection.IsProtected(drop.Item))
                {
                    foreach (BotPlayer member in _members)
                    {
                        if (!member.IsAlive || member.Economy.Role == BotEconomyRole.Off || !member.IsWithinRadius(drop, LootRadius)) continue;
                        if (member.TakeForEconomy(drop)) { LootedItems++; break; }
                    }
                }
            }
        }

        /// <summary>Items the party has picked up and worn, for /autobot info.</summary>
        public int LootedItems { get; private set; }

        #endregion

        private GameNPC FindTownNpc(BotPlayer leader, Type type)
        {
            WorldPoint destination = TownDestination;
            if (leader.CurrentRegionID != destination.Region)
                return null;

            Vector2 town = new(destination.Position.X, destination.Position.Y);
            Vector3 position = new(leader.X, leader.Y, leader.Z);
            GameNPC best = null;
            float bestDistance = float.MaxValue;
            foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(destination.Region))
            {
                if (!type.IsInstanceOfType(npc) || !npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active
                    || (npc.Realm != leader.Realm && npc.Realm != eRealm.None)) continue;
                if (Vector2.DistanceSquared(new(npc.X, npc.Y), town) > TownSearchRadius * TownSearchRadius)
                    continue;
                // Prefer the NPC nearest the party, including height, rather than the town centre.
                float distance = Vector3.DistanceSquared(position, new(npc.X, npc.Y, npc.Z));
                if (distance <= bestDistance) { best = npc; bestDistance = distance; }
            }
            return best;
        }

        #endregion

        #region Time Trials

        private bool _trialRequested;
        private long _trialEmptySince = -1;

        private bool WantsTrial()
        {
            if (!TrialsEnabled || Kind != BotPartyKind.Group || _members.Length < 3 || DateTime.UtcNow - Row.LastTrialAt < TimeBetweenTrials)
                return false;

            TimeTrialDefinition trial = TimeTrialService.Instance.GetCurrentTrial(Realm);
            return trial != null && trial.IsAvailableAt(DateTime.UtcNow)
                && _members.Length >= trial.Rules.MinPlayers && _members.Length <= trial.Rules.MaxPlayers
                && _members.All(member => member.Level >= trial.Rules.MinLevel);
        }

        private void StartTrial(BotPlayer leader)
        {
            if (_trialRequested)
            {
                foreach (BotPlayer member in _members)
                    TimeTrialService.Instance.TryEnterThroughPortal(member);
                return;
            }

            _trialRequested = true;
            Row.LastTrialAt = DateTime.UtcNow; // Win or lose, not again for a while.
            BotPlayer groupLeader = _members[0];
            string message;
            bool started;
            try
            {
                started = TimeTrialService.Instance.TryStartCurrentTrial(groupLeader, out message);
            }
            catch (Exception e)
            {
                // A broken trial definition must not leave the group standing at the portal.
                started = false;
                message = e.Message;
                log.Error($"Autonomous party {Id} could not start a Time Trial", e);
            }

            if (!started)
            {
                leader.Brain.Say($"No Time Trial: {message}");
                SetActivity(BotActivity.Idle, "trial refused");
                return;
            }
            leader.Brain.Say("Time Trial ready, in we go.");
        }

        private void WatchTrial(BotPlayer leader, long now)
        {
            bool objectivesLeft = TimeTrialService.Instance.GetLivingObjectives(leader.CurrentRegion).Any();
            if (objectivesLeft)
            {
                _trialEmptySince = -1;
                if (now - _activitySince < ActivityPlanner.TrialTimeoutMilliseconds)
                    return;
            }
            else
            {
                if (_trialEmptySince < 0)
                    _trialEmptySince = now;
                if (now - _trialEmptySince < TrialEmptyMilliseconds)
                    return;
            }

            // Done (or taking too long): leave, as players do.
            foreach (BotPlayer member in _members)
            {
                if (member.CurrentRegion is TimeTrialInstance)
                    TimeTrialService.Instance.TryLeaveTrial(member, out _);
            }
        }

        #endregion

        #region Death and progress

        /// <summary>
        /// A dead member's turn. When everyone is down they release to town after a while, as players
        /// would; otherwise the brain's usual revive stands in for a healer's resurrection.
        /// </summary>
        internal bool ThinkDead(BotPlayer bot, long deadMilliseconds)
        {
            foreach (BotPlayer member in _members)
                if (member.IsAlive)
                    return false;

            if (deadMilliseconds < ReleaseAfterMilliseconds)
                return true;

            // Release together at a safe frontier keep, or at the usual clear PvE spot.
            Vector3 fell = new(bot.X, bot.Y, bot.Z);
            bool frontier = BotFrontierRespawn.IsFrontier(bot.CurrentZone);
            WorldPoint town;
            bool toBinds = false;
            if (frontier)
            {
                // No friendly keep here: everyone goes home to their own bind instead of waiting forever.
                if (!BotFrontierRespawn.TryResolve(new WorldPoint(bot.CurrentRegionID, fell), bot.Realm, out town)
                    && !(toBinds = BotFrontierRespawn.TryBind(bot, out town)))
                {
                    bot.Brain.WaitForFrontierRespawn();
                    return true;
                }
            }
            else town = NearestSafeSpot(bot, bot.CurrentRegionID, fell) ?? SafeTownSpot(bot);
            // The camp that wiped them is off the list for a while: they would only walk back into it.
            if (Spot != null)
            {
                _wipedAt.Add((Spot.Region, Spot.Center, GameLoop.GameLoopTime));
                BotLearning.CampWipe(Spot, Level);
            }
            BotLearning.Record(IncidentKind.Wipe, this, bot, null, $"camp {Spot?.ToString() ?? "none"}; {Context(bot)}");
            foreach (BotPlayer member in _members)
            {
                member.Brain.RespawnAt(toBinds && BotFrontierRespawn.TryBind(member, out WorldPoint bind) ? bind : town, frontier);
            }
            SetActivity(BotActivity.Idle, "released after a wipe");
            return true;
        }

        internal void OnMemberLevelled(BotPlayer bot, int previousLevel)
        {
            bot.Brain.Say($"Level {bot.Level}!");
            if (bot.Level > previousLevel && bot.Level is 40 or 45 or 50)
                AutoBotManager.Announce($"{bot.Name} the {bot.CharacterClass.Name} has reached level {bot.Level}!");
            AutoBotManager.SaveBot(bot);
        }

        #endregion
    }
}
