using Blackthorn.GameLab;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

/// <summary>
/// Focused coverage for the quest-director navigation used by the staff <c>/test epic</c> command:
/// which epic a player should pursue next (chain progression, realm, class, level) and where the
/// next objective or giver actually is. Navigation is read-only, so every test also asserts that
/// quest progress was not advanced.
/// </summary>
[Collection("game-server")]
public sealed class EpicNavigationGameLabTests
{
    // ---------------------------------------------------------------- epic detection

    [Theory]
    [InlineData("GameServer/blackthorn/director/quest/epic/albion/chapter.quest.xml", true)]
    [InlineData("GameServer\\blackthorn\\director\\quest\\epic\\midgard\\chapter.quest.xml", true)]
    [InlineData("GameServer/blackthorn/director/quest/lore/albion/chapter.quest.xml", false)]
    [InlineData("GameServer/blackthorn/director/quest/no-epic-zone/chapter.quest.xml", false)]
    [InlineData("<memory>", false)]
    [InlineData("", false)]
    public void Epic_detection_keys_off_the_source_path_segment(string path, bool expected)
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            QuestXml("epic-probe", "Epic - Probe", "probe-giver", InteractStep("meet", "probe-giver")), path);

        Assert.Equal(expected, QuestDirectorNavigationService.IsEpicQuest(definition));
    }

    [Fact]
    public void Epic_display_name_prefix_alone_is_not_treated_as_an_epic()
    {
        // Many unrelated quests borrow the "Epic -" display prefix; only the authored path counts.
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            QuestXml("not-epic", "Epic - Borrowed Prefix", "giver", InteractStep("meet", "giver")),
            "GameServer/blackthorn/director/quest/albion/not-epic.quest.xml");

        Assert.False(QuestDirectorNavigationService.IsEpicQuest(definition));
    }

    // ---------------------------------------------------------------- active quest routing

    [Fact]
    public void Active_epic_routes_to_the_next_incomplete_objective_and_leaves_progress_untouched()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Epic Traveler").InRealm(eRealm.Albion).AtLevel(20));

        GameLabNpc first = game.SpawnNpc(() => new GameNPC { InternalID = UniqueId("first") }, "First Contact", near: player);
        GameLabNpc second = game.SpawnNpc(() => new GameNPC { InternalID = UniqueId("second") }, "Second Contact", near: player);
        game.Place(second, new GameLabPosition(1, 20_000, 30_000, 11, 2048));

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            QuestXml("epic-nav-active", "Epic - Active Chapter", first.Value.InternalID,
                InteractStep("reach", first.Value.InternalID, second.Value.InternalID)),
            EpicPath("epic-nav-active"));
        QuestDirectorRuntimeState runtime = new(definition, owner: player.Value);
        QuestDirectorNpcBehaviorService.Attach(player.Value, runtime);
        runtime.ObjectiveProgress["reach:0"] = 1; // the first contact is already handled
        QuestDirectorRuntimeSnapshot before = runtime.CreateSnapshot();

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { definition }, out QuestDirectorNavigationTarget target, out string message);

        Assert.True(resolved, message);
        Assert.NotNull(target);
        Assert.Same(second.Value, target.Npc);
        Assert.Equal("Epic - Active Chapter", target.QuestName);
        Assert.Equal(second.Value.CurrentRegionID, target.RegionId);
        Assert.Equal(second.Value.X, target.X);
        Assert.Equal(second.Value.Y, target.Y);
        Assert.Equal(second.Value.Z, target.Z);
        Assert.Equal(second.Value.Heading, target.Heading);
        Assert.Contains("Second Contact", target.Action);
        Assert.False(string.IsNullOrWhiteSpace(target.Destination));

        Assert.Equal(before.ObjectiveProgress.Count, runtime.ObjectiveProgress.Count);
        Assert.Equal(1, runtime.ObjectiveProgress["reach:0"]);
        Assert.Equal(before.CurrentStepId, runtime.CurrentStepId);
        Assert.Equal(QuestDirectorRuntimeStatus.Active, runtime.Status);
        Assert.Empty(game.Report.Errors);
    }

    // ---------------------------------------------------------------- no active epic routing

    [Fact]
    public void Player_without_an_active_epic_routes_to_the_next_epic_giver()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Fresh Traveler").InRealm(eRealm.Albion).AtLevel(10));
        GameLabNpc giver = game.SpawnNpc(() => new GameNPC { InternalID = UniqueId("giver") }, "Chapter Herald", near: player);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            QuestXml("epic-nav-fresh", "Epic - Fresh Chapter", giver.Value.InternalID,
                InteractStep("meet", giver.Value.InternalID)),
            EpicPath("epic-nav-fresh"));

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { definition }, out QuestDirectorNavigationTarget target, out string message);

        Assert.True(resolved, message);
        Assert.Equal("Epic - Fresh Chapter", target.QuestName);
        Assert.Equal(giver.Value.CurrentRegionID, target.RegionId);
        Assert.Equal(giver.Value.X, target.X);
        Assert.Equal(giver.Value.Y, target.Y);
        Assert.Contains("Speak with", target.Action);
        Assert.Contains("Chapter Herald", target.Action);
        Assert.Empty(QuestDirectorNpcBehaviorService.GetRuntimes(player.Value));
        Assert.Empty(game.Report.Errors);
    }

    // ---------------------------------------------------------------- invalid targets

    [Fact]
    public void Active_epic_with_an_unresolvable_objective_reports_a_clear_message()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Lost Traveler").InRealm(eRealm.Albion).AtLevel(20));
        game.SpawnNpc(() => new GameNPC { InternalID = UniqueId("giver") }, "Chapter Herald", near: player);

        string missingNpcId = UniqueId("ghost-target");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            QuestXml("epic-nav-missing", "Epic - Missing Chapter", UniqueId("giver"),
                InteractStep("reach", missingNpcId)),
            EpicPath("epic-nav-missing"));
        QuestDirectorRuntimeState runtime = new(definition, owner: player.Value);
        QuestDirectorNpcBehaviorService.Attach(player.Value, runtime);

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { definition }, out QuestDirectorNavigationTarget target, out string message);

        Assert.False(resolved);
        Assert.Null(target);
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.Contains("Epic - Missing Chapter", message);
        Assert.DoesNotContain(missingNpcId, message);
        Assert.DoesNotContain("Quest Director", message);
        Assert.DoesNotContain("Blackthorn", message);
        Assert.Empty(runtime.ObjectiveProgress);
        Assert.Equal(QuestDirectorRuntimeStatus.Active, runtime.Status);
    }

    [Fact]
    public void Epic_with_an_unlocatable_giver_reports_a_clear_message()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Drifting Traveler").InRealm(eRealm.Albion).AtLevel(10));

        string missingGiverId = UniqueId("missing-giver");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            QuestXml("epic-nav-ghost", "Epic - Ghost Chapter", missingGiverId,
                InteractStep("meet", missingGiverId)),
            EpicPath("epic-nav-ghost"));

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { definition }, out QuestDirectorNavigationTarget target, out string message);

        Assert.False(resolved);
        Assert.Null(target);
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.Contains("Epic - Ghost Chapter", message);
        Assert.DoesNotContain(missingGiverId, message);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Objective_in_an_unregistered_region_is_rejected()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Unreachable Traveler").InRealm(eRealm.Albion).AtLevel(20));
        game.SpawnNpc(() => new GameNPC { InternalID = UniqueId("giver") }, "Chapter Herald", near: player);

        var area = new DbArea
        {
            ObjectId = UniqueId("area"),
            Description = "Lost Hollow",
            Region = 60000,
            X = 5_000,
            Y = 5_000,
            Z = 0,
            Radius = 250,
            ClassType = "DOL.GS.Area+Circle"
        };
        DOL.GS.GameServer.Database.AddObject(area);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            QuestXml("epic-nav-area", "Epic - Far Chapter", UniqueId("giver"),
                EnterAreaStep("travel", area.ObjectId)),
            EpicPath("epic-nav-area"));
        QuestDirectorRuntimeState runtime = new(definition, owner: player.Value);
        QuestDirectorNpcBehaviorService.Attach(player.Value, runtime);

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { definition }, out QuestDirectorNavigationTarget target, out string message);

        Assert.False(resolved);
        Assert.Null(target);
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.Contains("Epic - Far Chapter", message);
    }

    // ---------------------------------------------------------------- selection

    [Fact]
    public void Selection_prefers_the_lowest_eligible_epic_for_the_players_realm()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Selecting Traveler").InRealm(eRealm.Albion).AtLevel(10));

        QuestDirectorDefinition albionEarly = SpawnGiverEpic(game, player, "epic-nav-albion-early",
            "Epic - Albion Early", minLevel: 5, eligibility: "<realm value=\"Albion\" />");
        QuestDirectorDefinition albionLate = SpawnGiverEpic(game, player, "epic-nav-albion-late",
            "Epic - Albion Late", minLevel: 8, eligibility: "<realm value=\"Albion\" />");
        QuestDirectorDefinition albionTooHigh = SpawnGiverEpic(game, player, "epic-nav-albion-high",
            "Epic - Albion High", minLevel: 20, eligibility: "<realm value=\"Albion\" />");
        QuestDirectorDefinition midgardEarly = SpawnGiverEpic(game, player, "epic-nav-midgard-early",
            "Epic - Midgard Early", minLevel: 5, eligibility: "<realm value=\"Midgard\" />");

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { albionTooHigh, midgardEarly, albionLate, albionEarly },
            out QuestDirectorNavigationTarget target, out string message);

        Assert.True(resolved, message);
        Assert.Equal("Epic - Albion Early", target.QuestName);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Selection_skips_epics_the_players_class_cannot_start()
    {
        using GameLabWorld game = GameLabWorld.Start();
        // The default Albion GameLab character is a Wizard.
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Class Traveler").InRealm(eRealm.Albion).AtLevel(10));

        QuestDirectorDefinition fighterEpic = SpawnGiverEpic(game, player, "epic-nav-fighter",
            "Epic - Fighter Errand", minLevel: 5, eligibility: "<class value=\"Fighter\" />");
        QuestDirectorDefinition wizardEpic = SpawnGiverEpic(game, player, "epic-nav-wizard",
            "Epic - Wizard Errand", minLevel: 8, eligibility: "<class value=\"Wizard\" />");

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { fighterEpic, wizardEpic },
            out QuestDirectorNavigationTarget target, out string message);

        Assert.True(resolved, message);
        Assert.Equal("Epic - Wizard Errand", target.QuestName);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Selection_continues_the_chain_from_the_last_completed_chapter()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Chain Traveler").InRealm(eRealm.Albion).AtLevel(10));

        QuestDirectorDefinition chapterZero = SpawnGiverEpic(game, player, "epic-nav-chapter-zero",
            "Epic - Chapter Zero", minLevel: 1);
        QuestDirectorDefinition chapterOne = SpawnGiverEpic(game, player, "epic-nav-chapter-one",
            "Epic - Chapter One", minLevel: 5, nextQuestId: "epic-nav-chapter-two");
        QuestDirectorDefinition chapterTwo = SpawnGiverEpic(game, player, "epic-nav-chapter-two",
            "Epic - Chapter Two", minLevel: 8);

        DOL.GS.GameServer.Database.AddObject(new DbCharacterXQuestDirector
        {
            CharacterId = player.Value.DBCharacter.ObjectId,
            QuestId = chapterOne.Id,
            RuntimeStatus = (int)QuestDirectorRuntimeStatus.Completed,
            CompletionCount = 1
        });

        bool resolved = QuestDirectorNavigationService.TryResolveNextTarget(
            player.Value, new[] { chapterZero, chapterTwo, chapterOne },
            out QuestDirectorNavigationTarget target, out string message);

        Assert.True(resolved, message);
        Assert.Equal("Epic - Chapter Two", target.QuestName);
        Assert.Empty(game.Report.Errors);
    }

    // ---------------------------------------------------------------- helpers

    private static QuestDirectorDefinition SpawnGiverEpic(
        GameLabWorld game,
        GameLabPlayer player,
        string id,
        string name,
        int minLevel,
        string eligibility = null,
        string nextQuestId = null)
    {
        string giverId = UniqueId($"giver-{id}");
        game.SpawnNpc(() => new GameNPC { InternalID = giverId }, $"{name} Herald", near: player);
        return QuestDirectorXmlLoader.Parse(
            QuestXml(id, name, giverId, InteractStep("meet", giverId), eligibility, nextQuestId, minLevel),
            EpicPath(id));
    }

    private static string EpicPath(string id) =>
        $"GameServer/blackthorn/director/quest/epic/test/{id}.quest.xml";

    private static string UniqueId(string label) => $"epic-nav-{label}-{Guid.NewGuid():N}";

    private static string QuestXml(
        string id,
        string name,
        string startNpcId,
        string steps,
        string eligibility = null,
        string nextQuestId = null,
        int minLevel = 1)
    {
        string eligibilityBlock = string.IsNullOrEmpty(eligibility) ? string.Empty : $"<eligibility>{eligibility}</eligibility>";
        string nextAttribute = string.IsNullOrEmpty(nextQuestId) ? string.Empty : $" nextQuestId=\"{nextQuestId}\"";
        return $"""
            <quest id="{id}" version="1" name="{name}" minLevel="{minLevel}" startNpcId="{startNpcId}"{nextAttribute}>
              <summary>{name} navigation fixture</summary>
              <story>{name} navigation fixture</story>
              {eligibilityBlock}
              <steps>{steps}</steps>
            </quest>
            """;
    }

    private static string InteractStep(string stepId, params string[] npcIds)
    {
        string objectives = string.Concat(npcIds.Select(npcId => $"<interact-npc npcId=\"{npcId}\" />"));
        return $"""
            <step id="{stepId}">
              <title>{stepId}</title>
              <description>{stepId}</description>
              <objectives>{objectives}</objectives>
              <on-complete><message>Progress noted for {stepId}.</message></on-complete>
            </step>
            """;
    }

    private static string EnterAreaStep(string stepId, string areaId) => $"""
        <step id="{stepId}">
          <title>{stepId}</title>
          <description>{stepId}</description>
          <objectives><enter-area areaId="{areaId}" /></objectives>
          <on-complete><message>Area reached for {stepId}.</message></on-complete>
        </step>
        """;
}
