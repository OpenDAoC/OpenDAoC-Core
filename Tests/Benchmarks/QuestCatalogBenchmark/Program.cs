using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;

// Measures RewardQuestBase.CheckQuestQualification, the per-template check that
// GetQuests.CanOfferQuestToPlayer runs over every catalog entry on a /quests/catalog miss and
// that NPC quest indicators run on the game loop. No server or database is started: templates
// are real RewardQuestTemplate instances and the player is a real GamePlayer whose quest
// collections are filled through AddFinishedQuest. Reflection is used only during setup.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int samples = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 15;

foreach (int finished in new[] { 0, 50, 500 })
{
    GamePlayer player = Fixture.Player(finished, out string[] finishedNames);

    // Single template checks: no dependency, and 1-3 dependencies that the player has finished
    // (taken from the end of the finished list, the worst case for a linear scan).
    foreach (int deps in new[] { 0, 1, 2, 3 })
    {
        string dependency = Fixture.Dependency(finishedNames, deps, finishedNames.Length - 1);
        RewardQuestTemplate template = Fixture.Template(900_000 + deps, "Benchmark template " + deps, dependency);
        bool expected = deps == 0 || finished > 0;
        RewardQuestTemplate[] one = { template };
        Measure("QuestQualification", deps == 0 ? "no-deps" : $"{deps}-deps", finished, "ns/op", 1,
            Math.Clamp(2_000_000 / Math.Max(1, finished * Math.Max(1, deps)), 2_000, 200_000),
            player, one, expected ? 1 : 0);
    }

    // Catalog sweep: 2000 templates, one in four with 1-3 dependencies on finished quests
    // (or on unknown names when the player has finished nothing), as CanOfferQuestToPlayer does.
    var catalog = new RewardQuestTemplate[2000];
    int expectedQualified = 0;
    var rng = new Random(1234);
    for (int i = 0; i < catalog.Length; i++)
    {
        int deps = i % 4 == 0 ? 1 + i / 4 % 3 : 0;
        string dependency = Fixture.Dependency(finishedNames, deps, finishedNames.Length == 0 ? 0 : rng.Next(finishedNames.Length));
        catalog[i] = Fixture.Template(1_000_000 + i, "Catalog template " + i, dependency);
        if (deps == 0 || finished > 0) expectedQualified++;
    }
    Measure("CatalogQualificationSweep", "2000-templates", finished, "us/op", 2000,
        finished >= 500 ? 20 : 100, player, catalog, expectedQualified);
}

void Measure(string bench, string scenario, int param, string unit, int perOp, int ops,
    GamePlayer player, RewardQuestTemplate[] templates, int expectedPerOp)
{
    long Run()
    {
        long qualified = 0;
        for (int op = 0; op < ops; op++)
            for (int i = 0; i < templates.Length; i++)
                if (templates[i].CheckQuestQualification(null, player))
                    qualified++;
        return qualified;
    }

    long expected = (long)expectedPerOp * ops;
    long warmupStart = Stopwatch.GetTimestamp();
    int warmups = 0;
    do
    {
        if (Run() != expected) throw new InvalidOperationException($"Wrong result in {bench}/{scenario}/{param}.");
        warmups++;
    }
    while (warmups < 3 || Stopwatch.GetElapsedTime(warmupStart).TotalMilliseconds < 200);

    double scale = unit == "us/op" ? 1_000.0 : 1.0;
    var values = new double[samples];
    long bytes = 0;
    for (int s = 0; s < samples; s++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        long result = Run();
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        bytes += GC.GetAllocatedBytesForCurrentThread() - before;
        if (result != expected) throw new InvalidOperationException($"Wrong result in {bench}/{scenario}/{param}.");
        values[s] = Math.Round(ns / ops / scale, 3);
    }

    Console.WriteLine(JsonSerializer.Serialize(new
    {
        bench,
        @case = scenario,
        param,
        unit,
        samples = values,
        bytesPerOp = Math.Round(bytes / (double)samples / ops, 1)
    }));
}

static class Fixture
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static GamePlayer Player(int finishedCount, out string[] finishedNames)
    {
        var player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        // Field initialisers do not run on an uninitialised object, so create the quest
        // bookkeeping collections by shape. String-keyed indexes get a case-insensitive comparer;
        // every key used here is unique regardless of case.
        foreach (FieldInfo field in typeof(GamePlayer).GetFields(Instance | BindingFlags.DeclaredOnly))
        {
            if (!(field.Name.StartsWith("_quest") || field.Name.StartsWith("_finished") || field.Name.StartsWith("_active") || field.Name.StartsWith("_staticEncounter")))
                continue;
            if (field.GetValue(player) != null) continue;
            Type type = field.FieldType;
            object? value = null;
            if (type == typeof(System.Threading.Lock))
                value = new System.Threading.Lock();
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>) && type.GetGenericArguments()[0] == typeof(string))
                value = Activator.CreateInstance(type, StringComparer.OrdinalIgnoreCase);
            else if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null)
                value = Activator.CreateInstance(type);
            if (value != null) field.SetValue(player, value);
        }
        typeof(GameObject).GetField("m_level", Instance)!.SetValue(player, (byte)50);

        finishedNames = new string[finishedCount];
        for (int i = 0; i < finishedCount; i++)
        {
            // Realistic lore-quest style names; several share a length so comparisons do real work.
            string name = $"Albion Lore {i:D4} The Stones Remember";
            finishedNames[i] = name;
            var definition = new DBRewardQuest
            {
                ID = 500_000 + i,
                UUID = $"bench-finished-{i}",
                Name = name,
                StartObject = "{}",
                MinLevel = 1,
                MaxLevel = 50,
                MaxCount = 1
            };
            var progress = (PlayerRewardQuestProgress)RuntimeHelpers.GetUninitializedObject(typeof(PlayerRewardQuestProgress));
            typeof(RewardQuestBase).GetField("m_dataQuest", Instance)!.SetValue(progress, definition);
            typeof(RewardQuestBase).GetField("m_questID", Instance)!.SetValue(progress, definition.ID);
            typeof(RewardQuestBase).GetField("m_name", Instance)!.SetValue(progress, name);
            typeof(RewardQuestBase).GetField("m_charQuest", Instance)!.SetValue(progress, new DbCharacterXRewardQuest { Count = 1, Step = 0 });
            player.AddFinishedQuest(progress);
        }
        return player;
    }

    // Dependencies are written in a different case from the finished names, as authored data does.
    public static string Dependency(string[] finishedNames, int deps, int start)
    {
        if (deps == 0) return "";
        var parts = new string[deps];
        for (int d = 0; d < deps; d++)
            parts[d] = finishedNames.Length == 0
                ? $"unknown quest {d}"
                : finishedNames[((start - d * 7) % finishedNames.Length + finishedNames.Length) % finishedNames.Length].ToLowerInvariant();
        return string.Join("|", parts);
    }

    public static RewardQuestTemplate Template(int id, string name, string dependency)
    {
        var definition = new DBRewardQuest
        {
            ID = id,
            UUID = $"bench-template-{id}",
            Name = name,
            StartObject = "{}",
            MinLevel = 1,
            MaxLevel = 50,
            MaxCount = 1,
            QuestDependency = dependency
        };
        var template = (RewardQuestTemplate)Activator.CreateInstance(
            typeof(RewardQuestTemplate), Instance, null,
            new object[] { definition, new List<DBRewardQuestStep>(), typeof(PlayerRewardQuestProgress) }, null)!;
        if (template.Goals.Count == 0)
            template.Goals.Add(new DQRQuestGoal(new DBRewardQuestStep { ID = 1, InteractInternalIDs = "" },
                template, "Benchmark step", DQRQuestGoal.GoalType.Kill, 0, 1, null, "Benchmark target"));
        return template;
    }
}
