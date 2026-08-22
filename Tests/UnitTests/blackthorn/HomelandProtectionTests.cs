using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class HomelandProtectionTests
{
    [Theory]
    [InlineData(eRealm.Albion, 240)]
    [InlineData(eRealm.Albion, 241)]
    [InlineData(eRealm.Midgard, 239)]
    [InlineData(eRealm.Midgard, 241)]
    [InlineData(eRealm.Hibernia, 239)]
    [InlineData(eRealm.Hibernia, 240)]
    public void EnemyInNonRvrHomeland_IsDamaged(eRealm playerRealm, ushort regionId)
    {
        Assert.True(HomelandProtection.ShouldDamagePlayer(playerRealm, regionId, isRvRZone: false));
    }

    [Theory]
    [InlineData(eRealm.Albion, 239)]
    [InlineData(eRealm.Midgard, 240)]
    [InlineData(eRealm.Hibernia, 241)]
    public void PlayerInOwnNonRvrHomeland_IsNotDamaged(eRealm playerRealm, ushort regionId)
    {
        Assert.False(HomelandProtection.ShouldDamagePlayer(playerRealm, regionId, isRvRZone: false));
    }

    [Fact]
    public void EnemyInRvrZone_IsNotDamaged()
    {
        Assert.False(HomelandProtection.ShouldDamagePlayer(eRealm.Albion, 240, isRvRZone: true));
    }

    [Fact]
    public void GmInEnemyNonRvrHomeland_IsNotDamaged()
    {
        Assert.False(HomelandProtection.ShouldDamagePlayer(
            eRealm.Hibernia,
            240,
            isRvRZone: false,
            privilegeLevel: (uint)ePrivLevel.GM));
    }

    [Theory]
    [InlineData(eRealm.None, 240)]
    [InlineData(eRealm.Albion, 1)]
    public void NonPlayerRealmOrOtherRegion_IsNotDamaged(eRealm playerRealm, ushort regionId)
    {
        Assert.False(HomelandProtection.ShouldDamagePlayer(playerRealm, regionId, isRvRZone: false));
    }
}
