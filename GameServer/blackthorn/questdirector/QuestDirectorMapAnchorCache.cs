using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Provides static map anchors for Quest Director targets without querying the database while
/// quest offers or journals are being built. WorldMgr has already loaded these DbMob rows during
/// world initialization.
/// </summary>
internal static class QuestDirectorMapAnchorCache
{
    private sealed class Snapshot
    {
        public Snapshot(Dictionary<string, BTUIQuestMapPoint> pointsById, Dictionary<string, BTUIQuestMapPoint[]> pointsByName)
        {
            PointsById = pointsById;
            PointsByName = pointsByName;
        }

        public Dictionary<string, BTUIQuestMapPoint> PointsById { get; }
        public Dictionary<string, BTUIQuestMapPoint[]> PointsByName { get; }
    }

    private static volatile Snapshot _snapshot = new(EmptyIdPoints(), EmptyNamePoints());

    internal static void Replace(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        CollectTargets(definitions, ids, names);

        Dictionary<string, BTUIQuestMapPoint> pointsById = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, List<BTUIQuestMapPoint>> pointsByName = new(StringComparer.OrdinalIgnoreCase);
        if (ids.Count == 0 && names.Count == 0)
        {
            _snapshot = new Snapshot(pointsById, EmptyNamePoints());
            return;
        }

        IDictionary<ushort, RegionData> regionData = WorldMgr.RegionData;
        if (regionData != null)
        {
            foreach (RegionData data in regionData.Values)
            {
                if (data?.Mobs == null) continue;
                for (int index = 0; index < data.Mobs.Length; index++)
                {
                    DbMob mob = data.Mobs[index];
                    if (mob == null) continue;
                    bool matchesId = ids.Contains(mob.ObjectId);
                    bool matchesName = names.Contains(mob.Name);
                    if (!matchesId && !matchesName) continue;

                    Zone zone = WorldMgr.GetRegion(mob.Region)?.GetZone(mob.X, mob.Y);
                    if (zone == null) continue;

                    BTUIQuestMapPoint point = new(mob.X - zone.XOffset, mob.Y - zone.YOffset, mob.Z, zone.ID, mob.ObjectId);
                    if (matchesId) pointsById[mob.ObjectId] = point;
                    if (matchesName) AddPoint(pointsByName, mob.Name, point);
                }
            }
        }

        _snapshot = new Snapshot(pointsById, Freeze(pointsByName));
    }

    internal static bool TryGetById(string target, out BTUIQuestMapPoint point)
    {
        point = default;
        Snapshot snapshot = _snapshot;
        return !string.IsNullOrWhiteSpace(target) && snapshot.PointsById.TryGetValue(target, out point);
    }

    internal static bool TryGetByName(string target, out BTUIQuestMapPoint[] points)
    {
        points = null;
        Snapshot snapshot = _snapshot;
        return !string.IsNullOrWhiteSpace(target) && snapshot.PointsByName.TryGetValue(target, out points);
    }

    private static void CollectTargets(
        IReadOnlyDictionary<string, QuestDirectorDefinition> definitions,
        HashSet<string> ids,
        HashSet<string> names)
    {
        if (definitions == null) return;
        foreach (QuestDirectorDefinition definition in definitions.Values)
        {
            if (definition?.Steps == null) continue;
            for (int stepIndex = 0; stepIndex < definition.Steps.Count; stepIndex++)
            {
                QuestDirectorStep step = definition.Steps[stepIndex];
                if (step?.Objectives == null) continue;
                for (int objectiveIndex = 0; objectiveIndex < step.Objectives.Count; objectiveIndex++)
                {
                    QuestDirectorObjective objective = step.Objectives[objectiveIndex];
                    if (objective == null) continue;
                    if (!string.IsNullOrWhiteSpace(objective.MapTarget))
                    {
                        if (objective.MapMatch.Equals("name", StringComparison.OrdinalIgnoreCase))
                            names.Add(objective.MapTarget);
                        else
                            ids.Add(objective.MapTarget);
                    }

                    if (string.IsNullOrWhiteSpace(objective.Target)) continue;
                    if (objective.Type.Equals("kill", StringComparison.OrdinalIgnoreCase) &&
                        objective.Match.Equals("name", StringComparison.OrdinalIgnoreCase))
                    {
                        names.Add(objective.Target);
                    }
                    else if (objective.Type is "interact-npc" or "whisper-npc" or "deliver-item" or "kill")
                    {
                        ids.Add(objective.Target);
                    }
                }
            }
        }
    }

    private static void AddPoint(Dictionary<string, List<BTUIQuestMapPoint>> pointsByKey, string key, BTUIQuestMapPoint point)
    {
        if (!pointsByKey.TryGetValue(key, out List<BTUIQuestMapPoint> points))
        {
            points = new List<BTUIQuestMapPoint>();
            pointsByKey.Add(key, points);
        }
        points.Add(point);
    }

    private static Dictionary<string, BTUIQuestMapPoint[]> Freeze(Dictionary<string, List<BTUIQuestMapPoint>> source)
    {
        Dictionary<string, BTUIQuestMapPoint[]> result = new(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, List<BTUIQuestMapPoint>> entry in source)
            result[entry.Key] = entry.Value.ToArray();
        return result;
    }

    private static Dictionary<string, BTUIQuestMapPoint> EmptyIdPoints() => new(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, BTUIQuestMapPoint[]> EmptyNamePoints() => new(StringComparer.OrdinalIgnoreCase);
}
