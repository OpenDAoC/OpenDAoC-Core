using System;
using System.Collections.Generic;
using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;

namespace DOL.GS;

public sealed record ItemQuestRewardSource(string QuestId, string QuestName);

/// <summary>Public acquisition sources from accepted live quests, never intermediate quest props.</summary>
public static class ItemDatabaseRewardSources
{
    public static IReadOnlyDictionary<string, IReadOnlyList<ItemQuestRewardSource>> Build(
        IEnumerable<QuestDirectorDefinition> definitions)
    {
        Dictionary<string, List<ItemQuestRewardSource>> collected = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition quest in definitions)
        {
            if (quest.Visibility != DirectorVisibility.Live) continue;
            foreach (QuestDirectorRewardItem reward in quest.Rewards.Items)
            {
                if (reward.Count <= 0 || string.IsNullOrWhiteSpace(reward.ItemId)) continue;
                if (!collected.TryGetValue(reward.ItemId, out var sources))
                    collected[reward.ItemId] = sources = new();
                bool exists = false;
                foreach (ItemQuestRewardSource source in sources)
                    if (string.Equals(source.QuestId, quest.Id, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                if (!exists) sources.Add(new(quest.Id, quest.Name));
            }
        }
        Dictionary<string, IReadOnlyList<ItemQuestRewardSource>> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in collected) result[pair.Key] = pair.Value.ToArray();
        return result;
    }
}
