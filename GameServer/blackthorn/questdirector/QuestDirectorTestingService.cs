using System;
using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Administrative state positioning; never replays completion rewards or world actions.</summary>
public static class QuestDirectorTestingService
{
    internal static List<QuestDirectorDefinition> PlanPrerequisites(
        QuestDirectorDefinition target, IEnumerable<QuestDirectorDefinition> definitions,
        Func<QuestDirectorDefinition, bool> matchesPlayer)
    {
        Dictionary<string, QuestDirectorDefinition> byId = new(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in definitions)
            if (QuestDirectorNavigationService.IsEpicQuest(definition)) byId.Add(definition.Id, definition);
        List<QuestDirectorDefinition> result = new();
        HashSet<string> visiting = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
        Visit(target);
        result.RemoveAt(result.Count - 1);
        return result;

        void Visit(QuestDirectorDefinition definition)
        {
            if (visited.Contains(definition.Id)) return;
            if (!visiting.Add(definition.Id)) throw new ArgumentException("Epic prerequisite chain contains a cycle.");
            bool explicitPrerequisites = false;
            foreach (var condition in definition.Eligibility)
            {
                if (condition.Negate) continue;
                if (condition.Type.Equals("quest-completed", StringComparison.OrdinalIgnoreCase))
                {
                    explicitPrerequisites = true;
                    if (!byId.TryGetValue(condition.Value, out var prerequisite))
                        throw new ArgumentException($"Epic prerequisite '{condition.Value}' is not loaded.");
                    Visit(prerequisite);
                }
                else if (condition.Type.Equals("quest-completed-any", StringComparison.OrdinalIgnoreCase))
                {
                    explicitPrerequisites = true;
                    QuestDirectorDefinition selected = null;
                    foreach (string id in condition.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                        if (byId.TryGetValue(id, out var candidate) && matchesPlayer(candidate)) { selected = candidate; break; }
                    if (selected == null) throw new ArgumentException($"No compatible prerequisite branch for '{definition.Id}'.");
                    Visit(selected);
                }
            }
            if (!explicitPrerequisites)
            {
                QuestDirectorDefinition predecessor = null;
                foreach (var candidate in byId.Values)
                    if (candidate.NextQuestId.Equals(definition.Id, StringComparison.OrdinalIgnoreCase) && matchesPlayer(candidate))
                    {
                        if (predecessor != null) throw new ArgumentException($"Ambiguous predecessor for '{definition.Id}'.");
                        predecessor = candidate;
                    }
                if (predecessor != null) Visit(predecessor);
            }
            visiting.Remove(definition.Id);
            visited.Add(definition.Id);
            result.Add(definition);
        }
    }

    public static object Position(GamePlayer player, string questId, string stepId, IReadOnlyDictionary<string, string> variables = null)
    {
        using var ownership = DirectorExecutionGate.For(player).Enter();
        if (!QuestDirectorRegistry.TryGet(questId, out var target) || !QuestDirectorNavigationService.IsEpicQuest(target))
            throw new ArgumentException("Unknown epic quest ID.");
        QuestDirectorStep step = null;
        foreach (var candidate in target.Steps)
            if (candidate.Id.Equals(stepId, StringComparison.OrdinalIgnoreCase)) { step = candidate; break; }
        if (step == null) throw new ArgumentException("Unknown step ID for this epic quest.");
        bool MatchesPlayer(QuestDirectorDefinition definition)
        {
            foreach (var condition in definition.Eligibility)
                if (condition.Type.ToLowerInvariant() is "realm" or "class" or "class-any")
                    if (QuestDirectorConditionEvaluator.Matches(player, condition) == condition.Negate) return false;
            return true;
        }
        if (!MatchesPlayer(target)) throw new ArgumentException("The epic quest does not match the player's realm/class.");
        var prerequisites = PlanPrerequisites(target, QuestDirectorRegistry.Definitions, MatchesPlayer);
        List<string> completed = new();
        // Validate the entire graph before touching any character state.
        // Drain events against their original state, so an earlier kill/item event cannot
        // accidentally advance the freshly positioned target.
        QuestDirectorNpcBehaviorService.FlushEvents(player);
        foreach (var prerequisite in prerequisites)
        {
            Replace(prerequisite, prerequisite.Steps[^1].Id, QuestDirectorRuntimeStatus.Completed, null);
            completed.Add(prerequisite.Id);
        }
        var runtime = Replace(target, step.Id, QuestDirectorRuntimeStatus.Active, variables);
        return new { playerName = player.Name, characterId = player.DBCharacter.ObjectId,
            questId = target.Id, stepId = step.Id, completedPrerequisiteQuestIds = completed, state = runtime.CreateSnapshot() };

        QuestDirectorRuntimeState Replace(QuestDirectorDefinition definition, string currentStep, QuestDirectorRuntimeStatus status,
            IReadOnlyDictionary<string, string> overrides)
        {
            Dictionary<string, string> state = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in definition.InitialState) state[pair.Key] = pair.Value;
            if (overrides != null) foreach (var pair in overrides) state[pair.Key] = pair.Value;
            var snapshot = new QuestDirectorRuntimeSnapshot(definition.Id, definition.Version, currentStep, status,
                state, new Dictionary<string, int>());
            var replacement = new QuestDirectorRuntimeState(definition, snapshot, owner: player);
            QuestDirectorPersistenceService.SaveTestingState(player, replacement);
            if (QuestDirectorNpcBehaviorService.TryGetRuntime(player, definition.Id, out var old))
            {
                old.ScheduledActions.Clear();
                QuestDirectorNpcBehaviorService.Detach(player, old);
            }
            return status == QuestDirectorRuntimeStatus.Active
                ? QuestDirectorRegistry.RestoreRuntime(definition, snapshot, player) : replacement;
        }
    }
}
