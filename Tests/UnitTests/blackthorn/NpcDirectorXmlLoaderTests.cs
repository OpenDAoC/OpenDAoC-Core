using Blackthorn.GS;
using Blackthorn.GS.NpcDirector;
using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;
using System.IO;
using System.Linq;

namespace Blackthorn.UnitTests;

public sealed class NpcDirectorXmlLoaderTests
{
    [Fact]
    public void BindingSavedMobAppliesXmlFieldsAndDoesNotBindTemporaryCopies()
    {
        string directory = Path.Combine(Path.GetTempPath(), "npc-persistence-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "persistent.npc.xml"), "<npc id=\"persisted\" name=\"XML name\" model=\"2\" level=\"3\" size=\"60\" realm=\"1\" speed=\"180\" flags=\"1\"><spawn regionId=\"1\" x=\"10\" y=\"20\" z=\"30\" /></npc>");
            Assert.True(NpcDirectorRegistry.Initialize(directory));
            var saved = new DOL.GS.GameNPC { InternalID = "persisted", Name = "GM name", X = 700, Y = 800, Z = 900, Heading = 42 };
            var temporary = new DOL.GS.GameNPC { LoadedFromScript = true };
            var present = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var npcs = new System.Collections.Generic.List<DOL.GS.GameNPC> { saved, temporary };
            NpcDirectorRegistry.BindPersistedNpcs(npcs, present);
            Assert.IsType<DOL.AI.Brain.NpcDirectorBrain>(saved.Brain);
            Assert.False(saved.LoadedFromScript);
            Assert.Equal("XML name", saved.Name);
            Assert.Equal((ushort)2, saved.Model);
            Assert.Equal((byte)60, saved.Size);
            Assert.Equal((eRealm)1, saved.Realm);
            Assert.Equal((short)180, saved.MaxSpeedBase);
            Assert.Equal(10, saved.X);
            Assert.Equal(20, saved.Y);
            Assert.Equal(30, saved.Z);
            Assert.Equal(0, saved.Heading);
            Assert.True(saved.Flags.HasFlag(GameNPC.eFlags.GHOST));
            Assert.Single(present);
            Assert.IsNotType<DOL.AI.Brain.NpcDirectorBrain>(temporary.Brain);
            NpcDirectorRegistry.BindPersistedNpcs(npcs, present);
            Assert.Single(present);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void PersistedMobFieldsAreReplacedUsingTheDefinitionIdAsTheKey()
    {
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse("""
            <npc id="persisted-director" name="XML Keeper" model="10" level="20" size="55" realm="2" speed="150" respawnInterval="5m">
              <spawn regionId="1" x="100" y="200" z="300" heading="400" />
              <behaviors><aggressive aggroLevel="25" aggroRange="350" /></behaviors>
            </npc>
            """);
        DbMob mob = new()
        {
            ObjectId = "persisted-director",
            Name = "GM Keeper",
            Model = 999,
            Level = 1,
            Region = 9,
            X = 1,
            Y = 2,
            Z = 3,
            Heading = 4
        };

        NpcDirectorRegistry.ApplyDefinitionToPersistedMob(mob, definition);

        Assert.Equal("XML Keeper", mob.Name);
        Assert.Equal((ushort)10, mob.Model);
        Assert.Equal((byte)20, mob.Level);
        Assert.Equal((byte)55, mob.Size);
        Assert.Equal((byte)2, mob.Realm);
        Assert.Equal(150, mob.Speed);
        Assert.Equal(300, mob.RespawnInterval);
        Assert.Equal(1, mob.Region);
        Assert.Equal(100, mob.X);
        Assert.Equal(200, mob.Y);
        Assert.Equal(300, mob.Z);
        Assert.Equal((ushort)400, mob.Heading);
        Assert.Equal(25, mob.AggroLevel);
        Assert.Equal(350, mob.AggroRange);
        Assert.Equal(string.Empty, mob.Brain);
        Assert.Equal(typeof(GameNPC).FullName, mob.ClassType);
    }

    [Fact]
    public void CloakHoodStateIsParsedAndPersisted()
    {
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse("""
            <npc id="hooded-director" name="Hooded Keeper" model="10" level="20" cloakHoodUp="true" />
            """);
        DbMob mob = new() { ObjectId = "hooded-director" };

        NpcDirectorRegistry.ApplyDefinitionToPersistedMob(mob, definition);

        Assert.True(definition.CloakHoodUp);
        Assert.True(mob.IsCloakHoodUp);
    }

    [Fact]
    public void ParsesNpcClassTypeAndPersistsIt()
    {
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse("""
            <npc id="night-director" name="Night Keeper" model="10" level="20" classType="DOL.GS.NightSpawn" />
            """);
        DbMob mob = new() { ObjectId = "night-director" };

        NpcDirectorRegistry.ApplyDefinitionToPersistedMob(mob, definition);

        Assert.Equal("DOL.GS.NightSpawn", definition.ClassType);
        Assert.Equal("DOL.GS.NightSpawn", mob.ClassType);
    }

    [Fact]
    public void ResaUsesExistingNightSpawnClass()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-essence-resa.npc.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-essence-resa.npc.xml"));

        Assert.Equal("DOL.GS.NightSpawn", definition.ClassType);
    }

    [Fact]
    public void RoryUsesTheLiveMobIdAndExistingWorldPlacement()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-essence-rory.npc.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-essence-rory.npc.xml"));

        Assert.Equal("0e464505-384d-43d0-9fc0-0ee78b2fe7c7", definition.Id);
        Assert.Equal("Rory", definition.Name);
        Assert.Equal((ushort)373, definition.Model);
        Assert.Equal((byte)40, definition.Level);
        Assert.Equal((byte)51, definition.Size);
        Assert.Equal((byte)3, definition.Realm);
        Assert.Equal((short)240, definition.Speed);
        Assert.Equal(5 * 60 * 1000, definition.RespawnInterval);
        Assert.NotNull(definition.Spawn);
        Assert.Equal((ushort)241, definition.Spawn.RegionId);
        Assert.Equal(435475, definition.Spawn.X);
        Assert.Equal(497678, definition.Spawn.Y);
        Assert.Equal(3995, definition.Spawn.Z);
        Assert.Equal((ushort)4004, definition.Spawn.Heading);
        Assert.False(definition.Passive);
        Assert.Equal(100, definition.AggroLevel);
        Assert.Equal(500, definition.AggroRange);
    }

    [Fact]
    public void PeaceFlagCanBeRemovedFromAnExistingPersistedDirectorNpc()
    {
        string directory = Path.Combine(Path.GetTempPath(), "npc-peace-flag-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "attackable.npc.xml"),
                "<npc id=\"attackable\" name=\"Attackable\" model=\"1\" level=\"1\"><spawn regionId=\"1\" x=\"10\" y=\"20\" z=\"30\" /></npc>");
            Assert.True(NpcDirectorRegistry.Initialize(directory));

            var saved = new DOL.GS.GameNPC
            {
                InternalID = "attackable",
                Flags = GameNPC.eFlags.PEACE
            };
            var present = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

            NpcDirectorRegistry.BindPersistedNpcs(new System.Collections.Generic.List<DOL.GS.GameNPC> { saved }, present);

            Assert.False(saved.Flags.HasFlag(GameNPC.eFlags.PEACE));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void FixedSpawnDefaultsUseDefinitionIdAsMobPrimaryKey()
    {
        var definition = NpcDirectorXmlLoader.Parse("""
            <npc id="persistent-director" name="Keeper" model="10" level="20" realm="1" flags="1" respawnInterval="5m">
              <spawn regionId="1" x="100" y="200" z="300" heading="400" />
              <behaviors><passive /></behaviors>
            </npc>
            """);
        var mob = NpcDirectorRegistry.CreateDefaultMob(definition);
        Assert.Equal("persistent-director", mob.ObjectId);
        Assert.Equal(100, mob.X);
        Assert.Equal(200, mob.Y);
        Assert.Equal(300, mob.Z);
        Assert.Equal(400, mob.Heading);
        Assert.Equal(1, mob.Region);
        Assert.Equal("Keeper", mob.Name);
        Assert.Equal(300, mob.RespawnInterval);
        Assert.Equal((uint)(GameNPC.eFlags.GHOST | GameNPC.eFlags.PEACE), mob.Flags);
        Assert.True(string.IsNullOrEmpty(mob.Brain));
    }

    [Fact]
    public void NewMobWithoutPassiveBehaviorDoesNotGetPeaceFlag()
    {
        var definition = NpcDirectorXmlLoader.Parse("""
            <npc id="attackable" name="Attackable" model="10" level="20">
              <spawn regionId="1" x="100" y="200" z="300" heading="400" />
            </npc>
            """);

        var mob = NpcDirectorRegistry.CreateDefaultMob(definition);

        Assert.Equal(0u, mob.Flags);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void RequiresPersistentIdentity(string id)
    {
        Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(
            $"<npc id=\"{id}\" name=\"Keeper\" model=\"1\" level=\"1\" />"));
    }

    [Fact]
    public void ReloadResultIsSplitIntoSeparateValidationMessages()
    {
        string[] messages = NpcDirectorCommandHandler.SplitReloadResult("Loaded 1 definition. | Skipped first file. | Skipped second file.").ToArray();

        Assert.Equal(new[] { "Loaded 1 definition.", "Skipped first file.", "Skipped second file." }, messages);
    }

    [Fact]
    public void ReloadResultChunksSingleLongValidationMessageBelowPacketLimit()
    {
        string result = new('x', 3405);

        string[] messages = NpcDirectorCommandHandler.SplitReloadResult(result).ToArray();

        Assert.Equal(3, messages.Length);
        Assert.All(messages, message => Assert.InRange(message.Length, 1, 1500));
        Assert.Equal(result, string.Concat(messages));
    }

    [Fact]
    public void RegistryReloadLoadsValidDefinitionsWhenAnotherFileIsInvalid()
    {
        string directory = Path.Combine(Path.GetTempPath(), "npc-director-tests-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "valid.npc.xml"), "<npc id=\"valid\" name=\"Valid\" model=\"1\" level=\"1\" />");
            File.WriteAllText(Path.Combine(directory, "invalid.npc.xml"), "<npc id=\"invalid\" model=\"1\" level=\"1\" />");

            Assert.True(NpcDirectorRegistry.Initialize(directory));
            Assert.True(NpcDirectorRegistry.TryGetById("valid", out _));
            Assert.False(NpcDirectorRegistry.TryGetById("invalid", out _));

            Assert.True(NpcDirectorRegistry.Reload(out string message));
            Assert.Contains("Loaded 1", message);
            Assert.Contains("Skipped 1", message);
            Assert.Contains("requires attribute 'name'", message);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void ParsesReceiveItemEvent()
    {
        const string xml = "<npc id=\"collector\" name=\"Collector\" model=\"1\" level=\"1\"><on-receive-item itemId=\"ancient_coin\" progress=\"2\"><actions><say-to-player target=\"event-player\">Thank you.</say-to-player></actions></on-receive-item></npc>";
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);
        NpcDirectorEventDefinition evt = Assert.Single(definition.Events);
        Assert.Equal(NpcDirectorEventType.ReceiveItem, evt.Type);
        Assert.Equal("ancient_coin", evt.ItemId);
        Assert.Equal(2, evt.QuestProgress);
    }

    [Theory]
    [InlineData("draft", DirectorVisibility.Draft)]
    [InlineData("archived", DirectorVisibility.Archived)]
    [InlineData("live", DirectorVisibility.Live)]
    public void ParsesVisibility(string value, DirectorVisibility expected)
    {
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse($"<npc visibility=\"{value}\" id=\"visible\" name=\"Visible\" model=\"1\" level=\"1\" />");
        Assert.Equal(expected, definition.Visibility);
    }

    [Fact]
    public void VisibilityDefaultsToLiveAndRejectsUnknownValues()
    {
        Assert.Equal(DirectorVisibility.Live, NpcDirectorXmlLoader.Parse("<npc id=\"visible\" name=\"Visible\" model=\"1\" level=\"1\" />").Visibility);
        Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse("<npc visibility=\"hidden\" id=\"visible\" name=\"Visible\" model=\"1\" level=\"1\" />"));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("archived")]
    public void InactiveFixedSpawnDefinitionsAreNotSpawned(string visibility)
    {
        string directory = Path.Combine(Path.GetTempPath(), "npc-inactive-spawn-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "inactive.npc.xml"), $"""
                <npc visibility="{visibility}" id="inactive-fixed-spawn" name="Inactive" model="1" level="1">
                  <spawn regionId="1" x="100" y="200" z="300" />
                </npc>
                """);

            Assert.True(NpcDirectorRegistry.Initialize(directory));
            Assert.True(NpcDirectorRegistry.SpawnScriptOwned(out string message));
            Assert.Contains("Spawned 0 fixed NPC Director NPC(s).", message);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void ParsesNpcIdentityFromRootElement()
    {
        const string xml = """
            <npc id="script-owned" name="The Challenger" model="40" level="50" size="60" realm="0" speed="220">
              <behaviors><passive /></behaviors>
            </npc>
            """;

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.Equal("The Challenger", definition.Name);
        Assert.Equal((ushort)40, definition.Model);
        Assert.Equal((byte)50, definition.Level);
        Assert.Equal(typeof(GameNPC).FullName, definition.ClassType);
        Assert.True(definition.Passive);
    }

    [Fact]
    public void ParsesDatabaseEquipmentTemplate()
    {
        const string xml = """
            <npc id="resa" name="Resa" model="310" level="12">
              <equiptemplate id="Resa" />
            </npc>
            """;

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.Equal("Resa", definition.EquipmentTemplateID);
        Assert.Empty(definition.Equipment);
    }

    [Fact]
    public void RejectsDatabaseEquipmentTemplateAndInlineEquipmentTogether()
    {
        const string xml = """
            <npc id="conflicted-equipment" name="Conflicted" model="1" level="1">
              <equiptemplate id="Resa" />
              <equipment><item slot="TorsoArmor" model="58" /></equipment>
            </npc>
            """;

        Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(xml));
    }

    [Fact]
    public void ParsesAggressiveBehaviorWithAuthoredAggro()
    {
        const string xml = """
            <npc id="uileog" name="Uileog" model="191" level="44" realm="0">
              <spawn regionId="241" x="379488" y="369756" z="4000" heading="2048" />
              <behaviors><aggressive aggroRange="700" aggroLevel="80" /></behaviors>
            </npc>
            """;

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.False(definition.Passive);
        Assert.Equal(80, definition.AggroLevel);
        Assert.Equal(700, definition.AggroRange);
    }

    [Fact]
    public void AggressiveBehaviorDefaultsMatchTheDirectorAggroBaseline()
    {
        const string xml = "<npc id=\"uileog\" name=\"Uileog\" model=\"191\" level=\"44\"><behaviors><aggressive /></behaviors></npc>";

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.False(definition.Passive);
        Assert.Equal(100, definition.AggroLevel);
        Assert.Equal(500, definition.AggroRange);
    }

    [Fact]
    public void RejectsPassiveAndAggressiveBehaviorTogether()
    {
        const string xml = "<npc id=\"conflicted\" name=\"Conflicted\" model=\"1\" level=\"1\"><behaviors><passive /><aggressive /></behaviors></npc>";

        NpcDirectorLoadException error = Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(xml, "conflicted.npc.xml"));

        Assert.Contains("both", error.Message, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParsesRespawnInterval()
    {
        const string xml = "<npc id=\"respawning\" name=\"Respawning\" model=\"1\" level=\"1\" respawnInterval=\"2m\" />";

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.Equal(120_000, definition.RespawnInterval);
    }

    [Theory]
    [InlineData("epic-albion-renegade-guard.npc.xml")]
    [InlineData("epic-hibernia-focus-guardian.npc.xml")]
    public void PersistentEpicEncounterMobsHaveRespawnConfigured(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", fileName)))
            directory = directory.Parent;

        Assert.NotNull(directory);
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", fileName));

        Assert.Equal(5 * 60 * 1000, definition.RespawnInterval);
    }

    [Fact]
    public void DestructiveForcesBasIsAttackableAndFixedNearWindailleCamp()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-focus-bas.npc.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-focus-bas.npc.xml"));

        Assert.Equal((byte)0, definition.Realm);
        Assert.Equal((short)200, definition.Speed);
        Assert.False(definition.Passive);
        Assert.Equal(0, definition.AggroLevel);
        Assert.Equal(0, definition.AggroRange);
        Assert.NotNull(definition.Spawn);
        Assert.Equal((ushort)241, definition.Spawn.RegionId);
        Assert.Equal(319212, definition.Spawn.X);
        Assert.Equal(441433, definition.Spawn.Y);
        Assert.Equal(5761, definition.Spawn.Z);
        Assert.Equal((ushort)2412, definition.Spawn.Heading);
    }

    [Fact]
    public void EveryEpicFixedNpcDirectorHasFiveMinuteRespawn()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string epicDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic");
        NpcDirectorDefinition[] fixedDefinitions = Directory.GetFiles(epicDirectory, "*.npc.xml", SearchOption.AllDirectories)
            .Select(NpcDirectorXmlLoader.LoadFile)
            .Where(definition => definition.Spawn != null)
            .ToArray();

        Assert.NotEmpty(fixedDefinitions);
        Assert.All(fixedDefinitions, definition => Assert.Equal(5 * 60 * 1000, definition.RespawnInterval));
    }

    [Fact]
    public void ParsesFixedScriptOwnedSpawnAndRandomDialogue()
    {
        const string xml = """
            <npc id="friendly" name="Old Rowan" model="61" level="35" realm="1">
              <spawn regionId="239" x="561105" y="511355" z="2295" heading="80" />
              <on-interact><actions>
                <say-random-to-player target="event-player">
                  <line>Hello, {player.name}.</line>
                  <line>A fine day for a story.</line>
                </say-random-to-player>
              </actions></on-interact>
            </npc>
            """;

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.Equal((ushort)239, definition.Spawn.RegionId);
        Assert.Equal(561105, definition.Spawn.X);
        NpcDirectorActionDefinition action = Assert.Single(definition.Events[0].Actions);
        Assert.Equal(NpcDirectorActionType.SayRandomToPlayer, action.Type);
        Assert.Equal(2, action.TextOptions.Count);
    }

    [Fact]
    public void RejectsNpcWithoutIdentity()
    {
        const string xml = "<npc id=\"bad\"><spawn regionId=\"1\" x=\"1\" y=\"2\" z=\"3\"/></npc>";
        Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(xml));
    }

    [Fact]
    public void ParsesPassiveDuelBuildingBlocks()
    {
        const string xml = """
            <npc id="duelist" name="Duelist" model="40" level="50" version="2" thinkInterval="750">
              <behaviors><passive /></behaviors>
              <on-interact>
                <actions><say-to-player target="event-player">Whisper [accept].</say-to-player></actions>
              </on-interact>
              <on-whisper phrase="accept">
                <conditions><event-player-within radius="500" /></conditions>
                <actions>
                  <remember-event-player as="challenger" />
                  <start-attack target="challenger" delay="2s" />
                </actions>
              </on-whisper>
            </npc>
            """;

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.Equal("duelist", definition.Id);
        Assert.Equal(2, definition.Version);
        Assert.Equal(750, definition.ThinkInterval);
        Assert.True(definition.Passive);
        Assert.Equal(2, definition.Events.Count);
        Assert.Equal(NpcDirectorActionType.StartAttack, definition.Events[1].Actions[1].Type);
        Assert.Equal(2000, definition.Events[1].Actions[1].DelayMs);
    }

    [Theory]
    [InlineData("<move-to x=\"1\" y=\"2\" z=\"3\" />")]
    [InlineData("<walk-to />")]
    [InlineData("<path-to />")]
    public void RejectsFixedCoordinateMovement(string movement)
    {
        string xml = $"<npc id=\"bad\" name=\"Bad\" model=\"1\" level=\"1\"><on-spawn><actions>{movement}</actions></on-spawn></npc>";

        NpcDirectorLoadException error = Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(xml, "bad.npc.xml"));

        Assert.Contains("forbidden", error.Message, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AcceptsDatabasePathMovement()
    {
        const string xml = """
            <npc id="patroller" name="Patroller" model="1" level="1">
              <on-spawn>
                <actions><follow-db-path pathId="patrol-1" speed="180" /></actions>
              </on-spawn>
            </npc>
            """;

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);
        NpcDirectorActionDefinition action = Assert.Single(definition.Events[0].Actions);

        Assert.Equal(NpcDirectorActionType.FollowDbPath, action.Type);
        Assert.Equal("patrol-1", action.Value);
        Assert.Equal(180, action.Number);
    }

    [Theory]
    [InlineData("250ms", 250)]
    [InlineData("2s", 2000)]
    [InlineData("1.5m", 90000)]
    public void ParsesDurations(string text, int expected)
    {
        string xml = $"<npc id=\"timer\" name=\"Timer\" model=\"1\" level=\"1\"><on-spawn><actions><start-timer id=\"x\" duration=\"{text}\"/></actions></on-spawn></npc>";

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.Equal(expected, definition.Events[0].Actions[0].Number);
    }

    [Fact]
    public void ParsesNpcEmote()
    {
        const string xml = "<npc id=\"mime\" name=\"Mime\" model=\"1\" level=\"1\"><on-interact><actions><emote name=\"Bow\" /></actions></on-interact></npc>";

        NpcDirectorDefinition definition = NpcDirectorXmlLoader.Parse(xml);

        Assert.Equal(NpcDirectorActionType.Emote, definition.Events[0].Actions[0].Type);
        Assert.Equal("Bow", definition.Events[0].Actions[0].Value);
    }

    [Fact]
    public void RejectsUnknownNpcEmote()
    {
        const string xml = "<npc id=\"mime\" name=\"Mime\" model=\"1\" level=\"1\"><on-interact><actions><emote name=\"DefinitelyNotAnEmote\" /></actions></on-interact></npc>";

        Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(xml));
    }

    [Fact]
    public void ParsesNamedEncounterActionSet()
    {
        const string xml = """
            <npc id="boss" name="Boss" model="1" level="50">
              <on-aggro><actions>
                <add-threat target="event-player" amount="250" />
                <clear-threat />
                <turn-to target="current-target" duration="500ms" />
                <follow-target target="current-target" minimumDistance="150" maximumDistance="3000" />
                <stop-following />
                <set-model model="1234" />
                <set-size size="150" />
                <switch-weapon slot="TwoHanded" />
                <play-effect effectId="7011" target="self" radius="2500" />
                <spawn-npc-template templateId="18804" count="3" radius="250" target="current-target" />
                <despawn-summons />
              </actions></on-aggro>
            </npc>
            """;

        NpcDirectorActionDefinition[] actions = NpcDirectorXmlLoader.Parse(xml).Events[0].Actions.ToArray();

        Assert.Equal(11, actions.Length);
        Assert.Equal(NpcDirectorActionType.AddThreat, actions[0].Type);
        Assert.Equal(250, actions[0].Number);
        Assert.Equal(500, actions[2].Number);
        Assert.Equal(150, actions[3].Number);
        Assert.Equal(3000, actions[3].SecondaryNumber);
        Assert.Equal(NpcDirectorActionType.SpawnNpcTemplate, actions[9].Type);
        Assert.Equal(3, actions[9].Number);
        Assert.Equal(250, actions[9].SecondaryNumber);
    }

    [Fact]
    public void RejectsInvalidFollowDistanceRange()
    {
        const string xml = "<npc id=\"boss\" name=\"Boss\" model=\"1\" level=\"50\"><on-aggro><actions><follow-target minimumDistance=\"500\" maximumDistance=\"100\" /></actions></on-aggro></npc>";

        Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(xml));
    }

    [Fact]
    public void MasterFerowlUsesTheOriginalCotswoldTavernAnchor()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-albion-master-ferowl.npc.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters",
            "epic-albion-master-ferowl.npc.xml"));

        Assert.Equal("epic-albion-master-ferowl", definition.Id);
        Assert.Equal("Master Ferowl", definition.Name);
        Assert.NotNull(definition.Spawn);
        Assert.Equal((ushort)239, definition.Spawn!.RegionId);
        Assert.Equal(559461, definition.Spawn.X);
        Assert.Equal(510653, definition.Spawn.Y);
        Assert.Equal(2712, definition.Spawn.Z);
    }

    [Fact]
    public void AnimareIlMortiUsesTheRestoredCornwallFaviusAndSpawnlessKnight()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-albion-centurion-favius.npc.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string npcDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters");
        NpcDirectorDefinition favius = NpcDirectorXmlLoader.LoadFile(Path.Combine(npcDirectory, "epic-albion-centurion-favius.npc.xml"));
        NpcDirectorDefinition knight = NpcDirectorXmlLoader.LoadFile(Path.Combine(npcDirectory, "epic-albion-roman-burning-knight.npc.xml"));

        Assert.Equal("Centurion Favius", favius.Name);
        Assert.Equal((ushort)239, favius.Spawn!.RegionId);
        Assert.Equal(406700, favius.Spawn.X);
        Assert.Equal(682100, favius.Spawn.Y);
        Assert.Equal(5096, favius.Spawn.Z);
        Assert.Equal("Roman Burning Knight", knight.Name);
        Assert.Null(knight.Spawn);
    }

    [Fact]
    public void SpiritOfTheUnspokenUsesTheReportedCornwallLostTowerLocation()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-albion-spirit-unspoken.npc.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        NpcDirectorDefinition spirit = NpcDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-albion-spirit-unspoken.npc.xml"));

        Assert.Equal("Spirit of the Unspoken", spirit.Name);
        Assert.Equal("DOL.GS.NightSpawn", spirit.ClassType);
        Assert.Equal((ushort)239, spirit.Spawn!.RegionId);
        Assert.Equal(392256, spirit.Spawn.X); // Cornwall offset 43 * 8192 + reported loc 40,000
        Assert.Equal(684784, spirit.Spawn.Y); // Cornwall offset 77 * 8192 + reported loc 54,000
    }

    [Fact]
    public void LegionePersoRestoresLunarisAtTheProductionGroundedMonastery()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-albion-lunaris-primus-pilus.npc.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string npcDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters");
        NpcDirectorDefinition lunaris = NpcDirectorXmlLoader.LoadFile(Path.Combine(npcDirectory, "epic-albion-lunaris-primus-pilus.npc.xml"));
        NpcDirectorDefinition morgana = NpcDirectorXmlLoader.LoadFile(Path.Combine(npcDirectory, "epic-albion-legione-perso-morgana.npc.xml"));

        Assert.Equal("Lunaris Primus Pilus", lunaris.Name);
        Assert.True(lunaris.FactionSpecified);
        Assert.Equal(16, lunaris.FactionId);
        Assert.Equal((ushort)239, lunaris.Spawn!.RegionId);
        Assert.InRange(lunaris.Spawn.X, 468500, 471500);
        Assert.InRange(lunaris.Spawn.Y, 374000, 377000);
        Assert.Equal(5429, lunaris.Spawn.Z);
        Assert.Equal("Morgana", morgana.Name);
        Assert.Equal(90, morgana.Level);
        Assert.Null(morgana.Spawn);
        Assert.True(morgana.FactionSpecified);
        Assert.Equal(64, morgana.FactionId);
        Assert.False(morgana.Passive);
        Assert.Equal(0, morgana.AggroRange);
        NpcDirectorEventDefinition spawn = Assert.Single(morgana.Events, entry => entry.Type == NpcDirectorEventType.Spawn);
        NpcDirectorActionDefinition cast = Assert.Single(spawn.Actions, action => action.Type == NpcDirectorActionType.Cast);
        NpcDirectorActionDefinition attack = Assert.Single(spawn.Actions, action => action.Type == NpcDirectorActionType.StartAttack);
        Assert.Equal("legione-perso-morgana-fireball", cast.Value);
        Assert.Equal("director:epic-albion-lunaris-primus-pilus", cast.Target);
        Assert.Equal(0, cast.DelayMs);
        Assert.Equal("director:epic-albion-lunaris-primus-pilus", attack.Target);
        Assert.Equal(3000, attack.DelayMs);
        Assert.True(spawn.Actions.ToList().IndexOf(cast) < spawn.Actions.ToList().IndexOf(attack));
        Assert.Contains(spawn.Actions, action => action.Type == NpcDirectorActionType.StartTimer &&
            action.Target == "fire-over-the-monastery-delay" && action.Number == 8000);
        var fireball = Assert.Single(morgana.Spells, spell => spell.Key == "legione-perso-morgana-fireball");
        Assert.True(fireball.Spell.Uninterruptible);
        NpcDirectorCueDefinition cue = Assert.Single(morgana.Cues, entry => entry.Id == "fire-over-the-monastery");
        Assert.Contains(cue.Conditions, condition => condition.Type == NpcDirectorConditionType.TimerElapsed &&
            condition.Name == "fire-over-the-monastery-delay");
        NpcDirectorEquipmentDefinition robe = Assert.Single(morgana.Equipment);
        Assert.Equal(eInventorySlot.TorsoArmor, robe.Slot);
        Assert.Equal(58, robe.Model);
        Assert.Equal(43, robe.Color);
    }

    [Fact]
    public void AllCheckedInNpcDirectorXmlFilesParseAndHaveUniqueIds()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "npc-director")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string[] paths = Directory.GetFiles(Path.Combine(directory!.FullName, "npc-director"), "*.npc.xml", SearchOption.AllDirectories);
        NpcDirectorDefinition[] definitions = paths.Select(NpcDirectorXmlLoader.LoadFile).ToArray();

        Assert.NotEmpty(definitions);
        Assert.Equal(definitions.Length, definitions.Select(definition => definition.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(definitions, definition => Assert.True(definition.Passive));
    }

    [Fact]
    public void AllSourceEpicNpcDirectorFilesParseAndHaveUniqueIds()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string[] paths = Directory.GetFiles(
            Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic"), "*.npc.xml", SearchOption.AllDirectories);
        NpcDirectorDefinition[] definitions = paths.Select(NpcDirectorXmlLoader.LoadFile).ToArray();

        Assert.NotEmpty(definitions);
        Assert.Equal(definitions.Length, definitions.Select(definition => definition.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void EpicNpcDirectorSpawnsStayInClassicHomelands()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string epicDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "npc", "epic");
        string[] paths = Directory.GetFiles(epicDirectory, "*.npc.xml", SearchOption.AllDirectories);
        ushort[] classicHomelandRegions = [20, 201, 239, 240, 241];

        Assert.NotEmpty(paths);
        foreach (string path in paths)
        {
            NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(path);
            if (definition.Spawn is null)
                continue;

            Assert.Contains(definition.Spawn.RegionId, classicHomelandRegions);
        }
    }
}
