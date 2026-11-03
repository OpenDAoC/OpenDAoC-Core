using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace Blackthorn.GS.Experience
{
    /// <summary>
    /// One XP gain as recorded into the per-level <see cref="ExperienceSourceBreakdown"/>.
    /// </summary>
    public readonly struct ExperienceSourceGain
    {
        public string SourceName { get; init; }
        public long Experience { get; init; }
        public long ExperienceWithoutXpCharge { get; init; }
        public long XpChargeExperience { get; init; }
        public string GroupSize { get; init; }

        // Set for NPC kills only.
        public bool IsNpcKill { get; init; }
        public string MobCon { get; init; }
        public int EffectiveGroupSize { get; init; }
        public string GroupSignature { get; init; }
        public ushort? ZoneId { get; init; }
        public string KillPaceExclusionReason { get; init; }
        public DateTime RecordedAtUtc { get; init; }

        public IReadOnlyList<string> GroupMemberNames { get; init; }
    }

    /// <summary>
    /// Per-level XP source breakdown stored as JSON in DBPlayerSettings.ExperienceSourceDataThisLevel
    /// and copied into DbTimeXLevel on level up.
    /// </summary>
    public sealed class ExperienceSourceBreakdown
    {
        [JsonProperty("total")]
        public long Total { get; set; }

        [JsonProperty("sources")]
        public Dictionary<string, long> Sources { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("groupSize")]
        public Dictionary<string, long> GroupSize { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("groupMemberNames")]
        public Dictionary<string, long> GroupMemberNames { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("mobCons")]
        public Dictionary<string, Dictionary<string, long>> MobCons { get; set; } = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("killPace")]
        public KillPaceBreakdown KillPace { get; set; } = new();

        public static ExperienceSourceBreakdown FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new ExperienceSourceBreakdown();

            try
            {
                ExperienceSourceBreakdown breakdown = JsonConvert.DeserializeObject<ExperienceSourceBreakdown>(json);
                breakdown ??= new ExperienceSourceBreakdown();
                breakdown.Sources ??= new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                breakdown.GroupSize ??= new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                breakdown.GroupMemberNames ??= new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                breakdown.MobCons ??= new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
                breakdown.KillPace ??= new KillPaceBreakdown();
                breakdown.KillPace.Normalize();
                return breakdown;
            }
            catch (JsonException)
            {
                return new ExperienceSourceBreakdown();
            }
        }

        public string ToJson()
        {
            return JsonConvert.SerializeObject(this);
        }

        public void Record(in ExperienceSourceGain gain)
        {
            Total += gain.Experience;
            Sources.TryGetValue(gain.SourceName, out long existing);
            Sources[gain.SourceName] = existing + gain.ExperienceWithoutXpCharge;

            if (gain.XpChargeExperience > 0)
            {
                Sources.TryGetValue(XpChargeExperienceSource.Name, out long existingXpCharge);
                Sources[XpChargeExperienceSource.Name] = existingXpCharge + gain.XpChargeExperience;
            }

            if (gain.IsNpcKill)
            {
                if (!MobCons.TryGetValue(gain.GroupSize, out Dictionary<string, long> groupMobCons))
                {
                    groupMobCons = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    MobCons[gain.GroupSize] = groupMobCons;
                }

                groupMobCons.TryGetValue(gain.MobCon, out long existingKills);
                groupMobCons[gain.MobCon] = existingKills + 1;

                if (gain.KillPaceExclusionReason == null)
                    KillPace.RecordKill(gain.EffectiveGroupSize, gain.MobCon, gain.ExperienceWithoutXpCharge, gain.RecordedAtUtc, gain.GroupSignature, gain.ZoneId);
                else
                    KillPace.RecordExcluded(gain.KillPaceExclusionReason);
            }

            GroupSize.TryGetValue(gain.GroupSize, out long existingForGroupSize);
            GroupSize[gain.GroupSize] = existingForGroupSize + gain.Experience;

            IReadOnlyList<string> groupMemberNames = gain.GroupMemberNames;
            if (groupMemberNames == null)
                return;

            for (int i = 0; i < groupMemberNames.Count; i++)
            {
                string groupMemberName = groupMemberNames[i];
                GroupMemberNames.TryGetValue(groupMemberName, out long existingForGroupMember);
                GroupMemberNames[groupMemberName] = existingForGroupMember + gain.Experience;
            }
        }
    }
}
