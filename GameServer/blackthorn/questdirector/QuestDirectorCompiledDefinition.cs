using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Blackthorn.GS.NpcDirector;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Shared indexes for one immutable definition generation, including retained reload versions.</summary>
internal sealed class QuestDirectorCompiledDefinition
{
    private static readonly ConditionalWeakTable<QuestDirectorDefinition, QuestDirectorCompiledDefinition> Cache = new();
    internal readonly Dictionary<string, int> StepIndexes = new(StringComparer.OrdinalIgnoreCase);
    internal readonly Step[] Steps;

    internal static QuestDirectorCompiledDefinition For(QuestDirectorDefinition definition) =>
        Cache.GetValue(definition, static value => new(value));

    internal static string ResolveDirectorId(QuestDirectorNpcBehavior behavior)
        => ResolveDirectorId(behavior, id => NpcDirectorRegistry.TryGetById(id, out _));

    internal static string ResolveDirectorId(QuestDirectorNpcBehavior behavior, Func<string, bool> isDirectorId)
    {
        if (behavior.Match.Equals("name", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        if (!string.IsNullOrWhiteSpace(behavior.DirectorId))
            return behavior.DirectorId;

        return isDirectorId(behavior.NpcId)
            ? behavior.NpcId
            : string.Empty;
    }

    private QuestDirectorCompiledDefinition(QuestDirectorDefinition definition)
    {
        Steps = new Step[definition.Steps.Count];
        for (int i = 0; i < Steps.Length; i++)
        {
            StepIndexes.Add(definition.Steps[i].Id, i);
            Steps[i] = new(definition.Steps[i]);
        }
    }

    internal sealed class Step
    {
        internal readonly Dictionary<string, int[]> BehaviorsByNpc = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, int[]> BehaviorsByName = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, int[]> BehaviorsByDirector = new(StringComparer.OrdinalIgnoreCase);
        internal readonly string[] ProgressKeys;
        internal readonly int[] Required;
        internal readonly Dictionary<string, int[]> ObjectivesByType = new(StringComparer.OrdinalIgnoreCase);

        internal Step(QuestDirectorStep step)
        {
            ProgressKeys = new string[step.Objectives.Count];
            Required = new int[step.Objectives.Count];
            Dictionary<string, List<int>> byType = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < step.Objectives.Count; i++)
            {
                QuestDirectorObjective objective = step.Objectives[i];
                ProgressKeys[i] = $"{step.Id}:{i}";
                Required[i] = Math.Max(1, objective.Type.Equals("timer", StringComparison.OrdinalIgnoreCase)
                    ? objective.DurationMs : objective.Count);
                if (!byType.TryGetValue(objective.Type, out List<int> indexes)) byType[objective.Type] = indexes = new();
                indexes.Add(i);
            }
            foreach (KeyValuePair<string, List<int>> entry in byType) ObjectivesByType.Add(entry.Key, entry.Value.ToArray());
            BuildBehaviorIndex(step, false, BehaviorsByNpc);
            BuildBehaviorNameIndex(step, BehaviorsByName);
            BuildBehaviorIndex(step, true, BehaviorsByDirector);
        }

        private static void BuildBehaviorIndex(QuestDirectorStep step, bool director, Dictionary<string, int[]> output)
        {
            Dictionary<string, List<int>> index = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < step.NpcBehaviors.Count; i++)
            {
                if (step.NpcBehaviors[i].Match.Equals("name", StringComparison.OrdinalIgnoreCase)) continue;
                string key = director ? ResolveDirectorId(step.NpcBehaviors[i]) : step.NpcBehaviors[i].NpcId;
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (!index.TryGetValue(key, out List<int> entries)) index[key] = entries = new();
                entries.Add(i);
            }
            foreach (KeyValuePair<string, List<int>> entry in index) output.Add(entry.Key, entry.Value.ToArray());
        }

        private static void BuildBehaviorNameIndex(QuestDirectorStep step, Dictionary<string, int[]> output)
        {
            Dictionary<string, List<int>> index = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < step.NpcBehaviors.Count; i++)
            {
                QuestDirectorNpcBehavior behavior = step.NpcBehaviors[i];
                if (!behavior.Match.Equals("name", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(behavior.NpcId)) continue;
                if (!index.TryGetValue(behavior.NpcId, out List<int> entries)) index[behavior.NpcId] = entries = new();
                entries.Add(i);
            }
            foreach (KeyValuePair<string, List<int>> entry in index) output.Add(entry.Key, entry.Value.ToArray());
        }
    }
}
