using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace Blackthorn.UnitTests;

public sealed class BuffCommandLocationPolicyTests
{
    [Theory]
    [InlineData(1, 15, false)] // Open Old Frontiers.
    [InlineData(249, 249, false)] // Darkness Falls away from an entrance.
    [InlineData(238, 299, false)] // Thidranki away from a portal keep.
    [InlineData(1, 1, true)] // Ordinary PvE area.
    public void Location_RestrictsRvrRegions(ushort regionId, ushort zoneId, bool expected)
    {
        var player = CreatePlayer(regionId, zoneId);
        Assert.Equal(expected, BuffCommandLocationPolicy.IsAllowed(player, new DefaultKeepManager()));
    }

    [Theory]
    [InlineData("Castle Sauvage")]
    [InlineData("Snowdonia Fortress")]
    [InlineData("Svasud Faste")]
    [InlineData("Vindsaul Faste")]
    [InlineData("Druim Ligen")]
    [InlineData("Druim Cain")]
    [InlineData("Hibernia's Hadrian's Wall Outpost")]
    [InlineData("Hibernia's Odin's Gate Outpost")]
    [InlineData("Albion's Odin's Gate Outpost")]
    [InlineData("Albion's Emain Macha Outpost")]
    [InlineData("Midgard's Emain Macha Outpost")]
    [InlineData("Midgard's Hadrian's Wall Outpost")]
    public void Location_AllowsExistingFrontierSafeAreas(string description)
    {
        var player = CreatePlayer(1, 15, description);
        Assert.True(BuffCommandLocationPolicy.IsAllowed(player, new DefaultKeepManager()));
    }

    [Theory]
    [InlineData("Darkness Falls Albion Entrance", true)]
    [InlineData("Darkness Falls Midgard Entrance", true)]
    [InlineData("Darkness Falls Hibernia Entrance", true)]
    [InlineData("Castle Sauvage", false)]
    [InlineData("Darkness Falls Albion Entrance Nearby", false)]
    public void Location_OnlyAllowsExactEntranceAreasInDarknessFalls(string description, bool expected)
    {
        var player = CreatePlayer(249, 249, description);
        Assert.Equal(expected, BuffCommandLocationPolicy.IsAllowed(player));
    }

    [Theory]
    [InlineData(1, 15, 2500, true, true)]
    [InlineData(1, 15, 2501, true, false)]
    [InlineData(1, 15, 0, false, false)]
    [InlineData(238, 299, 2500, true, true)]
    [InlineData(238, 299, 2501, true, false)]
    [InlineData(238, 299, 0, false, false)]
    public void Location_UsesExistingPortalKeepRadius(ushort regionId, ushort zoneId, int distance, bool portal, bool expected)
    {
        var player = CreatePlayer(regionId, zoneId);
        var manager = new DefaultKeepManager();
        manager.Keeps.Add(1, new TestKeep(portal)
        {
            DBKeep = new DbKeep { Region = regionId, X = distance, Y = 0 }
        });
        Assert.Equal(expected, BuffCommandLocationPolicy.IsAllowed(player, manager));
    }

    [Fact]
    public void Location_AllowsPlayerInsidePortalKeepArea()
    {
        var player = CreatePlayer(238, 299);
        var manager = new DefaultKeepManager();
        var portalKeep = new TestKeep(true)
        {
            DBKeep = new DbKeep { Name = "Hibernia Portal Keep", Region = 238, X = 3000, Y = 0 }
        };
        manager.Keeps.Add(1, portalKeep);
        ((TestRegion)player.CurrentRegion).TestAreas.Add(new KeepArea(portalKeep));

        Assert.True(BuffCommandLocationPolicy.IsAllowed(player, manager));
    }

    [Theory]
    [InlineData(1, 15)]
    [InlineData(249, 249)]
    [InlineData(238, 299)]
    public void Location_PreservesStaffBypass(ushort regionId, ushort zoneId)
    {
        var player = CreatePlayer(regionId, zoneId);
        player.Client.Account.PrivLevel = (uint)ePrivLevel.GM;
        Assert.True(BuffCommandLocationPolicy.IsAllowed(player));
    }

    [Fact]
    public void LiveSwap_RevalidatesLocationAfterLeavingEntrance_BeforeLoadingSpecs()
    {
        var player = CreatePlayer(249, 249, "Darkness Falls Albion Entrance");
        Assert.True(SpecSwapService.TryValidateLiveSwapState(player, out _));

        ((TestRegion)player.CurrentRegion).TestAreas.Clear();

        Assert.False(SpecSwapService.TryValidateSwap(player, 2, out string message));
        Assert.Contains("only allowed where /buff can be used", message);
        Assert.False(player.TryActivateSpecWithoutLogout(2, out message));
        Assert.Contains("only allowed where /buff can be used", message);
    }

    private static TestPlayer CreatePlayer(ushort regionId, ushort zoneId, string? area = null)
    {
        var region = new TestRegion(regionId);
        region.Zones.Add(new Zone(region, zoneId, "Test zone", 0, 0, 65536, 65536,
            zoneId, false, 0, false, 0, 0, 0, 0, 0, true));
        if (area != null)
            region.TestAreas.Add(new Area.Circle(area, 0, 0, 0, 100));

        return new TestPlayer { CurrentRegion = region, ObjectState = GameObject.eObjectState.Active };
    }

    private sealed class TestPlayer : BTPlayer
    {
        public TestPlayer() : base(new TestClient
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "location-test", PrivLevel = (uint)ePrivLevel.Player, Language = "EN", Characters = [] }
        }, new DbCoreCharacter { Name = "LocationTest", Level = 50, Class = (int)eCharacterClass.Armsman }) { }

        public override bool IsAlive => true;
    }

    private sealed class TestClient() : GameClient(null)
    {
        public override eClientState ClientState { get; set; } = eClientState.Playing;
    }

    private sealed class TestRegion(ushort id) : Region(new RegionData
    {
        Id = id, Name = "Test region", Description = "Test region", Mobs = []
    })
    {
        public List<IArea> TestAreas { get; } = [];
        public override List<IArea> GetAreasOfSpot(IPoint3D point) => TestAreas;
    }

    private sealed class TestKeep(bool portal) : GameKeep
    {
        public override bool IsPortalKeep => portal;
    }
}
