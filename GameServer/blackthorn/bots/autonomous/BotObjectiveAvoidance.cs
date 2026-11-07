using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>Per-member danger detours while independently travelling to a realm rally.</summary>
    internal sealed class BotObjectiveAvoidance
    {
        private readonly BotPlayer _bot;
        private readonly List<GameNPC> _nearby = new();
        private Zone _zone;
        private Vector3 _goal;
        private Vector3? _detour;
        private long _nextScan;
        private long _revision;

        /// <summary>The aggressive monster on this bot's line to the rally when no detour around it exists.</summary>
        internal GameNPC Blocker { get; private set; }

        internal BotObjectiveAvoidance(BotPlayer bot) => _bot = bot;

        internal void Reset()
        {
            _zone = null;
            _detour = null;
            _nextScan = 0;
            _nearby.Clear();
            Blocker = null;
        }

        internal bool TryGet(Zone zone, Vector3 goal, long now, out Vector3 detour)
        {
            detour = default;
            if (zone == null || !zone.IsPointInZone(goal))
                return false;
            long revision = PathfindingProvider.Instance.GetNavigationRevision(zone);
            if (_zone != zone || _revision != revision || Vector3.DistanceSquared(_goal, goal) > 128 * 128)
            {
                Reset();
                _zone = zone;
                _goal = goal;
                _revision = revision;
            }
            Vector2 here = new(_bot.X, _bot.Y);
            if (_detour.HasValue && Vector2.DistanceSquared(here, new(_detour.Value.X, _detour.Value.Y)) <= 80 * 80)
            {
                _detour = null;
                _nextScan = 0;
            }
            if (now >= _nextScan)
            {
                _nextScan = now + 1000;
                _nearby.Clear();
                _bot.CurrentRegion.GetInRadius(_bot, eGameObjectType.NPC, 6000, _nearby);
                int kept = 0;
                for (int i = 0; i < _nearby.Count; i++)
                {
                    GameNPC npc = _nearby[i];
                    if (!npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active || npc.Realm == _bot.Realm
                        || (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0 || BotParty.AggroRangeOf(npc) <= 0)
                        continue;
                    _nearby[kept++] = npc;
                }
                if (kept < _nearby.Count)
                    _nearby.RemoveRange(kept, _nearby.Count - kept);
                if (_detour.HasValue && (!SafePoint(_detour.Value) || !ClearSegment(here, new(_detour.Value.X, _detour.Value.Y))))
                    _detour = null;
                Blocker = null;
                if (!_detour.HasValue)
                    _detour = FindDetour(zone, here, goal);
            }
            if (!_detour.HasValue)
                return false;
            detour = _detour.Value;
            return true;
        }

        private float Berth(GameNPC npc) => BotParty.AggroRangeOf(npc) + 600 + (_bot.Party.IsDangerFor(npc) ? 900 : 0);

        private Vector3? FindDetour(Zone zone, Vector2 here, Vector3 goal)
        {
            Vector2 direction = new Vector2(goal.X, goal.Y) - here;
            float length = direction.Length();
            if (length < 1)
                return null;
            direction /= length;
            Vector2 end = here + direction * Math.Min(length, 3500);
            GameNPC danger = null;
            float closest = float.MaxValue;
            foreach (GameNPC npc in _nearby)
            {
                Vector2 mob = new(npc.X, npc.Y);
                float berth = Berth(npc), distance = Vector2.DistanceSquared(here, mob);
                if (distance < closest && DistanceSquared(mob, here, end) < berth * berth)
                {
                    closest = distance;
                    danger = npc;
                }
            }
            if (danger == null)
                return null;
            Blocker = danger;
            Vector2 center = new(danger.X, danger.Y), side = new(-direction.Y, direction.X);
            if (Vector2.Dot(center - here, side) > 0)
                side = -side;
            for (int extra = 0; extra <= 2000; extra += 500)
                for (int choice = 0; choice < 2; choice++)
                {
                    Vector2 guess = center + side * (choice == 0 ? 1 : -1) * (Berth(danger) + 450 + extra) + direction * 150;
                    Vector3? point = BotParty.SnapToMesh(_bot, new(guess.X, guess.Y, danger.Z));
                    if (point.HasValue && zone.IsPointInZone(point.Value) && SafePoint(point.Value)
                        && ClearSegment(here, new(point.Value.X, point.Value.Y)))
                    {
                        Blocker = null;
                        return point;
                    }
                }
            return null;
        }

        private bool SafePoint(Vector3 point)
        {
            foreach (GameNPC npc in _nearby)
            {
                float berth = Berth(npc);
                if (Vector2.DistanceSquared(new(point.X, point.Y), new(npc.X, npc.Y)) < berth * berth)
                    return false;
            }
            return true;
        }

        private bool ClearSegment(Vector2 from, Vector2 to)
        {
            foreach (GameNPC npc in _nearby)
            {
                float clearance = BotParty.AggroRangeOf(npc) + 150;
                if (DistanceSquared(new(npc.X, npc.Y), from, to) < clearance * clearance)
                    return false;
            }
            return true;
        }

        private static float DistanceSquared(Vector2 point, Vector2 start, Vector2 end)
        {
            Vector2 delta = end - start;
            float length = delta.LengthSquared();
            float fraction = length > 0 ? Math.Clamp(Vector2.Dot(point - start, delta) / length, 0, 1) : 0;
            return Vector2.DistanceSquared(point, start + fraction * delta);
        }
    }
}
