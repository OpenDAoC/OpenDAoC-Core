using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Blackthorn.GameLab;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.Events;
using DOL.GS;

// Drives the real Quest Director kill path (EnemyKilled -> player inbox -> QuestDirectorEventService
// drain -> Progress -> QuestDirectorPersistenceService.Save) inside a GameLab world, and counts the
// DbCharacterXQuestDirector writes that reach IObjectDatabase. The in-memory database has no network
// round trip, so us/op covers serialization + bookkeeping only; saves/1000 events is the DB-relevant metric.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int samples = args.Length > 0 ? int.Parse(args[0]) : 5;
const int Events = 1000;
const string Bench = "QuestDirectorFlush";
const double PlayerSaveIntervalMs = 10 * 60 * 1000;

// Keep stdout to JSON lines only: logger initialization prints a banner.
TextWriter stdout = Console.Out;
Console.SetOut(TextWriter.Null);
using GameLabWorld game = GameLab.Start(options => options.WithSeed(712));
Console.SetOut(stdout);
CountingDatabase database = CountingDatabase.Install();
double tickMs = GameLoop.TickDuration;
TimeSpan tick = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(tickMs)));
Console.Error.WriteLine($"# {Environment.Version}; CPUs={Environment.ProcessorCount}; tick={tick.TotalMilliseconds}ms; samples={samples}");

Scenario[] scenarios =
{
    new("kills-per-tick", 1, KillsPerTick: 1, GapTicks: 1, KillsPerStep: 0, Timed: true),
    new("kills-per-tick", 10, KillsPerTick: 10, GapTicks: 1, KillsPerStep: 0, Timed: true),
    new("mixed-step-completion", 2, KillsPerTick: 1, GapTicks: 1, KillsPerStep: 2, Timed: true),
    new("mixed-step-completion", 5, KillsPerTick: 1, GapTicks: 1, KillsPerStep: 5, Timed: true),
    new("mixed-step-completion", 20, KillsPerTick: 1, GapTicks: 1, KillsPerStep: 20, Timed: true),
    // Sparse kills: one kill every N ticks (30 ticks ~= 1 s). Idle ticks dominate wall time, so only saves are reported.
    new("kill-every-n-ticks", 30, KillsPerTick: 1, GapTicks: 30, KillsPerStep: 0, Timed: false),
    new("kill-every-n-ticks", 300, KillsPerTick: 1, GapTicks: 300, KillsPerStep: 0, Timed: false),
};

int sequence = 0;
foreach (Scenario scenario in scenarios)
{
    QuestDirectorDefinition definition = Definition(scenario.KillsPerStep);
    Run(scenario, definition); // Warm up JIT, serializer metadata and the region.
    double[] saves = new double[samples];
    double[] micros = new double[samples];
    double bytes = 0;
    for (int sample = 0; sample < samples; sample++)
    {
        (int written, double elapsedUs, long allocated) = Run(scenario, definition);
        saves[sample] = written * 1000.0 / Events;
        micros[sample] = elapsedUs / Events;
        bytes += (double)allocated / Events;
    }
    Emit(scenario.Case + ".saves", scenario.Param, "saves/1000 events", saves, null);
    if (scenario.Timed) Emit(scenario.Case + ".time", scenario.Param, "us/op", micros, Math.Round(bytes / samples, 1));
}
game.ShouldHaveNoErrors();

(int Saves, double ElapsedUs, long Allocated) Run(Scenario scenario, QuestDirectorDefinition definition)
{
    int id = ++sequence;
    GameLabPlayer player = game.SpawnPlayer($"Flush Bench {id}");
    GameNPC target = game.SpawnNpc(() => new GameNPC { InternalID = "bench-target" }, $"Bench Target {id}", player).Value;
    QuestDirectorRuntimeState runtime = new(definition, owner: player.Value);
    QuestDirectorNpcBehaviorService.Attach(player.Value, runtime);
    EnemyKilledEventArgs killed = new(target);
    game.AdvanceBy(tick);

    database.Reset(player.Value.DBCharacter.ObjectId);
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
    long start = Stopwatch.GetTimestamp();
    double sinceSaveMs = 0;
    for (int sent = 0; sent < Events;)
    {
        for (int i = 0; i < scenario.KillsPerTick && sent < Events; i++, sent++)
            GameEventMgr.Notify(GameLivingEvent.EnemyKilled, player.Value, killed);
        game.AdvanceBy(tick * scenario.GapTicks);
        // Model the periodic world save (DBAutosaveInterval, 10 minutes) of game time.
        sinceSaveMs += tick.TotalMilliseconds * scenario.GapTicks;
        if (sinceSaveMs >= PlayerSaveIntervalMs)
        {
            sinceSaveMs = 0;
            player.Value.SaveIntoDatabase();
        }
    }
    double elapsedUs = Stopwatch.GetElapsedTime(start).TotalMilliseconds * 1000.0;
    long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

    // Let any deferred write land via the player save (counted, not timed), then prove nothing was lost.
    game.AdvanceBy(TimeSpan.FromSeconds(65));
    player.Value.SaveIntoDatabase();
    int written = database.QuestRowWrites;
    QuestDirectorRuntimeSnapshot snapshot = runtime.CreateSnapshot();
    DbCharacterXQuestDirector row = database.LastRow ?? throw new InvalidOperationException("No Quest Director row was written.");
    Dictionary<string, int> persisted = JsonSerializer.Deserialize<Dictionary<string, int>>(row.ProgressJson) ?? new();
    int expected = scenario.KillsPerStep == 0 ? Events : scenario.KillsPerStep;
    string lastStep = scenario.KillsPerStep == 0 ? "s0" : $"s{Events / scenario.KillsPerStep - 1}";
    if (!string.Equals(row.CurrentStepId, snapshot.CurrentStepId, StringComparison.Ordinal) ||
        !persisted.TryGetValue(lastStep + ":0", out int value) || value != expected ||
        snapshot.ObjectiveProgress[lastStep + ":0"] != expected)
        throw new InvalidOperationException($"Persisted progress diverged: step={row.CurrentStepId}/{snapshot.CurrentStepId} json={row.ProgressJson}");

    QuestDirectorNpcBehaviorService.Detach(player.Value, runtime);
    return (written, elapsedUs, allocated);
}

static QuestDirectorDefinition Definition(int killsPerStep)
{
    StringBuilder steps = new();
    if (killsPerStep == 0)
        steps.Append("""<step id="s0"><description>Kill</description><objectives><kill mobId="bench-target" count="1000000" /></objectives></step>""");
    else
    {
        for (int i = 0; i < Events / killsPerStep; i++)
            steps.Append($"""<step id="s{i}"><description>Kill {i}</description><objectives><kill mobId="bench-target" count="{killsPerStep}" /></objectives></step>""");
        // A trailing step keeps the quest active so every sample measures progression, not completion.
        steps.Append("""<step id="tail"><description>Tail</description><objectives><kill mobId="never-spawned" /></objectives></step>""");
    }
    return QuestDirectorXmlLoader.Parse($"""
        <quest id="flush-bench-{killsPerStep}" version="1" name="Flush benchmark" startNpcId="giver">
          <summary>Benchmark</summary><story>Benchmark</story>
          <steps>{steps}</steps>
        </quest>
        """);
}

static void Emit(string name, int param, string unit, double[] samples, double? bytesPerOp) =>
    Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["bench"] = Bench,
        ["case"] = name,
        ["param"] = param,
        ["unit"] = unit,
        ["samples"] = samples.Select(value => Math.Round(value, 3)).ToArray(),
        ["bytesPerOp"] = bytesPerOp
    }));

sealed record Scenario(string Case, int Param, int KillsPerTick, int GapTicks, int KillsPerStep, bool Timed);

/// <summary>Forwards every IObjectDatabase call and counts Quest Director row writes.</summary>
public class CountingDatabase : DispatchProxy
{
    private IObjectDatabase _inner = null!;
    private string _characterId = string.Empty;
    public int QuestRowWrites;
    public DbCharacterXQuestDirector? LastRow;

    public static CountingDatabase Install()
    {
        FieldInfo field = typeof(DOL.GS.GameServer).GetField("m_database", BindingFlags.Instance | BindingFlags.NonPublic)!;
        IObjectDatabase inner = (IObjectDatabase)field.GetValue(DOL.GS.GameServer.Instance)!;
        IObjectDatabase proxy = Create<IObjectDatabase, CountingDatabase>();
        CountingDatabase counter = (CountingDatabase)(object)proxy;
        counter._inner = inner;
        field.SetValue(DOL.GS.GameServer.Instance, proxy);
        return counter;
    }

    public void Reset(string characterId)
    {
        _characterId = characterId;
        Interlocked.Exchange(ref QuestRowWrites, 0);
        LastRow = null;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name is "AddObject" or "SaveObject" && args is { Length: 1 } &&
            args[0] is DbCharacterXQuestDirector row && row.CharacterId == _characterId)
        {
            Interlocked.Increment(ref QuestRowWrites);
            LastRow = row;
        }
        try { return targetMethod.Invoke(_inner, args); }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Throw(ex.InnerException);
            throw;
        }
    }
}
