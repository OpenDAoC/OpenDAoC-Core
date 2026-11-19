using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class ItemSearchDropSourceTests
{
    [Fact]
    public void SourcesPreserveFirstSpawnOrderAndCaseSensitiveGrouping()
    {
        var sources = ItemSearchEngine.BuildDropSources(
        [
            Npc("wolf", 10), Npc("wolf", 20), Npc("Wolf", 30), Npc("bear", 40), Npc("bear", 50)
        ]);

        Assert.Equal(["wolf", "Wolf", "bear"], sources.Select(source => source.Name));
        Assert.Equal(new byte[] { 10, 30, 40 }, sources.Select(source => source.Level));
        Assert.All(sources, source =>
        {
            Assert.Null(source.ZoneName);
            Assert.Equal(1, source.ZoneID);
        });
    }

    [Fact]
    public void NoSpawnsProduceNoSources()
    {
        Assert.Empty(ItemSearchEngine.BuildDropSources([]));
    }

    private static GameNPC Npc(string name, byte level)
    {
        var npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(npc, new System.Collections.ArrayList());
        npc.Name = name;
        typeof(GameObject).GetField("m_level", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(npc, level);
        return npc;
    }
}
