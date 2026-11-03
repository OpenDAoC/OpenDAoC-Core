using System.Numerics;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class CampDangerIndexTests
{
    [Fact]
    public void LocalDangerLookupMatchesFullDistanceChecksAcrossRegionsAndNegativeCoordinates()
    {
        const int radius = 2500;
        CampDangerIndex index = new(radius);
        List<(ushort Region, Vector3 Position)> threats = new();
        Random random = new(7919);
        for (int i = 0; i < 600; i++)
        {
            ushort region = (ushort)(i % 2 + 1);
            Vector3 point = new(random.Next(-50_000, 50_000), random.Next(-50_000, 50_000), 0);
            threats.Add((region, point));
            index.Add(region, point);
        }
        for (int i = 0; i < 1000; i++)
        {
            ushort region = (ushort)(i % 3 + 1);
            Vector3 center = new(random.Next(-50_000, 50_000), random.Next(-50_000, 50_000), 0);
            bool expected = !threats.Any(t => t.Region == region
                && Vector2.DistanceSquared(new(center.X, center.Y), new(t.Position.X, t.Position.Y)) < radius * radius);
            Assert.Equal(expected, index.IsSafe(region, center));
        }
    }

    [Fact]
    public void DangerRadiusIsStrictAndCrossesCellBoundaries()
    {
        CampDangerIndex index = new(2500);
        Assert.True(index.IsSafe(1, Vector3.Zero));
        index.Add(1, new(-1, -1, 5000));
        Assert.False(index.IsSafe(1, new(2498, -1, 0)));
        Assert.True(index.IsSafe(1, new(2499, -1, 0)));
        Assert.False(index.IsSafe(1, new(-2500, -1, 0)));
        Assert.True(index.IsSafe(1, new(-2501, -1, 0)));
        Assert.True(index.IsSafe(2, new(-1, -1, 0)));
    }
}
