using System.IO;
using System.Linq;
using Blackthorn.GS;
using Blackthorn.GS.NpcDirector;

namespace Blackthorn.UnitTests;

public class TimeTrialHeraldTests
{
    private static readonly string[] Portals = { "Avalon Marsh", "Gotar", "Shannon Estuary" };

    [Theory]
    [InlineData("albion/camelot-time-trials-herald.npc.xml", 10, 1, "Avalon Marsh")]
    [InlineData("midgard/jordheim-time-trials-herald.npc.xml", 101, 2, "Gotar")]
    [InlineData("hibernia/tir-na-nog-time-trials-herald.npc.xml", 201, 3, "Shannon Estuary")]
    public void HeraldsSpawnInTheirCapitalAndOnlyPointToTheirRealmsPortal(string file, int regionId, int realm, string portal)
    {
        string path = Path.Combine(FindRepoRoot(), "npc-director", "towns", file);
        NpcDirectorDefinition herald = NpcDirectorXmlLoader.LoadFile(path);

        Assert.Equal(DirectorVisibility.Live, herald.Visibility);
        Assert.True(herald.Passive);
        Assert.Equal(realm, herald.Realm);
        Assert.Equal(regionId, herald.Spawn.RegionId);

        string dialogue = string.Join(" ", herald.Events.SelectMany(e => e.Actions)
            .Select(action => action.Text ?? action.Value ?? string.Empty));
        Assert.Contains($"Time Trials Portal in {portal}", dialogue);
        foreach (string other in Portals.Where(p => p != portal))
            Assert.DoesNotContain(other, dialogue);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo dir = new(System.AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "npc-director")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("npc-director");
    }
}
