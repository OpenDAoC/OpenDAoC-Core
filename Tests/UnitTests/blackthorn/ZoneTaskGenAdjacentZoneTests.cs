using Blackthorn.GS;

namespace Blackthorn.UnitTests;

public sealed class ZoneTaskGenAdjacentZoneTests
{
    // Production zones/regions snapshot queried 2026-08-21. Coordinates are the raw
    // zones.OffsetX/OffsetY/Width/Height values, scaled uniformly by the server at load time.
    private static readonly ZoneTaskGen.ZoneBounds[] HiberniaZones =
    {
        Zone(214, 241, 51, 35),
        Zone(211, 241, 39, 43),
        Zone(212, 241, 47, 43),
        Zone(203, 241, 27, 51),
        Zone(207, 241, 35, 51),
        Zone(210, 241, 47, 51),
        Zone(200, 241, 39, 59),
        Zone(206, 241, 47, 59),
        Zone(208, 241, 55, 59),
        Zone(201, 241, 39, 67),
        Zone(202, 241, 35, 75),
        Zone(216, 241, 43, 79),
        Zone(204, 241, 35, 83),
        Zone(205, 241, 43, 87),
    };

    [Fact]
    [Trait("Category", "Unit")]
    public void Breifine_FirstLayerMatchesLiveBorderingZones()
    {
        IReadOnlyList<IReadOnlyList<ushort>> layers =
            ZoneTaskGen.BuildAdjacentZoneSearchLayers(212, HiberniaZones);

        Assert.Equal(new ushort[] { 210, 211, 214 }, layers[0]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Breifine_SearchExpandsOneConnectedLayerAtATime()
    {
        IReadOnlyList<IReadOnlyList<ushort>> layers =
            ZoneTaskGen.BuildAdjacentZoneSearchLayers(212, HiberniaZones);

        Assert.Equal(new ushort[] { 206, 207 }, layers[1]);
        Assert.Equal(new ushort[] { 200, 203, 208 }, layers[2]);
        Assert.Equal(new ushort[] { 201 }, layers[3]);
        Assert.Equal(new ushort[] { 202 }, layers[4]);
        Assert.Equal(new ushort[] { 204, 216 }, layers[5]);
        Assert.Equal(new ushort[] { 205 }, layers[6]);
        Assert.Equal(HiberniaZones.Length - 1, layers.SelectMany(layer => layer).Distinct().Count());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SearchDoesNotCrossRegionBoundaryEvenWhenBoundsTouch()
    {
        ZoneTaskGen.ZoneBounds[] zones =
        {
            new(1, 100, 0, 0, 8, 8),
            new(2, 100, 8, 0, 8, 8),
            new(3, 200, 16, 0, 8, 8),
        };

        IReadOnlyList<IReadOnlyList<ushort>> layers =
            ZoneTaskGen.BuildAdjacentZoneSearchLayers(1, zones);

        Assert.Equal(new ushort[] { 2 }, Assert.Single(layers));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SearchRejectsGapsCornerOnlyContactsAndDisabledZones()
    {
        ZoneTaskGen.ZoneBounds[] zones =
        {
            new(1, 100, 0, 0, 8, 8),
            new(2, 100, 9, 0, 8, 8),
            new(3, 100, 8, 8, 8, 8),
            new(4, 100, 8, 0, 8, 8, false),
        };

        IReadOnlyList<IReadOnlyList<ushort>> layers =
            ZoneTaskGen.BuildAdjacentZoneSearchLayers(1, zones);

        Assert.Empty(layers);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SearchVisitsCyclicZoneGraphOnlyOnce()
    {
        ZoneTaskGen.ZoneBounds[] zones =
        {
            new(1, 100, 0, 0, 8, 8),
            new(2, 100, 8, 0, 8, 8),
            new(3, 100, 0, 8, 8, 8),
            new(4, 100, 8, 8, 8, 8),
        };

        IReadOnlyList<IReadOnlyList<ushort>> layers =
            ZoneTaskGen.BuildAdjacentZoneSearchLayers(1, zones);

        Assert.Equal(new ushort[] { 2, 3 }, layers[0]);
        Assert.Equal(new ushort[] { 4 }, layers[1]);
        Assert.Equal(3, layers.SelectMany(layer => layer).Distinct().Count());
    }

    private static ZoneTaskGen.ZoneBounds Zone(ushort id, ushort regionId, int x, int y)
        => new(id, regionId, x, y, 8, 8);
}
