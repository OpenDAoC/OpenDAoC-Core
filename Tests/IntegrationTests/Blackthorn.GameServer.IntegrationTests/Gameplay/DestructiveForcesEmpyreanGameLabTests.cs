using System.Reflection;
using Blackthorn.GameLab;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

/// <summary>
/// Hibernia Path of Focus "Destructive Forces": killing Bas must leave an Empyrean the
/// player can talk to, even after the player link-dies or relogs before speaking to it.
/// </summary>
[Collection("game-server")]
public sealed class DestructiveForcesEmpyreanGameLabTests
{
    private const string QuestFile = "hibernia-focus-epic-07-destructive-forces.quest.xml";
    private const string BasId = "epic-hibernia-focus-bas";
    private const string EmpyreanId = "epic-hibernia-focus-empyrean";
    private static readonly string[] EncounterNpcs = [BasId, EmpyreanId, "epic-hibernia-focus-fearg"];

    [Fact]
    public void Empyrean_from_Bas_survives_a_reconnect_and_advances_the_quest()
    {
        string root = RepositoryRoot();
        string previousDirectory = NpcDirectorRegistry.DirectoryPath;
        NpcManager? previousNpcManager = null;
        string npcDirectory = Path.Combine(Path.GetTempPath(), "destructive-forces-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(npcDirectory);
        try
        {
            string encounters = Path.Combine(root, "GameServer", "blackthorn", "director", "npc", "epic", "encounters");
            foreach (string id in EncounterNpcs)
                File.Copy(Path.Combine(encounters, id + ".npc.xml"), Path.Combine(npcDirectory, id + ".npc.xml"));

            using GameLabWorld game = GameLabWorld.Start(new GameLabOptions().WithSeed(1481));
            // Director spawns go through GameNPC.AddToWorld, which needs the server's NpcManager.
            PropertyInfo npcManagerProperty = typeof(DOL.GS.GameServer).GetProperty(nameof(DOL.GS.GameServer.NpcManager))!;
            previousNpcManager = DOL.GS.GameServer.Instance.NpcManager;
            npcManagerProperty.SetValue(DOL.GS.GameServer.Instance, new NpcManager(DOL.GS.GameServer.Instance));
            // The quest loader resolves director ids, so the NPC definitions load first.
            Assert.True(NpcDirectorRegistry.Initialize(npcDirectory));
            QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
                root, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", QuestFile));

            GameLabPlayer player = game.SpawnPlayer(builder => builder
                .Named("Grove Ranger")
                .InRealm(eRealm.Hibernia)
                .AsClass(eCharacterClass.Ranger)
                .AtLevel(8)
                .At(new GameLabPosition(241, 10_000, 10_000, 0, 0)));
            // GameLab regions only cover 0-65535; add a zone over the real abandoned grove
            // so the quest's fixed Empyrean placement lands inside the world.
            Region hibernia = player.Value.CurrentRegion;
            hibernia.Zones.Add(new Zone(hibernia, 64_241, "GameLab Abandoned Grove", 262_144, 393_216,
                ushort.MaxValue, ushort.MaxValue, 64_241, false, 0, false, 0, 0, 0, 0, (byte)eRealm.None, true));
            Assert.True(player.Value.MoveTo(241, 319_150, 441_400, 5_761, 0));
            game.AdvanceBy(TimeSpan.FromMilliseconds(Math.Ceiling(GameLoop.TickDuration)));
            Assert.True(NpcDirectorRegistry.TrySpawn(BasId, player.Value, out GameNPC bas, out string spawnError), spawnError);
            bas.InternalID = BasId; // The live Bas is a fixed spawn whose id is its definition id.

            QuestDirectorRuntimeState runtime = new(definition, "defeat-bas", owner: player.Value);
            QuestDirectorNpcBehaviorService.Attach(player.Value, runtime);
            TimeSpan tick = TimeSpan.FromMilliseconds(Math.Ceiling(GameLoop.TickDuration));

            GameEventMgr.Notify(GameLivingEvent.EnemyKilled, player.Value, new EnemyKilledEventArgs(bas));
            game.AdvanceBy(tick);

            Assert.Equal("hear-the-empyrean", runtime.CurrentStepId);
            Assert.Single(Empyreans());

            // Link death, then reconnect, before speaking to the Empyrean.
            InvokePersistenceHandler("OnPlayerLeaving", GamePlayerEvent.Linkdeath, player.Value);
            game.AdvanceBy(tick);
            InvokePersistenceHandler("OnGameEntered", GamePlayerEvent.GameEntered, player.Value);
            game.AdvanceBy(tick);

            GameNPC empyrean = Assert.Single(Empyreans());
            Assert.Equal((ushort)241, empyrean.CurrentRegionID);

            // A server restart loses every transient NPC; the step must put it back.
            empyrean.RemoveFromWorld();
            Assert.Empty(Empyreans());
            QuestDirectorNpcBehaviorService.Detach(player.Value, runtime);
            QuestDirectorRuntimeState restarted = new(definition, "hear-the-empyrean", owner: player.Value);
            QuestDirectorNpcBehaviorService.Attach(player.Value, restarted);
            empyrean = Assert.Single(Empyreans());

            QuestDirectorNpcBehaviorService.HandleWhisper(player.Value, empyrean, "ancient groves");
            game.AdvanceBy(tick);
            Assert.Equal("ask-cathbad-about-ancient-groves", restarted.CurrentStepId);
            game.ShouldHaveNoErrors();
        }
        finally
        {
            typeof(DOL.GS.GameServer).GetProperty(nameof(DOL.GS.GameServer.NpcManager))!
                .SetValue(DOL.GS.GameServer.Instance, previousNpcManager);
            NpcDirectorRegistry.Initialize(previousDirectory);
            Directory.Delete(npcDirectory, recursive: true);
        }
    }

    private static List<GameNPC> Empyreans() => WorldMgr.GetAllNPCs()
        .Where(npc => npc.ObjectState == GameObject.eObjectState.Active &&
                      npc.Brain is NpcDirectorBrain director &&
                      string.Equals(director.DefinitionId, EmpyreanId, StringComparison.OrdinalIgnoreCase))
        .ToList();

    // GameLab does not run Director startup, so invoke the registered login/leave handlers directly.
    private static void InvokePersistenceHandler(string name, DOLEvent gameEvent, GamePlayer player) =>
        typeof(QuestDirectorPersistenceService)
            .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [gameEvent, player, EventArgs.Empty]);

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", QuestFile)))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
