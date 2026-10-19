using System.IO;
using System.Linq;
using Blackthorn.GS;
using Blackthorn.GS.NpcDirector;

namespace Blackthorn.UnitTests;

public class TimeTrialHeraldTests
{
    [Theory]
    [InlineData("albion/camelot-time-trials-herald.npc.xml", 10, 1)]
    [InlineData("midgard/jordheim-time-trials-herald.npc.xml", 101, 2)]
    [InlineData("hibernia/tir-na-nog-time-trials-herald.npc.xml", 201, 3)]
    public void HeraldsSpawnLiveInTheirCapitalAndPointToThePortals(string file, int regionId, int realm)
    {
        string path = Path.Combine(FindRepoRoot(), "npc-director", "towns", file);
        NpcDirectorDefinition herald = NpcDirectorXmlLoader.LoadFile(path);

        Assert.Equal(DirectorVisibility.Live, herald.Visibility);
        Assert.True(herald.Passive);
        Assert.Equal(realm, herald.Realm);
        Assert.Equal(regionId, herald.Spawn.RegionId);
        Assert.Contains(herald.Events.SelectMany(e => e.Actions), action =>
            (action.Text ?? action.Value ?? string.Empty).Contains("Avalon Marsh (Albion), Gotar (Midgard) or Shannon Estuary (Hibernia)"));
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo dir = new(System.AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "npc-director")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("npc-director");
    }
}
