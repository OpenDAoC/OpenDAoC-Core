using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using DOL.GS;
using DOL.GS.Quests;
using QuestIndicatorBenchmark;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.WriteLine($"# {RuntimeInformation.FrameworkDescription}; {RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}; CPUs={Environment.ProcessorCount}");
Console.WriteLine("quests,goals,scenario,calls,min_ns,median_ns,p95_ns,bytes_per_call,checksum");
const int calls = 32_768; // 512 sweeps over 64 nearby NPCs.
const int samples = 11;
foreach (int count in new[] { 1, 8, 20 })
foreach (int goals in new[] { 1, 8, 32 })
foreach (string scenario in new[] { "no-match", "last-goal-match", "completed-match" })
{
    var quests = new PlayerRewardQuestProgress[count];
    for (int i = 0; i < count; i++)
        quests[i] = QuestIndicatorFixture.Quest<PlayerRewardQuestProgress>();
    var player = QuestIndicatorFixture.Player(quests);
    var npcs = new GameNPC[64];
    for (int i = 0; i < npcs.Length; i++)
        npcs[i] = QuestIndicatorFixture.Npc($"npc-{i}");
    for (int q = 0; q < count; q++)
    {
        var quest = quests[q];
        // Bind directly during fixture setup: the public setter expects a server-loaded DbQuest.
        // Keeping the real player reference includes Current property lookups/allocations.
        typeof(AbstractQuest).GetField("m_questPlayer",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(quest, player);
        for (int g = 0; g < goals; g++)
        {
            // Descending input with tied indexes exercises stable sorting on the baseline.
            var goal = QuestIndicatorFixture.Goal(quest, g + 1, (goals - g) / 2,
                scenario == "completed-match");
            if (quest.CurrentGoal == null || goal.GoalIndex >= quest.CurrentGoal.GoalIndex)
                quest.CurrentGoal = goal;
        }
        if (q == count - 1)
        {
            if (scenario == "last-goal-match")
                QuestIndicatorFixture.EnableBaseEligibility(quest.CurrentGoal, quest);
            if (scenario == "completed-match")
                quest.FinisherInternalIDs.Add("npc-63");
        }
    }

    // Independent expected answers, checked before timing and on every measured batch.
    for (int i = 0; i < 64; i++)
    {
        bool expected = scenario == "last-goal-match" || scenario == "completed-match" && i == 63;
        if (player.HasQuestToFinishAt(npcs[i]) != expected)
            throw new InvalidOperationException($"Incorrect result: {count}/{goals}/{scenario}/{i}");
    }
    for (int warmup = 0; warmup < 5; warmup++)
        Run(player, npcs, calls);
    var ns = new double[samples];
    long bytes = 0, checksum = 0;
    for (int sample = 0; sample < samples; sample++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        long result = Run(player, npcs, calls);
        long elapsed = Stopwatch.GetTimestamp() - start;
        bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
        ns[sample] = elapsed * (1_000_000_000.0 / Stopwatch.Frequency) / calls;
        long expected = scenario == "last-goal-match" ? calls : scenario == "completed-match" ? calls / 64 : 0;
        if (result != expected)
            throw new InvalidOperationException("Measured checksum mismatch");
        checksum += result;
    }
    Array.Sort(ns);
    Console.WriteLine($"{count},{goals},{scenario},{calls},{ns[0]:F2},{ns[samples / 2]:F2},{ns[(int)Math.Ceiling(samples * .95) - 1]:F2},{bytes / (double)(calls * samples):F2},{checksum}");
}

static long Run(GamePlayer player, GameNPC[] npcs, int count)
{
    long checksum = 0;
    for (int i = 0; i < count; i++)
        if (player.HasQuestToFinishAt(npcs[i & 63]))
            checksum++;
    return checksum;
}
