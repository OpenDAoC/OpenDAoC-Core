using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml.Linq;
using Blackthorn.GS.NpcDirector;
using DOL.GS;

namespace Blackthorn.TimeTrials.Tests;

public sealed class TimeTrialDirectorBossTests
{
    [Fact]
    public void DefaultDirectorFactoryPreservesTrialBossTypeWithoutReplacingCustomClasses()
    {
        MethodInfo chooseType = typeof(NpcDirectorRegistry).GetMethod("GetSpawnType", BindingFlags.Static | BindingFlags.NonPublic)!;
        Type defaultType = (Type)chooseType.Invoke(null, new object[] { typeof(GameNPC) })!;
        Assert.Equal("DirectorSpawnNpc", defaultType.Name);
        Assert.Equal(typeof(NightSpawn), chooseType.Invoke(null, new object[] { typeof(NightSpawn) }));
    }

    [Fact]
    public void PackLoadsTenHostileBossesWithValidLocalReferences()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "GameServer", "blackthorn", "director", "npc", "time-trials")))
            root = Directory.GetParent(root)?.FullName ?? throw new InvalidOperationException("Repository root missing.");
        var clientEffects = new HashSet<int>();
        foreach (string line in File.ReadLines(Path.Combine(root, "GameServer", "blackthorn", "client", "gamedata", "spells.csv")))
        {
            int comma = line.IndexOf(',');
            if (comma > 0 && int.TryParse(line[..comma], out int id)
                && !line.Contains("***Empty***", StringComparison.OrdinalIgnoreCase)) clientEffects.Add(id);
        }
        var definitions = new Dictionary<string, NpcDirectorDefinition>();
        foreach (string file in Directory.GetFiles(Path.Combine(root, "GameServer", "blackthorn", "director", "npc", "time-trials"), "*.npc.xml"))
        {
            var definition = NpcDirectorXmlLoader.LoadFile(file);
            foreach (var element in XDocument.Load(file).Descendants())
            foreach (var attribute in element.Attributes())
                if (attribute.Name.LocalName is "effectId" or "clientEffect")
                    Assert.Contains(int.Parse(attribute.Value), clientEffects);
            definitions.Add(definition.Id, definition);
            Assert.Null(definition.Spawn);
            Assert.False(definition.Passive);
            Assert.Equal(0, definition.Realm);
        }
        int bosses = 0;
        var spellIds = new HashSet<int>();
        foreach (var definition in definitions.Values)
        {
            foreach (var spell in definition.Spells) Assert.True(spellIds.Add(spell.Id));
            if (definition.Id == "tt-rat-courtier") continue;
            bosses++;
            Assert.Equal(6, definition.HealthMultiplier);
            Assert.NotEmpty(definition.Cues);
            foreach (var cue in definition.Cues)
            {
                Assert.Contains(cue.Actions, action => action.Type == NpcDirectorActionType.PlayEffect);
                Assert.Contains(cue.Actions, action => action.Type == NpcDirectorActionType.Emote);
            }
            foreach (var cue in definition.Cues)
            foreach (var action in cue.Actions)
            {
                if (action.Type == NpcDirectorActionType.SpawnNpcDirector) Assert.True(definitions.ContainsKey(action.Value));
                if (action.Type == NpcDirectorActionType.AreaDamage)
                {
                    Assert.True(action.DelayMs >= 2000);
                    Assert.Contains(int.Parse(action.Value), clientEffects);
                }
                if (action.Type == NpcDirectorActionType.Cast) Assert.Contains(definition.Spells, spell => spell.Key == action.Value);
            }
        }
        Assert.Equal(10, bosses);
    }

    [Fact]
    public void ResetAndReloadCancelPendingHazards()
    {
        var definition = NpcDirectorXmlLoader.Parse("<npc id=\"test\" name=\"Test\" model=\"40\" level=\"50\"><on-interact><area-damage radius=\"500\" healthPercent=\"25\" delay=\"3s\" effectId=\"6016\" /><play-effect effectId=\"5920\" delay=\"2s\" /><emote name=\"Laugh\" delay=\"2s\" /></on-interact></npc>");
        using var runtime = new NpcDirectorRuntime(definition, null!, null!);
        Assert.True(runtime.OnInteract(null!));
        Assert.NotEqual(long.MaxValue, runtime.NextScheduledTick);
        runtime.OnReset();
        Assert.Equal(long.MaxValue, runtime.NextScheduledTick);
        runtime.OnInteract(null!);
        runtime.Reload(definition);
        Assert.Equal(long.MaxValue, runtime.NextScheduledTick);
    }

    [Theory]
    [InlineData("radius=\"500\" innerRadius=\"500\" healthPercent=\"25\"")]
    [InlineData("radius=\"4097\" healthPercent=\"25\"")]
    [InlineData("radius=\"500\" healthPercent=\"0\"")]
    [InlineData("radius=\"500\" healthPercent=\"76\"")]
    [InlineData("radius=\"500\" healthPercent=\"25\" effectId=\"65536\"")]
    public void InvalidHazardsAreRejected(string attributes)
    {
        Assert.Throws<NpcDirectorLoadException>(() => NpcDirectorXmlLoader.Parse(
            $"<npc id=\"test\" name=\"Test\" model=\"40\" level=\"50\"><on-aggro><area-damage {attributes} /></on-aggro></npc>"));
    }

    [Fact]
    public void BossRotationDoesNotChangeWavePopulation()
    {
        var rules = new TimeTrialRules { WaveBossDirectorIds = new[] { "a", "b" }, WaveInitialMobs = 3 };
        Assert.Equal("a", rules.GetWaveBossDirectorId(1));
        Assert.Equal("b", rules.GetWaveBossDirectorId(2));
        Assert.Equal("a", rules.GetWaveBossDirectorId(3));
        Assert.Equal(3, rules.GetWaveMobCount(1));
        Assert.False(rules.TryValidate("kill_all_mobs", out _));
        rules.WaveBossDirectorIds = new[] { " " };
        Assert.False(rules.TryValidate("wave_survival", out _));
    }
}
