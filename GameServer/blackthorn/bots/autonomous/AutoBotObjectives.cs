using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS.Bots
{
    /// <summary>Holding: a siege objective's keep was taken; bots salvage, repair and deliver before it completes.</summary>
    internal enum BotObjectivePhase { Gathering, Attacking, Holding, Complete }

    internal sealed class AutoBotObjective
    {
        internal readonly eRealm Realm;
        internal readonly WorldPoint Rally;
        internal readonly GameNPC Target;
        internal readonly AbstractGameKeep Keep;
        internal readonly GameLiving[] KeepTargets;
        /// <summary>An Old Thidranki raid on the central keep, started by <see cref="ThidrankiWarfront"/>.</summary>
        internal readonly bool Warfront;
        /// <summary>A siege test raid (/autobot objective set realm siege): bots also build, run and salvage a ram,
        /// gather supply piles, repair and deliver; see <see cref="BotSiegeObjective"/>.</summary>
        internal readonly bool Siege;
        /// <summary>An idle party's own keep attack, started by <see cref="BotKeepAssault"/>.</summary>
        internal readonly bool Assault;
        /// <summary>Siege raids only: after this keep, go on to the nearest enemy keep in the region.</summary>
        internal bool Loop;
        internal readonly BotSiegeState SiegeState;
        internal long AttackStartedAt;
        internal long HoldingSince;
        internal readonly long Started;
        internal BotObjectivePhase Phase;
        /// <summary>Set by /autobot objective force: attack now, without waiting for the rally quorum.</summary>
        internal bool Forced;
        internal int Participants;
        internal int Arrived;
        internal string Name => Keep?.Name ?? Target.Name;

        internal AutoBotObjective(eRealm realm, WorldPoint rally, GameNPC target, AbstractGameKeep keep, bool warfront = false, long started = 0,
            bool siege = false, bool assault = false)
        {
            Warfront = warfront;
            Siege = siege && keep != null;
            Assault = assault;
            if (Siege)
                SiegeState = new BotSiegeState();
            Started = started;
            Realm = realm;
            Rally = rally;
            Target = target;
            Keep = keep;
            if (keep != null)
            {
                // Snapshot once on assignment, never enumerate mutable keep dictionaries on workers.
                var targets = new System.Collections.Generic.List<GameLiving>();
                foreach (GameKeepDoor door in keep.Doors.Values)
                    if (!door.IsPostern && BelongsTo(door, keep))
                        targets.Add(door);
                foreach (GameKeepGuard guard in keep.Guards.Values)
                    targets.Add(guard);
                KeepTargets = targets.ToArray();
            }
        }

        /// <summary>Whether a door is one of the keep's own gates. A keep area also adopts other doors loaded inside
        /// it (Bledmeer Faste gets #115001202, an ordinary door 340 above its gate), and raids stood under those
        /// forever. Keep door ids are 7 OOO T CC II: type 7, owner keep, tower number, component, index.</summary>
        internal static bool BelongsTo(GameKeepDoor door, AbstractGameKeep keep)
            => door.DoorId / 100_000_000 == 7 && door.OwnerKeepID + door.TowerNum * 256 == keep.KeepID;

        internal static bool HasQuorum(int arrived, int participants) => participants > 0 && (long) arrived * 10 >= (long) participants * 9;

        /// <summary>Warfront raids go in with 60% of the zone's bots, or after two minutes whoever made it
        /// (bots fighting enemy players on the way never count as arrived).</summary>
        internal bool ReadyToAttack(long now) => Warfront
            ? Participants > 0 && ((long) Arrived * 10 >= (long) Participants * 6 || now - Started >= 120_000)
            : HasQuorum(Arrived, Participants);

        internal bool AtRally(BotPlayer bot) => bot.IsAlive && bot.ObjectState == GameObject.eObjectState.Active
            && bot.JoinedOwner && bot.CurrentRegionID == Rally.Region
            && Vector3.DistanceSquared(new Vector3(bot.X, bot.Y, bot.Z), Rally.Position) <= 500 * 500;

        internal GameLiving NextTarget(BotPlayer bot)
        {
            if (Phase != BotObjectivePhase.Attacking || bot.CurrentRegionID != Rally.Region || !bot.Brain.ReadyForRealmRaid(this))
                return null;
            if (Keep == null)
                return CanAttack(bot, Target) ? Target : null;

            // Siege raids destroy enemy siege engines and build sites around the keep first.
            if (Siege && SiegeState.EnemySiegeNear(bot) is GameLiving engine)
                return engine;

            // Keep raids go for the lord: break only the closed gates on the way to him, then kill him.
            GameLiving lord = Lord(bot);
            if (lord != null)
            {
                GameLiving gate = bot.Brain.GateOnPathTo(lord, this);
                // Siege raids leave the gates to their ram for a while and fight the guards outside meanwhile.
                if (gate != null && Siege && SiegeState.HoldGates(this, GameLoop.GameLoopTime))
                    return NearestGuard(bot);
                return gate ?? lord;
            }

            // No lord to reach (dead, or the keep has none): break the closed gates, then the defenders.
            GameLiving best = null;
            long distance = long.MaxValue;
            foreach (GameLiving target in KeepTargets)
            {
                if (!IsClosedGate(bot, target))
                    continue;
                long d = DistanceSquared(target, bot);
                if (d < distance) { best = target; distance = d; }
            }
            if (best != null)
                return Siege && SiegeState.HoldGates(this, GameLoop.GameLoopTime) ? NearestGuard(bot) : best;
            foreach (GameLiving target in KeepTargets)
            {
                if (target is not GameNPC || !CanAttack(bot, target))
                    continue;
                long d = DistanceSquared(target, bot);
                if (d < distance) { best = target; distance = d; }
            }
            return best;
        }

        internal bool IsKeepTarget(GameLiving target) => KeepTargets != null && System.Array.IndexOf(KeepTargets, target) >= 0;

        /// <summary>The nearest live, attackable guard other than the lord.</summary>
        private GameLiving NearestGuard(BotPlayer bot)
        {
            GameLiving best = null;
            long distance = long.MaxValue;
            foreach (GameLiving target in KeepTargets)
            {
                if (target is not GameKeepGuard || target is GuardLord || !CanAttack(bot, target))
                    continue;
                long d = DistanceSquared(target, bot);
                if (d < distance) { best = target; distance = d; }
            }
            return best;
        }

        /// <summary>The closed, attackable gate nearest <paramref name="point"/>, at any distance.</summary>
        internal GameKeepDoor NearestClosedGate(BotPlayer bot, Vector3 point) => ClosedGateNear(bot, point, 1_000_000);

        /// <summary>The gate a ram should break: the first closed gate on the bot's path to the lord, the one the
        /// raid itself breaks. The closed gate nearest the rally in a straight line can be an inner door behind
        /// the main gate, which nobody outside can reach.</summary>
        internal GameKeepDoor RamGate(BotPlayer bot)
        {
            GameLiving lord = Lord(bot);
            if (lord != null)
                return bot.Brain.GateOnPathTo(lord, this) as GameKeepDoor;
            return NearestClosedGate(bot, Rally.Position);
        }

        private GameLiving Lord(BotPlayer bot)
        {
            foreach (GameLiving target in KeepTargets)
                if (target is GuardLord && CanAttack(bot, target))
                    return target;
            return null;
        }

        /// <summary>The closed gate nearest <paramref name="point"/>, the door polygons of a path.</summary>
        internal GameKeepDoor ClosedGateNear(BotPlayer bot, Vector3 point, float radius)
        {
            GameKeepDoor best = null;
            float distance = radius * radius;
            foreach (GameLiving target in KeepTargets)
            {
                if (!IsClosedGate(bot, target))
                    continue;
                float d = Vector3.DistanceSquared(new Vector3(target.X, target.Y, target.Z), point);
                if (d < distance) { best = (GameKeepDoor) target; distance = d; }
            }
            return best;
        }

        /// <summary>The nearest closed gate within <paramref name="radius"/> of the bot on the flat and at its own
        /// height: keeps stack doors of other levels above the ground gate.</summary>
        internal GameKeepDoor ClosedGateBeside(BotPlayer bot, float radius)
        {
            GameKeepDoor best = null;
            float distance = radius * radius;
            foreach (GameLiving target in KeepTargets)
            {
                if (!IsClosedGate(bot, target) || Math.Abs(target.Z - bot.Z) > 200)
                    continue;
                float d = Vector2.DistanceSquared(new Vector2(target.X, target.Y), new Vector2(bot.X, bot.Y));
                if (d < distance) { best = (GameKeepDoor) target; distance = d; }
            }
            return best;
        }

        /// <summary>Without a usable path, the closed gate nearest the bot among those nearer the lord than the bot.</summary>
        internal GameKeepDoor ClosedGateTowards(BotPlayer bot, GameLiving lord)
        {
            GameKeepDoor best = null;
            long distance = long.MaxValue, botToLord = DistanceSquared(bot, lord);
            foreach (GameLiving target in KeepTargets)
            {
                if (!IsClosedGate(bot, target) || DistanceSquared(target, lord) >= botToLord)
                    continue;
                long d = DistanceSquared(target, bot);
                if (d < distance) { best = (GameKeepDoor) target; distance = d; }
            }
            return best;
        }

        private static bool IsClosedGate(BotPlayer bot, GameLiving target) => target is GameKeepDoor door
            && door.State != eDoorState.Open && door.IsAttackableDoor && CanAttack(bot, door);

        private static long DistanceSquared(GameObject first, GameObject second)
        {
            long x = (long) first.X - second.X, y = (long) first.Y - second.Y, z = (long) first.Z - second.Z;
            return x * x + y * y + z * z;
        }

        private static bool CanAttack(BotPlayer bot, GameLiving target) => target != null && target.IsAlive
            && target.ObjectState == GameObject.eObjectState.Active && target.CurrentRegion == bot.CurrentRegion
            && GameServer.ServerRules.IsAllowedToAttack(bot, target, true);
    }

    /// <summary>Commands are applied on the bot service thread, before parallel party brains run.</summary>
    internal static class AutoBotObjectives
    {
        private static readonly AutoBotObjective[] Objectives = new AutoBotObjective[4];
        private static readonly ConcurrentQueue<Action> Commands = new();
        private static long _nextCount;
        private static bool _hadObjectives;
        private static bool _hadWarfront;
        private static AutoBotObjective[] _lastObjectives = new AutoBotObjective[3];
        private static int _syncSlice;
        private const int SyncSlices = 8;

        internal static AutoBotObjective For(BotPlayer bot) => ThidrankiWarfront.For(bot) ?? GmObjective(bot) ?? bot.Party?.KeepAssault;

        private static AutoBotObjective GmObjective(BotPlayer bot) => bot.IsAutonomous && bot.Level >= 40
            && bot.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia ? Objectives[(int) bot.Realm] : null;

        internal static string Status(eRealm realm)
        {
            AutoBotObjective objective = Objectives[(int) realm];
            return objective == null ? $"{realm}: no objective."
                : $"{realm}: {(objective.Siege ? "siege of " : string.Empty)}{objective.Name}, {objective.Phase}; {objective.Arrived}/{objective.Participants} level 40+ bots at rally (90% required). Rally: region {objective.Rally.Region}, {objective.Rally.Position}."
                    + (objective.Siege ? " " + BotSiegeObjective.Status(objective) : string.Empty);
        }

        internal static void Force(eRealm realm) => Commands.Enqueue(() =>
        {
            AutoBotObjective objective = Objectives[(int) realm];
            if (objective is { Phase: BotObjectivePhase.Gathering })
            {
                objective.Forced = true;
                objective.Phase = BotObjectivePhase.Attacking;
                objective.AttackStartedAt = GameLoop.GameLoopTime;
                AutoBotObjectiveNews.Add(objective, $"{objective.Name}: attack forced by a GM with {objective.Arrived}/{objective.Participants} bots at the rally");
            }
        });

        /// <summary>Teleports every live autobot that is not yet at its objective's rally point onto it (a little spread out).</summary>
        internal static string PortToRally(eRealm? only)
        {
            int ported = 0;
            HashSet<AutoBotObjective> objectives = new();
            foreach (BotParty party in System.Linq.Enumerable.ToList(AutoBotManager.LiveParties))
            {
                foreach (BotPlayer bot in System.Linq.Enumerable.ToList(party.Members))
                {
                    AutoBotObjective objective = For(bot);
                    if (objective == null || objective.Phase == BotObjectivePhase.Complete || (only != null && objective.Realm != only)
                        || !bot.IsAlive || objective.AtRally(bot))
                        continue;
                    double angle = Util.RandomDouble() * Math.PI * 2;
                    int radius = Util.Random(50, 200);
                    Vector3 rally = objective.Rally.Position;
                    bot.MoveTo(objective.Rally.Region, (int) (rally.X + Math.Cos(angle) * radius), (int) (rally.Y + Math.Sin(angle) * radius), (int) rally.Z, bot.Heading);
                    objectives.Add(objective);
                    ported++;
                }
            }
            return ported == 0 ? "No autobots are on their way to an objective."
                : $"Ported {ported} autobots to the rally point of {objectives.Count} objective(s).";
        }

        internal static void Clear(eRealm realm) => Commands.Enqueue(() =>
        {
            if (Objectives[(int) realm] is AutoBotObjective cleared)
                AutoBotObjectiveNews.Add(cleared, $"{cleared.Name}: cleared by a GM ({cleared.Phase})");
            Objectives[(int) realm] = null;
            _nextCount = 0;
        });

        /// <summary>The GM objectives of the three realms (nulls included), for event handlers.</summary>
        internal static AutoBotObjective[] Current => new[] { Objectives[1], Objectives[2], Objectives[3] };

        /// <summary>Drops a supply pile now at the keep of a realm's siege objective instead of waiting for the next spawn.</summary>
        internal static string SpawnPile(eRealm realm)
        {
            AutoBotObjective objective = Objectives[(int) realm];
            if (objective is not { Siege: true })
                return $"{realm} has no siege objective.";
            GameSupplyPile pile = SiegeSupplyPileService.SpawnNow(objective.Keep);
            return pile == null ? $"No open ground found for a pile around {objective.Keep.Name}."
                : $"Dropped {pile.Supplies} battlefield supplies near {objective.Keep.Name} at {pile.X}, {pile.Y}, {pile.Z}.";
        }

        internal static bool TrySet(GamePlayer gm, eRealm realm, bool keepRaid, out string message, bool siege = false)
        {
            keepRaid |= siege;
            AbstractGameKeep keep = gm.TargetObject is IKeepItem item ? item.Component?.Keep
                : (gm.TargetObject as GameKeepComponent)?.Keep;
            GameNPC npc = gm.TargetObject as GameNPC;
            if (keepRaid ? keep == null || keep.Realm == realm || keep.IsPortalKeep : npc == null || npc is GameTrainingDummy or GameTrainer or GameMerchant or GameTeleporter
                || npc.Realm == realm || (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0)
            {
                message = "Select an attackable NPC for a dragon/NPC raid, or an enemy keep's door, component or guard for a keep raid.";
                return false;
            }
            GameObject anchor = keepRaid ? gm.TargetObject : npc;
            if (anchor.CurrentRegion != gm.CurrentRegion || !anchor.IsWithinRadius(gm, 12000) || anchor.IsWithinRadius(gm, 2500)
                || anchor.ObjectState != GameObject.eObjectState.Active || (!keepRaid && !npc.IsAlive))
            {
                message = "Stand at a safe rally point 2,500-12,000 units from the live selected target in the same region.";
                return false;
            }
            foreach (GameNPC nearby in gm.GetNPCsInRadius(3000))
            {
                if (!nearby.IsAlive || nearby.Realm == realm || nearby is GameTrainer or GameMerchant or GameTeleporter)
                    continue;
                int clearance = Math.Max(1000, BotParty.AggroRangeOf(nearby) + 700);
                if ((nearby.Realm != eRealm.None || BotParty.AggroRangeOf(nearby) > 0) && nearby.IsWithinRadius(gm, clearance))
                {
                    message = $"Rally point is too close to {nearby.Name}; move to a clear location.";
                    return false;
                }
            }
            if (siege && !SiegeAwardService.IsSiegeKeep(keep))
            {
                message = $"{keep.Name} cannot be sieged (towers and portal keeps never open a siege); select a keep.";
                return false;
            }
            WorldPoint rally = new(gm.CurrentRegionID, new Vector3(gm.X, gm.Y, gm.Z));
            Commands.Enqueue(() =>
            {
                AutoBotObjective set = new(realm, rally, keepRaid ? null : npc, keepRaid ? keep : null, siege: siege) { Loop = siege };
                Objectives[(int) realm] = set;
                _nextCount = 0;
                AutoBotObjectiveNews.Add(set, $"{set.Name}: set by {gm.Name}, rally in region {rally.Region} at {(int) rally.Position.X}, {(int) rally.Position.Y}");
                if (siege)
                    BotSiegeObjective.Started(set);
            });
            int coming = 0;
            foreach (BotParty party in AutoBotManager.LiveParties)
                foreach (BotPlayer bot in party.Members)
                    if (bot.Realm == realm && bot.Level >= 40)
                        coming++;
            message = $"{realm} {(siege ? "siege" : "objective")} queued: {(keepRaid ? keep.Name : npc.Name)}. {coming} level 40+ autobots will rally at your position and attack once at least 90% arrive."
                + (siege ? " They build and run a ram, gather supply piles and destroy enemy siege; once the keep is taken they salvage, repair and deliver, then go on to the next enemy keep. /autobot objective news siege shows what they did." : string.Empty);
            return true;
        }

        internal static void Tick()
        {
            bool changed = false;
            while (Commands.TryDequeue(out Action command))
            {
                command();
                changed = true;
            }
            long now = GameLoop.GameLoopTime;
            ThidrankiWarfront.Tick(now);
            changed |= BotKeepAssault.Tick(now);
            bool active = Objectives[1] != null || Objectives[2] != null || Objectives[3] != null || ThidrankiWarfront.Active || BotKeepAssault.Any;
            if (!active && !_hadObjectives)
                return;
            AutoBotObjective[] current = { Objectives[1], Objectives[2], Objectives[3] };
            // A set, cleared or replaced objective (or the warfront starting or ending) reaches every bot at once.
            changed |= active != _hadObjectives || ThidrankiWarfront.Active != _hadWarfront;
            for (int realm = 0; realm < current.Length; realm++)
                changed |= current[realm] != _lastObjectives[realm];
            _hadObjectives = active;
            _hadWarfront = ThidrankiWarfront.Active;
            _lastObjectives = current;
            // Spawns, level ups and bots entering or leaving the warfront are picked up a slice of parties per
            // tick: every bot every tick was 5% of the game loop with 19,000 bots, for answers that rarely change.
            // Indexed: a foreach over each party's IReadOnlyList boxed an enumerator per party per tick.
            int slice = changed ? -1 : _syncSlice;
            _syncSlice = (_syncSlice + 1) % SyncSlices;
            int index = 0;
            foreach (BotParty party in AutoBotManager.LiveParties)
            {
                if (slice >= 0 && index++ % SyncSlices != slice)
                    continue;
                IReadOnlyList<BotPlayer> members = party.Members;
                for (int i = 0; i < members.Count; i++)
                    members[i].Brain.SetRealmObjective(For(members[i]));
            }
            if (now < _nextCount)
                return;
            _nextCount = now + 1000;
            List<(int Realm, AutoBotObjective Next)> replacements = null;
            foreach (AutoBotObjective objective in System.Linq.Enumerable.Concat(Objectives, ThidrankiWarfront.Objectives))
            {
                if (objective == null)
                    continue;
                BotObjectivePhase before = objective.Phase;
                SiegeParticipants.Clear();
                objective.Participants = objective.Arrived = 0;
                foreach (BotParty party in AutoBotManager.LiveParties)
                {
                    IReadOnlyList<BotPlayer> members = party.Members;
                    for (int i = 0; i < members.Count; i++)
                    {
                        BotPlayer bot = members[i];
                        if (For(bot) != objective)
                            continue;
                        objective.Participants++;
                        if (objective.Siege)
                            SiegeParticipants.Add(bot);
                        if (objective.AtRally(bot) && !bot.InCombat && !bot.IsCasting)
                            objective.Arrived++;
                    }
                }
                if (objective.Phase == BotObjectivePhase.Gathering && objective.ReadyToAttack(now))
                    objective.Phase = BotObjectivePhase.Attacking;
                // Before the siege planner runs: its wait-for-the-ram window counts from here. However the attack
                // began (rally quorum, /autobot objective force), a missing start made that window long over.
                if (objective.Phase == BotObjectivePhase.Attacking && objective.AttackStartedAt == 0)
                    objective.AttackStartedAt = now;
                bool done = objective.Keep != null ? objective.Keep.Realm == objective.Realm
                    : !objective.Target.IsAlive || objective.Target.ObjectState != GameObject.eObjectState.Active;
                if (objective.Siege)
                {
                    // A taken keep is held a while for salvage, repairs and deliveries; the siege planner completes it.
                    if (done && objective.Phase is BotObjectivePhase.Gathering or BotObjectivePhase.Attacking)
                    {
                        objective.Phase = BotObjectivePhase.Holding;
                        objective.HoldingSince = now;
                    }
                    BotSiegeObjective.Update(objective, SiegeParticipants, now);
                }
                else if (done)
                    objective.Phase = BotObjectivePhase.Complete;
                if (objective.Phase != before)
                {
                    AutoBotObjectiveNews.Add(objective, PhaseNews(objective, before, now));
                    if (objective.Phase == BotObjectivePhase.Complete && objective.Loop && BotSiegeObjective.Next(objective) is AutoBotObjective next)
                        (replacements ??= new()).Add(((int) objective.Realm, next));
                }
            }
            if (replacements == null)
                return;
            foreach ((int realm, AutoBotObjective next) in replacements)
            {
                if (Objectives[realm] == null)
                    continue;
                Objectives[realm] = next;
                AutoBotObjectiveNews.Add(next, $"{next.Name}: next siege, rally in region {next.Rally.Region} at {(int) next.Rally.Position.X}, {(int) next.Rally.Position.Y}");
                BotSiegeObjective.Started(next);
            }
        }

        private static readonly List<BotPlayer> SiegeParticipants = new();

        private static string PhaseNews(AutoBotObjective objective, BotObjectivePhase before, long now) => objective.Phase switch
        {
            BotObjectivePhase.Attacking => $"{objective.Name}: attacking with {objective.Arrived}/{objective.Participants} bots at the rally"
                + (objective.Forced ? " (forced)" : string.Empty),
            BotObjectivePhase.Holding => $"{objective.Name}: taken {(now - objective.AttackStartedAt) / 60_000} min after the attack began; holding it to salvage, repair and deliver",
            BotObjectivePhase.Complete => objective.Keep != null
                ? $"{objective.Name}: complete ({(objective.Keep.Realm == objective.Realm ? "keep held" : "keep not taken")}), {objective.Participants} bots on it"
                : $"{objective.Name}: dead or gone, objective complete with {objective.Participants} bots on it",
            _ => $"{objective.Name}: {before} -> {objective.Phase}"
        };
    }
}
