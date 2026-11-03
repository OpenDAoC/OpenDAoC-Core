using DOL.GS;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class ExplorationProgressServiceTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void IsNamedTomeZoneForRealm_RejectsStonehengeBarrowsForMidgardPlayer()
    {
        Zone stonehengeBarrows = CreateDungeonZone(zoneId: 19, regionId: 20, "Stonehenge Barrows");
        Zone nisseLair = CreateDungeonZone(zoneId: 129, regionId: 129, "Nisse's Lair");

        Assert.False(IsNamedTomeZoneForRealm(stonehengeBarrows, eRealm.Midgard));
        Assert.True(IsNamedTomeZoneForRealm(nisseLair, eRealm.Midgard));
    }

    private static bool IsNamedTomeZoneForRealm(Zone zone, eRealm realm)
    {
        MethodInfo method = typeof(ExplorationProgressService).GetMethod(
            "IsNamedTomeZoneForRealm",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        return (bool)method.Invoke(null, [zone, realm])!;
    }

    private static Zone CreateDungeonZone(ushort zoneId, ushort regionId, string description)
    {
        var region = new Region(new RegionData
        {
            Id = regionId,
            Name = description,
            Description = description,
            Mobs = []
        });
        return new Zone(
            region,
            zoneId,
            description,
            0,
            0,
            65536,
            65536,
            zoneId,
            false,
            0,
            false,
            0,
            0,
            0,
            0,
            (byte)eRealm.None,
            true);
    }
}
