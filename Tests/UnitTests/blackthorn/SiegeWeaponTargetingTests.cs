using DOL.GS;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests;

public sealed class SiegeWeaponTargetingTests
{
    [Fact]
    public void RoofCollisionDoesNotReplaceKeepStructures()
    {
        Assert.False(GameSiegeWeapon.ShouldUseRoofCollision(new GameKeepDoor()));
        Assert.False(GameSiegeWeapon.ShouldUseRoofCollision(new GameRelicDoor()));
        Assert.False(GameSiegeWeapon.ShouldUseRoofCollision(new GameKeepComponent()));
    }

    [Fact]
    public void RoofCollisionRemainsEnabledForGroundAndLivingTargets()
    {
        Assert.True(GameSiegeWeapon.ShouldUseRoofCollision(null!));
        Assert.True(GameSiegeWeapon.ShouldUseRoofCollision(new GameNPC()));
    }
}
