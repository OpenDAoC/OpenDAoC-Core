using System;
using DOL.GS;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests;

[Collection("Server LoS")]
public sealed class ServerLosDynamicCoverageTests
{
    [Fact]
    public void RegistrationAndRemovalAreIdempotent()
    {
        Zone zone = CreateZone();
        var component = new GameKeepComponent();
        Assert.False(ServerLosDynamicCoverage.IsUnsupported(zone));
        try
        {
            ServerLosDynamicCoverage.Register(component, zone);
            ServerLosDynamicCoverage.Register(component, zone);
            Assert.True(ServerLosDynamicCoverage.IsUnsupported(zone));
            ServerLosDynamicCoverage.Unregister(component);
            Assert.False(ServerLosDynamicCoverage.IsUnsupported(zone));
            ServerLosDynamicCoverage.Unregister(component);
            Assert.False(ServerLosDynamicCoverage.IsUnsupported(zone));
        }
        finally
        {
            ServerLosDynamicCoverage.Unregister(component);
        }
    }

    [Fact]
    public void ZoneRemainsUnsupportedUntilLastDistinctComponentLeaves()
    {
        Zone zone = CreateZone();
        // Object IDs can be reused; lifecycle ownership follows the actual object.
        var first = new GameKeepComponent { ObjectID = 1 };
        var second = new GameKeepComponent { ObjectID = 1 };
        try
        {
            ServerLosDynamicCoverage.Register(first, zone);
            ServerLosDynamicCoverage.Register(second, zone);
            ServerLosDynamicCoverage.Unregister(first);
            Assert.True(ServerLosDynamicCoverage.IsUnsupported(zone));
            ServerLosDynamicCoverage.Unregister(first);
            Assert.True(ServerLosDynamicCoverage.IsUnsupported(zone));
            ServerLosDynamicCoverage.Unregister(second);
            Assert.False(ServerLosDynamicCoverage.IsUnsupported(zone));
        }
        finally
        {
            ServerLosDynamicCoverage.Unregister(first);
            ServerLosDynamicCoverage.Unregister(second);
        }
    }

    [Fact]
    public void SameZoneIdInAnotherRegionInstanceIsIsolated()
    {
        Zone original = CreateZone();
        Zone instance = CreateZone();
        var component = new GameKeepComponent();
        try
        {
            ServerLosDynamicCoverage.Register(component, original);
            Assert.True(ServerLosDynamicCoverage.IsUnsupported(original));
            Assert.False(ServerLosDynamicCoverage.IsUnsupported(instance));
        }
        finally
        {
            ServerLosDynamicCoverage.Unregister(component);
        }
    }

    [Fact]
    public void RegisteringMovedComponentTransfersOnlyItsOwnClaim()
    {
        Zone original = CreateZone();
        Zone destination = CreateZone();
        var moving = new GameKeepComponent();
        var stationary = new GameKeepComponent();
        try
        {
            ServerLosDynamicCoverage.Register(moving, original);
            ServerLosDynamicCoverage.Register(stationary, original);
            ServerLosDynamicCoverage.Register(moving, destination);
            Assert.True(ServerLosDynamicCoverage.IsUnsupported(original));
            Assert.True(ServerLosDynamicCoverage.IsUnsupported(destination));
            ServerLosDynamicCoverage.Unregister(stationary);
            Assert.False(ServerLosDynamicCoverage.IsUnsupported(original));
            Assert.True(ServerLosDynamicCoverage.IsUnsupported(destination));
            ServerLosDynamicCoverage.Unregister(moving);
            Assert.False(ServerLosDynamicCoverage.IsUnsupported(destination));
        }
        finally
        {
            ServerLosDynamicCoverage.Unregister(moving);
            ServerLosDynamicCoverage.Unregister(stationary);
        }
    }

    [Fact]
    public void HotCoverageReadsAllocateNothing()
    {
        Zone zone = CreateZone();
        var component = new GameKeepComponent();
        try
        {
            ServerLosDynamicCoverage.Register(component, zone);
            for (int i = 0; i < 100; i++)
                _ = ServerLosDynamicCoverage.IsUnsupported(zone);

            long before = GC.GetAllocatedBytesForCurrentThread();
            bool covered = false;
            for (int i = 0; i < 1000; i++)
                covered |= ServerLosDynamicCoverage.IsUnsupported(zone);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(covered);
            Assert.Equal(0, allocated);
        }
        finally
        {
            ServerLosDynamicCoverage.Unregister(component);
        }
    }

    private static Zone CreateZone()
    {
        Region region = new(new RegionData { Id = 421, Name = "dynamic LoS test", Mobs = [] });
        return new Zone(region, 99, "dynamic LoS test", 0, 0, 65536, 65536, 99, false, 0, false, 0, 0, 0, 0, 0, true);
    }
}
