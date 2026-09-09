using System.Diagnostics;
using Blackthorn.GameLab;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;
using Xunit.Abstractions;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
[Trait("Category", "Performance")]
public sealed class DirectorPerformanceGameLabTests(ITestOutputHelper output)
{
    private const int PlayerCount = 32;
    private const int SignalsPerPlayer = 100;

    [Fact]
    public void Quest_director_processes_bursty_parallel_kill_notifications_in_one_tick()
    {
        int workers = Math.Min(8, Math.Max(2, Environment.ProcessorCount));
        using GameLabWorld game = GameLabWorld.Start(new GameLabOptions()
            .WithSeed(695)
            .WithGameLoopWorkers(workers));
        GameLabPlayer[] players = new GameLabPlayer[PlayerCount];
        QuestDirectorRuntimeState[] runtimes = new QuestDirectorRuntimeState[PlayerCount];
        GameNPC[] targets = new GameNPC[PlayerCount];
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse($"""
            <quest id="gamelab-director-perf" version="1" name="Director performance" startNpcId="giver">
              <summary>GameLab performance workload</summary><story>GameLab performance workload</story>
              <steps><step id="kills"><description>Kill targets</description>
                <objectives><kill mobId="perf-target" count="{SignalsPerPlayer + 1}" /></objectives>
              </step></steps>
            </quest>
            """);

        for (int i = 0; i < PlayerCount; i++)
        {
            players[i] = game.SpawnPlayer($"Director Player {i}");
            runtimes[i] = new QuestDirectorRuntimeState(definition, owner: players[i].Value);
            QuestDirectorNpcBehaviorService.Attach(players[i].Value, runtimes[i]);
            targets[i] = game.SpawnNpc(() => new GameNPC { InternalID = "perf-target" }, $"Director Target {i}", players[i]).Value;
        }

        // Warm every event route and compiled objective index outside the measurement.
        for (int i = 0; i < PlayerCount; i++)
            GameEventMgr.Notify(GameLivingEvent.EnemyKilled, players[i].Value, new EnemyKilledEventArgs(targets[i]));
        game.AdvanceBy(TimeSpan.FromMilliseconds(1));

        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        Stopwatch stopwatch = Stopwatch.StartNew();
        Parallel.For(0, PlayerCount, playerIndex =>
        {
            GamePlayer player = players[playerIndex].Value;
            EnemyKilledEventArgs args = new(targets[playerIndex]);
            for (int signal = 0; signal < SignalsPerPlayer; signal++)
                GameEventMgr.Notify(GameLivingEvent.EnemyKilled, player, args);
        });
        long enqueueMicroseconds = stopwatch.ElapsedTicks * 1_000_000 / Stopwatch.Frequency;
        game.AdvanceBy(TimeSpan.FromMilliseconds(1));
        stopwatch.Stop();
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        int totalSignals = PlayerCount * SignalsPerPlayer;

        for (int i = 0; i < PlayerCount; i++)
            Assert.Equal(SignalsPerPlayer + 1, runtimes[i].CreateSnapshot().ObjectiveProgress["kills:0"]);
        game.ShouldHaveNoErrors();

        output.WriteLine(
            "DIRECTOR_PERF workers={0} players={1} signals={2} enqueue_us={3} total_us={4} signals_per_sec={5:F0} allocated_bytes={6} bytes_per_signal={7:F1}",
            workers, PlayerCount, totalSignals, enqueueMicroseconds,
            stopwatch.ElapsedTicks * 1_000_000 / Stopwatch.Frequency,
            totalSignals / stopwatch.Elapsed.TotalSeconds,
            allocated,
            (double)allocated / totalSignals);
    }

    [Fact]
    public void Npc_director_scales_across_independent_world_owners()
    {
        const int npcCount = 32;
        const int whispersPerNpc = 10_000;
        using GameLabWorld game = GameLabWorld.Start(seed: 695);
        GameLabPlayer player = game.SpawnPlayer("NPC Director Driver");
        NpcDirectorDefinition definition = new()
        {
            Id = "gamelab-npc-director-perf",
            Events = new[]
            {
                new NpcDirectorEventDefinition
                {
                    Type = NpcDirectorEventType.Whisper,
                    Phrase = "advance",
                    Actions = new[]
                    {
                        new NpcDirectorActionDefinition
                        {
                            Type = NpcDirectorActionType.SetState,
                            Target = "phase",
                            Value = "active"
                        }
                    }
                }
            }
        };
        NpcDirectorBrain[] brains = new NpcDirectorBrain[npcCount];
        for (int i = 0; i < npcCount; i++)
        {
            brains[i] = new NpcDirectorBrain(definition);
            game.SpawnNpc(() => new GameNPC(brains[i]), $"Director NPC {i}", player);
            brains[i].HandleWhisper(player.Value, "advance");
        }

        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        Stopwatch stopwatch = Stopwatch.StartNew();
        Parallel.For(0, npcCount, npcIndex =>
        {
            NpcDirectorBrain brain = brains[npcIndex];
            for (int whisper = 0; whisper < whispersPerNpc; whisper++)
                brain.HandleWhisper(player.Value, "advance");
        });
        stopwatch.Stop();
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        int totalWhispers = npcCount * whispersPerNpc;

        game.ShouldHaveNoErrors();
        output.WriteLine(
            "NPC_DIRECTOR_PERF npcs={0} whispers={1} total_us={2} whispers_per_sec={3:F0} allocated_bytes={4} bytes_per_whisper={5:F2}",
            npcCount, totalWhispers,
            stopwatch.ElapsedTicks * 1_000_000 / Stopwatch.Frequency,
            totalWhispers / stopwatch.Elapsed.TotalSeconds,
            allocated,
            (double)allocated / totalWhispers);
    }
}
