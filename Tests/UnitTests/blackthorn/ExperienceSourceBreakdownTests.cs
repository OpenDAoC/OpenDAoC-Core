using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Blackthorn.GS.Experience;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using Xunit;

namespace Blackthorn.UnitTests;

public sealed class ExperienceSourceBreakdownTests
{
    private static readonly string[] Sources = ["npc", "quest", "exploration", "Quest", "firstKill"];
    private static readonly string[] Cons = ["greys", "greens", "blues", "yellows", "oranges", "reds", "purples"];
    private static readonly string[] Names = ["Bob", "alice", "Zed", "bob", "Mira", "Kael", "ALICE"];
    private static readonly int[] IntervalSeconds = [3, 12, 25, 45, 90, 200, 400, 0];

    private const string LegacyBreakdown =
        """{"total":500,"sources":{"NPC":400,"quest":100},"groupSize":{"1":500},"unknownField":[1,2],"mobCons":{"1":{"blues":2}}}""";

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("{}")]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData(LegacyBreakdown)]
    public void InPlaceUpdatesSerializeExactlyLikeParsingAndSerializingEveryGain(string initial)
    {
        // The old code parsed the stored JSON, applied one gain and serialized it again on every XP gain.
        // Writing the read value back drops the parsed copy, so the next gain does exactly that.
        DBPlayerSettings roundTrip = new() { ExperienceSourceDataThisLevel = initial };
        DBPlayerSettings readEveryGain = new() { ExperienceSourceDataThisLevel = initial };
        DBPlayerSettings readAtEnd = new() { ExperienceSourceDataThisLevel = initial };

        List<ExperienceSourceGain> gains = BuildGains(400);
        for (int i = 0; i < gains.Count; i++)
        {
            roundTrip.RecordExperienceSource(gains[i]);
            roundTrip.ExperienceSourceDataThisLevel = roundTrip.ExperienceSourceDataThisLevel;

            readEveryGain.RecordExperienceSource(gains[i]);
            readAtEnd.RecordExperienceSource(gains[i]);

            Assert.Equal(roundTrip.ExperienceSourceDataThisLevel, readEveryGain.ExperienceSourceDataThisLevel);
        }

        Assert.Equal(roundTrip.ExperienceSourceDataThisLevel, readAtEnd.ExperienceSourceDataThisLevel);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SettingTheJsonDiscardsTheParsedBreakdown()
    {
        DBPlayerSettings settings = new();
        settings.RecordExperienceSource(Gain("quest", 100));

        settings.ExperienceSourceDataThisLevel = "{}";
        settings.RecordExperienceSource(Gain("quest", 7));

        using JsonDocument document = JsonDocument.Parse(settings.ExperienceSourceDataThisLevel);
        Assert.Equal(7, document.RootElement.GetProperty("total").GetInt64());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DatabaseSnapshotStillSeesUnreadGainsAsChanged()
    {
        DataTableHandler tableHandler = new(typeof(DBPlayerSettings));
        DBPlayerSettings settings = new();
        settings.RecordExperienceSource(Gain("quest", 100));
        _ = settings.ExperienceSourceDataThisLevel; // what a save reads
        settings.TakeSnapshot();

        settings.RecordExperienceSource(Gain("quest", 5));

        Assert.Contains(settings.GetDirtyBindings(tableHandler),
            binding => binding.ColumnName == nameof(DBPlayerSettings.ExperienceSourceDataThisLevel));
        using JsonDocument document = JsonDocument.Parse(settings.ExperienceSourceDataThisLevel);
        Assert.Equal(105, document.RootElement.GetProperty("total").GetInt64());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PlayerRecordsGroupContributorsAndMemberNamesInStableOrder()
    {
        TrackingPlayer hero = TrackingPlayer.Create("Hero", "id-c");
        TrackingPlayer zed = TrackingPlayer.Create("zed", "id-b");
        TrackingPlayer amy = TrackingPlayer.Create("Amy", "id-a");
        TrackingPlayer amyAgain = TrackingPlayer.Create("amy ", "id-a");
        TrackingPlayer bob = TrackingPlayer.Create("Bob", "id-d");
        TrackingPlayer outsider = TrackingPlayer.Create("Outsider", "id-0");

        Group group = (Group)RuntimeHelpers.GetUninitializedObject(typeof(Group));
        List<GameLiving> members = [hero, zed, amy, amyAgain, bob];
        SetField(typeof(Group), group, "_groupMembers", members);
        SetField(typeof(Group), group, "_groupMembersLock", new Lock());
        foreach (GameLiving member in members)
            member.Group = group;

        bob.ObjectState = GameObject.eObjectState.Inactive;

        GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetField(typeof(GameLiving), npc, "m_xpGainers", new Dictionary<GameLiving, double>
        {
            [zed] = 1, [hero] = 1, [outsider] = 1, [amyAgain] = 1, [bob] = 1, [amy] = 1
        });

        DBPlayerSettings settings = new();
        hero.Settings = settings;
        hero.Record(eXPSource.NPC, 1000, new GainedExperienceEventArgs(npc, 1000, 0, 0, 0, 0, 0, false, false, eXPSource.NPC));

        using JsonDocument document = JsonDocument.Parse(settings.ExperienceSourceDataThisLevel);
        JsonElement root = document.RootElement;
        Assert.Equal(["Amy", "Bob", "zed"], root.GetProperty("groupMemberNames").EnumerateObject().Select(p => p.Name));
        Assert.Equal(1000, root.GetProperty("groupSize").GetProperty("3").GetInt64());
        JsonElement bucket = root.GetProperty("killPace").GetProperty("byGroupSize").GetProperty("3");
        Assert.Equal("id-a|id-b|id-c", bucket.GetProperty("lastGroupSignature").GetString());
        Assert.Equal(1, root.GetProperty("mobCons").GetProperty("3").GetProperty("yellows").GetInt64());
        Assert.True(settings.Dirty);
    }

    private static List<ExperienceSourceGain> BuildGains(int count)
    {
        List<ExperienceSourceGain> gains = new(count);
        DateTime now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < count; i++)
        {
            now = now.AddSeconds(IntervalSeconds[i % IntervalSeconds.Length]).AddTicks(i * 7919);
            bool kill = i % 4 != 3;
            int effectiveGroupSize = 1 + i / 30 % 8;
            long experience = 500 + i * 37 % 900;
            long xpCharge = i % 5 == 0 ? Math.Min(experience, 120) : 0;
            string[] groupMemberNames = effectiveGroupSize == 1
                ? []
                : Names.Skip(i / 30 % Names.Length).Take(Math.Min(effectiveGroupSize - 1, 3)).ToArray();

            gains.Add(new ExperienceSourceGain
            {
                SourceName = kill ? "npc" : Sources[i % Sources.Length],
                Experience = experience,
                ExperienceWithoutXpCharge = experience - xpCharge,
                XpChargeExperience = xpCharge,
                GroupSize = effectiveGroupSize.ToString(),
                IsNpcKill = kill,
                MobCon = kill ? Cons[i % Cons.Length] : null,
                EffectiveGroupSize = effectiveGroupSize,
                GroupSignature = kill ? $"sig-{i / 45}" : null,
                ZoneId = kill && i % 11 != 0 ? (ushort)(100 + i / 60) : null,
                KillPaceExclusionReason = kill && i % 13 == 0 ? (i % 2 == 0 ? "named" : "summonedPet") : null,
                RecordedAtUtc = now,
                GroupMemberNames = groupMemberNames
            });
        }

        return gains;
    }

    private static ExperienceSourceGain Gain(string source, long experience) => new()
    {
        SourceName = source,
        Experience = experience,
        ExperienceWithoutXpCharge = experience,
        GroupSize = "1",
        RecordedAtUtc = DateTime.UtcNow
    };

    private static void SetField(Type type, object target, string name, object value)
    {
        FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(type.FullName, name);
        field.SetValue(target, value);
    }

    private sealed class TrackingPlayer : BTPlayer
    {
        // Never called: instances come from GetUninitializedObject so no client, database or world is needed.
        private TrackingPlayer() : base(null, null) { }

        public static TrackingPlayer Create(string name, string id)
        {
            var player = (TrackingPlayer)RuntimeHelpers.GetUninitializedObject(typeof(TrackingPlayer));
            SetField(typeof(GameObject), player, "m_name", name);
            SetField(typeof(GameObject), player, "m_InternalID", id);
            SetField(typeof(GameLiving), player, "<TempProperties>k__BackingField", new PropertyCollection());
            player.ObjectState = eObjectState.Active;
            return player;
        }

        public override int GetConLevel(GameObject compare) => 0;

        public void Record(eXPSource source, long experience, GainedExperienceEventArgs arguments)
            => RecordExperienceForCurrentLevel(source, experience, arguments);
    }
}
