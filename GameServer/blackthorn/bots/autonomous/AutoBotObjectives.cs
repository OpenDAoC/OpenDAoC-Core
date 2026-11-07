using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS.Bots
{
    internal enum BotObjectivePhase { Gathering, Attacking, Complete }

    internal sealed class AutoBotObjective
    {
        internal readonly eRealm Realm;
        internal readonly WorldPoint Rally;
        internal readonly GameNPC Target;
        internal readonly AbstractGameKeep Keep;
        internal readonly GameLiving[] KeepTargets;
        /// <summary>An Old Thidranki raid on the central keep, started by <see cref="ThidrankiWarfront"/>.</summary>
        internal readonly bool Warfront;
        internal readonly long Started;
        internal BotObjectivePhase Phase;
        /// <summary>Set by /autobot objective force: attack now, without waiting for the rally quorum.</summary>
        internal bool Forced;
        internal int Participants;
        internal int Arrived;
        internal string Name => Keep?.Name ?? Target.Name;

        internal AutoBotObjective(eRealm realm, WorldPoint rally, GameNPC target, AbstractGameKeep keep, bool warfront = false, long started = 0)
        {
            Warfront = warfront;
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
                    if (!door.IsPostern)
                        targets.Add(door);
                foreach (GameKeepGuard guard in keep.Guards.Values)
                    targets.Add(guard);
                KeepTargets = targets.ToArray();
            }
        }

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

            // Keep raids go for the lord: break only the closed gates on the way to him, then kill him.
            GameLiving lord = Lord(bot);
            if (lord != null)
                return bot.Brain.GateOnPathTo(lord, this) ?? lord;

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
                return best;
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
                : $"{realm}: {objective.Name}, {objective.Phase}; {objective.Arrived}/{objective.Participants} level 40+ bots at rally (90% required). Rally: region {objective.Rally.Region}, {objective.Rally.Position}.";
        }

        internal static void Force(eRealm realm) => Commands.Enqueue(() =>
        {
            AutoBotObjective objective = Objectives[(int) realm];
            if (objective is { Phase: BotObjectivePhase.Gathering })
            {
                objective.Forced = true;
                objective.Phase = BotObjectivePhase.Attacking;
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

        internal static void Clear(eRealm realm) => Commands.Enqueue(() => { Objectives[(int) realm] = null; _nextCount = 0; });

        internal static bool TrySet(GamePlayer gm, eRealm realm, bool keepRaid, out string message)
        {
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
            WorldPoint rally = new(gm.CurrentRegionID, new Vector3(gm.X, gm.Y, gm.Z));
            Commands.Enqueue(() =>
            {
                Objectives[(int) realm] = new AutoBotObjective(realm, rally, keepRaid ? null : npc, keepRaid ? keep : null);
                _nextCount = 0;
            });
            int coming = 0;
            foreach (BotParty party in AutoBotManager.LiveParties)
                foreach (BotPlayer bot in party.Members)
                    if (bot.Realm == realm && bot.Level >= 40)
                        coming++;
            message = $"{realm} objective queued: {(keepRaid ? keep.Name : npc.Name)}. {coming} level 40+ autobots will rally at your position and attack once at least 90% arrive.";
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
            foreach (AutoBotObjective objective in System.Linq.Enumerable.Concat(Objectives, ThidrankiWarfront.Objectives))
            {
                if (objective == null)
                    continue;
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
                        if (objective.AtRally(bot) && !bot.InCombat && !bot.IsCasting)
                            objective.Arrived++;
                    }
                }
                if (objective.Phase == BotObjectivePhase.Gathering && objective.ReadyToAttack(now))
                    objective.Phase = BotObjectivePhase.Attacking;
                if (objective.Keep != null ? objective.Keep.Realm == objective.Realm
                    : !objective.Target.IsAlive || objective.Target.ObjectState != GameObject.eObjectState.Active)
                    objective.Phase = BotObjectivePhase.Complete;
            }
        }
    }
}
