using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DOL.Database;
using DOL.Events;
using DOL.GS;

namespace XpBreakdownBenchmark;

// Real BTPlayer/GameNPC/Group objects without starting a server or connecting to a database.
// Reflection is used only during setup, never in measured calls.
public sealed class XpFixture
{
    private const int PoolSize = 64;
    private const int KillsPerGroupComposition = 25;

    private readonly BenchPlayer _hero;
    private readonly BenchPlayer[] _pool = new BenchPlayer[PoolSize];
    private readonly Group _group;
    private readonly List<GameLiving> _groupMembers = new(8);
    private readonly GameNPC _npc;
    private readonly Dictionary<GameLiving, double> _xpGainers = new();
    private long _expectedTotal;
    private int _gains;

    public DBPlayerSettings Settings { get; }

    public XpFixture()
    {
        _hero = BenchPlayer.Create("Hero", "bench-hero");
        for (int i = 0; i < PoolSize; i++)
            _pool[i] = BenchPlayer.Create($"Member{i:00}", $"bench-member-{i:00}");

        _group = (Group)RuntimeHelpers.GetUninitializedObject(typeof(Group));
        SetField(typeof(Group), _group, "_groupMembers", _groupMembers);
        SetField(typeof(Group), _group, "_groupMembersLock", new Lock());

        _npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        SetField(typeof(GameLiving), _npc, "m_xpGainers", _xpGainers);
        SetField(typeof(GameLiving), _npc, "XpGainersLock", new Lock());

        Settings = new DBPlayerSettings { PlayerID = "bench-hero" };
        _hero.Settings = Settings;
    }

    // Replays earlier kills of the current level: the group changes every few dozen kills, so the
    // breakdown collects group sizes, mob cons, kill pace buckets and group member names.
    public void SeedPriorKills(int kills)
    {
        for (int i = 0; i < kills; i++)
        {
            int block = i / KillsPerGroupComposition;
            SetGroup(1 + block * 3 % 8, block * 5);
            _hero.BenchConLevel = i % 5 - 2;
            Kill(800 + i % 13);
            if (i % 10 == 9)
                Quest(300);
        }
    }

    public void UseTimedGroup(int size)
    {
        SetGroup(size, 0);
        _hero.BenchConLevel = 0;
    }

    public void Kill(long experience)
    {
        long xpCharge = _gains++ % 3 == 0 ? 50 : 0;
        var arguments = new GainedExperienceEventArgs(_npc, experience, 0, 0, 0, 0, 0, false, false, eXPSource.NPC, expXpChargeBonus: xpCharge);
        _hero.Record(eXPSource.NPC, arguments.ExpTotal, arguments);
        _expectedTotal += arguments.ExpTotal;
    }

    public void Quest(long experience)
    {
        var arguments = new GainedExperienceEventArgs(null, experience, 0, 0, 0, 0, 0, false, false, eXPSource.Quest);
        _hero.Record(eXPSource.Quest, arguments.ExpTotal, arguments);
        _expectedTotal += arguments.ExpTotal;
    }

    public void Verify()
    {
        using JsonDocument document = JsonDocument.Parse(Settings.ExperienceSourceDataThisLevel);
        long total = document.RootElement.GetProperty("total").GetInt64();
        if (total != _expectedTotal)
            throw new InvalidOperationException($"Breakdown total {total} does not match {_expectedTotal}.");
    }

    private void SetGroup(int size, int offset)
    {
        _groupMembers.Clear();
        _xpGainers.Clear();
        _xpGainers[_hero] = 1.0;

        if (size <= 1)
        {
            _hero.Group = null;
            return;
        }

        _hero.Group = _group;
        _groupMembers.Add(_hero);
        for (int k = 0; k < size - 1; k++)
        {
            BenchPlayer member = _pool[(offset + k) % PoolSize];
            member.Group = _group;
            _groupMembers.Add(member);
            _xpGainers[member] = 1.0;
        }
    }

    internal static void SetField(Type type, object target, string name, object? value)
    {
        FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(type.FullName, name);
        field.SetValue(target, value);
    }
}

public sealed class BenchPlayer : BTPlayer
{
    // Never called: instances come from GetUninitializedObject so no client, database or world is needed.
    private BenchPlayer() : base(null, null) { }

    public int BenchConLevel;

    public static BenchPlayer Create(string name, string id)
    {
        var player = (BenchPlayer)RuntimeHelpers.GetUninitializedObject(typeof(BenchPlayer));
        XpFixture.SetField(typeof(GameObject), player, "m_name", name);
        XpFixture.SetField(typeof(GameObject), player, "m_InternalID", id);
        XpFixture.SetField(typeof(GameLiving), player, "<TempProperties>k__BackingField", new PropertyCollection());
        player.ObjectState = eObjectState.Active;
        return player;
    }

    public override int GetConLevel(GameObject compare) => BenchConLevel;

    public void Record(eXPSource source, long experience, GainedExperienceEventArgs arguments)
        => RecordExperienceForCurrentLevel(source, experience, arguments);
}
