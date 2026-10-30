using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS.Quests
{
    // Built with the reward snapshot, then only read. UUID rows must never fall back to QuestID.
    public sealed class QuestRewardIndex
    {
        private readonly Dictionary<int, List<(int Order, DBRewardQuestReward Reward)>> _byId = new();
        private readonly Dictionary<string, List<(int Order, DBRewardQuestReward Reward)>> _byCode = new(StringComparer.Ordinal);

        public QuestRewardIndex(IReadOnlyList<DBRewardQuestReward> rewards)
        {
            for (int i = 0; i < rewards.Count; i++)
            {
                DBRewardQuestReward reward = rewards[i];
                if (reward == null) continue;
                List<(int Order, DBRewardQuestReward Reward)> bucket;
                if (string.IsNullOrWhiteSpace(reward.DataQuestCode))
                {
                    if (!_byId.TryGetValue(reward.QuestID, out bucket))
                        _byId.Add(reward.QuestID, bucket = new());
                }
                else if (!_byCode.TryGetValue(reward.DataQuestCode, out bucket))
                    _byCode.Add(reward.DataQuestCode, bucket = new());
                bucket.Add((i, reward));
            }
        }

        public IReadOnlyList<DBRewardQuestReward> GetRewards(int questId, string questCode)
        {
            _byId.TryGetValue(questId, out var byId);
            List<(int Order, DBRewardQuestReward Reward)> byCode = null;
            if (questCode != null) _byCode.TryGetValue(questCode, out byCode);
            int idCount = byId?.Count ?? 0, codeCount = byCode?.Count ?? 0;
            if (idCount + codeCount == 0) return Array.Empty<DBRewardQuestReward>();
            var result = new DBRewardQuestReward[idCount + codeCount];
            int id = 0, code = 0;
            // Preserve source order even when legacy IDs and UUIDs are interleaved.
            for (int i = 0; i < result.Length; i++)
                result[i] = code >= codeCount || (id < idCount && byId[id].Order < byCode[code].Order)
                    ? byId[id++].Reward : byCode[code++].Reward;
            return result;
        }
    }
}
