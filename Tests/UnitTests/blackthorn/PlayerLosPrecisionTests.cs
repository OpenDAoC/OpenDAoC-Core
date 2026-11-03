using System.Numerics;
using DOL.GS;

namespace Blackthorn.UnitTests;

[Collection("Server LoS")]
public sealed class PlayerLosPrecisionTests
{
    private sealed class TestMovement : MovementComponent
    {
        internal TestMovement(GamePlayer owner) : base(owner) { }
        internal void Cache(Vector3 position) => _ownerPosition = position;
    }

    [Fact]
    public void PreservesObservedSubunitCoordinatesWithoutAllocations()
    {
        var player = GamePlayer.CreateTestableGamePlayer();
        player.X = 652335; player.Y = 344558; player.Z = 5284;
        var movement = new TestMovement(player);
        Vector3 exact = new(652335.4375f, 344558.71875f, 5284.3667f);
        movement.Cache(exact);
        Assert.True(movement.TryGetPrecisePosition(out var position));
        Assert.Equal(exact, position);
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        int count = 0;
        for (int i = 0; i < 1000; i++) if (movement.TryGetPrecisePosition(out _)) count++;
        Assert.Equal(0, System.GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1000, count);
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 1)]
    public void DirectMoveRejectsStaleCacheUntilForceUpdate(int dx, int dy, int dz)
    {
        var player = GamePlayer.CreateTestableGamePlayer();
        player.X = 100; player.Y = 200; player.Z = 300;
        var movement = new TestMovement(player);
        Assert.False(movement.TryGetPrecisePosition(out _)); // Uninitialized cache.
        movement.Cache(new(100.5f, 200.5f, 300.5f));
        player.X += dx; player.Y += dy; player.Z += dz;
        Assert.False(movement.TryGetPrecisePosition(out var stale));
        Assert.Equal(default, stale);
        movement.ForceUpdatePosition();
        Assert.True(movement.TryGetPrecisePosition(out var reset));
        Assert.Equal(new Vector3(player.X, player.Y, player.Z), reset);
    }

    [Theory]
    [InlineData(float.NaN, 0, 0)]
    [InlineData(0, float.PositiveInfinity, 0)]
    [InlineData(0, 0, float.NegativeInfinity)]
    [InlineData(2147483648f, 0, 0)]
    [InlineData(-4294967296f, 0, 0)]
    public void InvalidCoordinatesNeverEscape(float x, float y, float z)
    {
        var player = GamePlayer.CreateTestableGamePlayer();
        var movement = new TestMovement(player);
        movement.Cache(new(x, y, z));
        Assert.False(movement.TryGetPrecisePosition(out var position));
        Assert.Equal(default, position);
    }

    [Fact]
    public void UsesTruncationTowardZeroAndAllowsExactOrigin()
    {
        var player = GamePlayer.CreateTestableGamePlayer();
        player.X = player.Y = player.Z = 0;
        var movement = new TestMovement(player);
        Assert.True(movement.TryGetPrecisePosition(out var origin));
        Assert.Equal(Vector3.Zero, origin);
        player.X = -10; player.Y = -20; player.Z = -30;
        Vector3 exact = new(-10.75f, -20.5f, -30.25f);
        movement.Cache(exact);
        Assert.True(movement.TryGetPrecisePosition(out var position));
        Assert.Equal(exact, position);
    }
}
