using System.Reflection;
using System.Text.Json;
using Blackthorn.GameLab;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.Events;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class QuestDirectorProgressPersistenceGameLabTests
{
    [Fact]
    public void Intermediate_kill_progress_is_saved_with_the_player_and_completions_save_immediately()
    {
        using GameLabWorld game = GameLabWorld.Start(new GameLabOptions().WithSeed(712));
        GameLabPlayer player = game.SpawnPlayer("Deferred Player");
        GameNPC target = game.SpawnNpc(() => new GameNPC { InternalID = "deferred-wolf" }, "Deferred Wolf", player).Value;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse("""
            <quest id="deferred-persistence" version="1" name="Deferred" startNpcId="giver">
              <summary>Test</summary><story>Test</story>
              <steps><step id="wolves"><description>Wolves</description><objectives><kill mobId="deferred-wolf" count="5" /></objectives></step>
              <step id="report"><description>Report</description><objectives><interact-npc npcId="giver" /></objectives></step></steps>
            </quest>
            """), owner: player.Value);
        QuestDirectorNpcBehaviorService.Attach(player.Value, runtime);
        EnemyKilledEventArgs killed = new(target);
        TimeSpan tick = TimeSpan.FromMilliseconds(Math.Ceiling(GameLoop.TickDuration));

        Kill(game, player, killed, tick, 2);
        game.AdvanceBy(TimeSpan.FromMinutes(5));
        Assert.Null(Row(player)); // Intermediate progress is not written from the game loop.

        QuestDirectorNpcBehaviorService.FlushPendingProgress(player.Value); // Player/world save path.
        Assert.Equal(("wolves", 2), Persisted(player));

        Kill(game, player, killed, tick, 1);
        Assert.Equal(("wolves", 2), Persisted(player));
        Leave(player, GamePlayerEvent.Linkdeath); // Leaving flushes the remainder.
        Assert.Equal(("wolves", 3), Persisted(player));
        game.ShouldHaveNoErrors();
    }

    [Fact]
    public void Completing_a_step_saves_without_waiting_for_the_player_save()
    {
        using GameLabWorld game = GameLabWorld.Start(new GameLabOptions().WithSeed(713));
        GameLabPlayer player = game.SpawnPlayer("Completion Player");
        GameNPC target = game.SpawnNpc(() => new GameNPC { InternalID = "completion-wolf" }, "Completion Wolf", player).Value;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse("""
            <quest id="completion-persistence" version="1" name="Completion" startNpcId="giver">
              <summary>Test</summary><story>Test</story>
              <steps><step id="wolves"><description>Wolves</description><objectives><kill mobId="completion-wolf" count="3" /></objectives></step>
              <step id="report"><description>Report</description><objectives><interact-npc npcId="giver" /></objectives></step></steps>
            </quest>
            """), owner: player.Value);
        QuestDirectorNpcBehaviorService.Attach(player.Value, runtime);
        EnemyKilledEventArgs killed = new(target);
        TimeSpan tick = TimeSpan.FromMilliseconds(Math.Ceiling(GameLoop.TickDuration));

        Kill(game, player, killed, tick, 3);
        DbCharacterXQuestDirector row = Row(player) ?? throw new InvalidOperationException("No Quest Director row was saved.");
        Assert.Equal("report", row.CurrentStepId);
        game.ShouldHaveNoErrors();
    }

    private static void Kill(GameLabWorld game, GameLabPlayer player, EnemyKilledEventArgs killed, TimeSpan tick, int count)
    {
        for (int i = 0; i < count; i++)
            GameEventMgr.Notify(GameLivingEvent.EnemyKilled, player.Value, killed);
        game.AdvanceBy(tick);
    }

    // GameLab does not run Director startup, so invoke the registered quit/linkdeath handler directly.
    private static void Leave(GameLabPlayer player, DOLEvent gameEvent) =>
        typeof(QuestDirectorPersistenceService)
            .GetMethod("OnPlayerLeaving", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [gameEvent, player.Value, EventArgs.Empty]);

    private static DbCharacterXQuestDirector? Row(GameLabPlayer player)
    {
        IList<DbCharacterXQuestDirector> rows = DOL.GS.GameServer.Database.SelectObjects<DbCharacterXQuestDirector>(
            DB.Column("CharacterId").IsEqualTo(player.Value.DBCharacter.ObjectId));
        return rows.Count == 0 ? null : rows[0];
    }

    private static (string Step, int Kills) Persisted(GameLabPlayer player)
    {
        DbCharacterXQuestDirector row = Row(player) ?? throw new InvalidOperationException("No Quest Director row was saved.");
        Dictionary<string, int> progress = JsonSerializer.Deserialize<Dictionary<string, int>>(row.ProgressJson)!;
        return (row.CurrentStepId, progress["wolves:0"]);
    }
}
