using System.Reflection;
using Blackthorn.GameLab;
using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class ConcurrentQuestKillTests
{
    private const int SimultaneousKillCount = 4;

    [Fact]
    public void Simultaneous_mob_kills_each_advance_quest_progress_once()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Quest Tester");
        GameLabNpc[] mobs = Enumerable.Range(1, SimultaneousKillCount)
            .Select(index => game.SpawnNpc(
                () => new GameNPC(),
                $"quest wolf {index}",
                near: player))
            .ToArray();
        ConcurrentKillQuest quest = CreateQuest(Assert.IsType<BTPlayer>(player.Value));
        ConcurrentKillStep step = Assert.IsType<ConcurrentKillStep>(quest.CurrentGoal);

        Exception?[] failures = new Exception?[mobs.Length];
        Thread[] kills = mobs
            .Select((mob, index) => new Thread(() =>
            {
                try
                {
                    step.OnKillMob(new EnemyKilledEventArgs(mob.Value));
                }
                catch (Exception exception)
                {
                    failures[index] = exception;
                }
            }))
            .ToArray();

        foreach (Thread kill in kills)
            kill.Start();
        foreach (Thread kill in kills)
            Assert.True(kill.Join(TimeSpan.FromSeconds(10)), "A simultaneous kill callback timed out.");

        Assert.All(failures, failure => Assert.Null(failure));
        Assert.Equal(SimultaneousKillCount, step.Current);
        Assert.Empty(game.Report.Errors);
    }

    private static ConcurrentKillQuest CreateQuest(BTPlayer player)
    {
        const int questId = 991_100;
        var definition = new DBRewardQuest
        {
            ID = questId,
            UUID = "gamelab-concurrent-kill-repro",
            Name = "Cull the Pack",
            StartObject = "{}",
            MinLevel = 1,
            MaxLevel = 50,
            MaxCount = 1
        };
        var template = (RewardQuestTemplate)Activator.CreateInstance(
            typeof(RewardQuestTemplate),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[]
            {
                definition,
                new List<DBRewardQuestStep>(),
                typeof(ConcurrentKillQuest)
            },
            culture: null)!;
        var characterQuest = new DbCharacterXRewardQuest(
            player.InternalID,
            questId,
            definition.UUID)
        {
            CustomPropertiesString = string.Empty
        };

        var quest = new ConcurrentKillQuest(player, characterQuest, template);
        player.CurrentRewardQuestProgress.Add(quest);
        return quest;
    }

    [QuestStep(typeof(ConcurrentKillStep), Order = 1)]
    public sealed class ConcurrentKillQuest(
        GamePlayer player,
        DbCharacterXRewardQuest characterQuest,
        RewardQuestTemplate template)
        : BlackthornQuest(player, characterQuest, template);

    public sealed class ConcurrentKillStep : BlackthornQuestStep
    {
        private readonly Barrier _simultaneousKills = new(SimultaneousKillCount);

        public ConcurrentKillStep(BTPlayer player, BlackthornQuest quest)
            : base(player, quest)
        {
            Target = SimultaneousKillCount;
            SuppressAdvanceMessage = true;
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (!args.Target.Name.StartsWith("quest wolf", StringComparison.Ordinal))
                return;

            if (!_simultaneousKills.SignalAndWait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("The simulated simultaneous kills did not rendezvous.");

            Quest.AdvanceQuestStep();
        }
    }
}
