using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Lets bots clear a Time Trial instead of only assisting: when the group is idle, one bot
    /// (the puller) goes for the nearest living objective monster and the others assist it.
    /// Off by default so the owner leads; owners switch it on with /bot trialmode.
    /// </summary>
    public static class BotTrialMode
    {
        private static readonly ConcurrentDictionary<string, bool> _enabledByOwner = new(StringComparer.OrdinalIgnoreCase);

        public static bool IsEnabled(GamePlayer owner)
        {
            return owner != null && _enabledByOwner.ContainsKey(owner.ObjectId);
        }

        public static void SetEnabled(GamePlayer owner, bool enabled)
        {
            if (enabled)
                _enabledByOwner[owner.ObjectId] = true;
            else
                _enabledByOwner.TryRemove(owner.ObjectId, out _);
        }

        /// <summary>The bot that starts fights: the first tank, else the first melee bot, else the first bot.</summary>
        public static bool IsPuller(BotPlayer bot)
        {
            GamePlayer owner = bot.Owner;
            if (owner == null || !IsEnabled(owner) || bot.CurrentRegion is not TimeTrialInstance || bot.Stance != BotStance.Follow)
                return false;

            IReadOnlyList<BotPlayer> bots = BotManager.GetSummoned(owner);
            BotPlayer puller = bots.FirstOrDefault(other => other.IsAlive && other.Role == BotRole.Tank)
                ?? bots.FirstOrDefault(other => other.IsAlive && other.Role == BotRole.Melee)
                ?? bots.FirstOrDefault(other => other.IsAlive);
            return puller == bot;
        }

        public static bool IsObjective(BotPlayer bot, GameLiving target)
        {
            return target is GameNPC npc && IsEnabled(bot.Owner)
                && TimeTrialService.Instance.GetLivingObjectives(bot.CurrentRegion).Contains(npc);
        }

        /// <summary>Objectives further than this from the owner are left for the owner to lead the group to.</summary>
        public const int PullRadius = 1500;
        private const int GatheredRadius = 700;
        private const int ReadyHealthPercent = 80;
        private const int ReadyManaPercent = 50;
        [ThreadStatic]
        private static List<(GameNPC Mob, float Straight)> _candidateBuffer;
        [ThreadStatic]
        private static WrappedPathfindingNode[] _nodeBuffer;

        /// <summary>
        /// The enemy nearest the puller, once the group is ready for the next fight:
        /// gathered near the owner, healthy, and the casters have mana. Null otherwise.
        /// </summary>
        public static GameNPC NextObjective(BotPlayer bot)
        {
            GamePlayer owner = bot.Owner;
            if (owner == null || owner.CurrentRegion != bot.CurrentRegion || !owner.IsAlive || !IsGroupReady(bot, owner))
                return null;

            // The nearest enemy by walking distance. In layered dungeons a monster in the tunnel above or
            // below is close in a straight line but far on foot; going for it drags the group past the
            // monsters that are actually near.
            List<(GameNPC Mob, float Straight)> candidates = _candidateBuffer ??= new(8);
            candidates.Clear();
            foreach (GameNPC mob in bot.GetNPCsInRadius(PullRadius))
            {
                if (!mob.IsAlive || mob.ObjectState != GameObject.eObjectState.Active || (mob.Flags & GameNPC.eFlags.PEACE) != 0
                    || !mob.IsWithinRadius(owner, PullRadius) || !GameServer.ServerRules.IsAllowedToAttack(bot, mob, true))
                    continue;
                AddCandidate(candidates, mob, bot.GetDistanceTo(mob));
            }

            GameNPC best = null;
            float bestWalk = float.MaxValue;
            // Walking distance is never shorter than straight distance, so check the closest few by straight line.
            foreach ((GameNPC mob, float straight) in candidates)
            {
                if (straight >= bestWalk)
                    break;
                float walk = WalkingDistance(bot, mob);
                if (walk < bestWalk)
                {
                    bestWalk = walk;
                    best = mob;
                }
            }
            candidates.Clear();
            return best;
        }

        private static void AddCandidate(List<(GameNPC Mob, float Straight)> candidates, GameNPC mob, float straight)
        {
            int index = candidates.Count;
            while (index > 0 && straight < candidates[index - 1].Straight)
                index--;

            if (candidates.Count < 8)
            {
                candidates.Insert(index, (mob, straight));
                return;
            }

            // Keep the same stable ordering as OrderBy(...).Take(8).
            if (index >= 8)
                return;

            candidates.Insert(index, (mob, straight));
            candidates.RemoveAt(8);
        }

        /// <summary>Length of the navmesh path to <paramref name="mob"/>; unreachable is infinite. Straight distance without a navmesh.</summary>
        internal static float WalkingDistance(BotPlayer bot, GameNPC mob)
        {
            Vector3 start = new(bot.X, bot.Y, bot.Z);
            Vector3 end = new(mob.X, mob.Y, mob.Z);
            Zone zone = bot.CurrentZone;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (zone == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
                return Vector3.Distance(start, end);

            WrappedPathfindingNode[] nodes = _nodeBuffer ??= new WrappedPathfindingNode[512];
            PathfindingResult result = pathing.GetPathStraight(zone, start, end, pathing.DefaultFilters, nodes);
            if (result.Status != PathfindingStatus.PathFound || result.NodeCount == 0)
                return float.MaxValue;

            float length = 0;
            Vector3 previous = start;
            for (int i = 0; i < result.NodeCount; i++)
            {
                length += Vector3.Distance(previous, nodes[i].Position);
                previous = nodes[i].Position;
            }
            return length + Vector3.Distance(previous, end);
        }

        private static bool IsGroupReady(BotPlayer bot, GamePlayer owner)
        {
            if (!bot.IsWithinRadius(owner, GatheredRadius))
                return false;

            foreach (BotPlayer member in BotManager.GetSummoned(owner))
            {
                if (!member.IsAlive || member.CurrentRegion != owner.CurrentRegion || !member.IsWithinRadius(owner, GatheredRadius))
                    return false;
                if (member.HealthPercent < ReadyHealthPercent)
                    return false;
                if (member.Role is BotRole.Healer or BotRole.Caster && member.MaxMana > 0 && member.ManaPercent < ReadyManaPercent)
                    return false;
            }

            return owner.HealthPercent >= ReadyHealthPercent;
        }
    }
}
