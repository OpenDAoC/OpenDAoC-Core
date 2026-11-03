using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RealmSwitchingPolicyTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CanAccessRvR_AllowsSameRealmActiveTimer()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-10));

        bool actual = RealmSwitchingPolicy.CanAccessRvR(true, false, eRealm.Midgard, timer, now, 60);

        Assert.True(actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanAccessRvR_BlocksDifferentRealmActiveTimer()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-10));

        bool actual = RealmSwitchingPolicy.CanAccessRvR(true, false, eRealm.Albion, timer, now, 60);

        Assert.False(actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanAccessRvR_AllowsExpiredTimer()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-61));

        bool actual = RealmSwitchingPolicy.CanAccessRvR(true, false, eRealm.Albion, timer, now, 60);

        Assert.True(actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanAccessRvR_AllowsStaff()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-10));

        bool actual = RealmSwitchingPolicy.CanAccessRvR(true, true, eRealm.Albion, timer, now, 60);

        Assert.True(actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanAccessRvR_AllowsWhenDisabled()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-10));

        bool actual = RealmSwitchingPolicy.CanAccessRvR(false, false, eRealm.Albion, timer, now, 60);

        Assert.True(actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanAccessRvR_AllowsWithoutTimer()
    {
        DateTime now = DateTime.UtcNow;

        bool actual = RealmSwitchingPolicy.CanAccessRvR(true, false, eRealm.Albion, RealmTimerSnapshot.Empty, now, 60);

        Assert.True(actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetStampAction_StampsWithoutTimer()
    {
        DateTime now = DateTime.UtcNow;

        ERealmTimerStamp actual = RealmSwitchingPolicy.GetStampAction(RealmTimerSnapshot.Empty, eRealm.Albion, now, 60, TimeSpan.FromMinutes(3));

        Assert.Equal(ERealmTimerStamp.Start, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetStampAction_StampsExpiredTimerForAnotherRealm()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-61));

        ERealmTimerStamp actual = RealmSwitchingPolicy.GetStampAction(timer, eRealm.Albion, now, 60, TimeSpan.FromMinutes(3));

        Assert.Equal(ERealmTimerStamp.Start, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetStampAction_RefreshesOwnRealmTimerPastInterval()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Albion, now.AddMinutes(-55));

        ERealmTimerStamp actual = RealmSwitchingPolicy.GetStampAction(timer, eRealm.Albion, now, 60, TimeSpan.FromMinutes(3));

        Assert.Equal(ERealmTimerStamp.Refresh, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetStampAction_SkipsOwnRealmTimerWithinInterval()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Albion, now.AddMinutes(-2));

        ERealmTimerStamp actual = RealmSwitchingPolicy.GetStampAction(timer, eRealm.Albion, now, 60, TimeSpan.FromMinutes(3));

        Assert.Equal(ERealmTimerStamp.None, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetStampAction_KeepsActiveTimerForAnotherRealm()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot timer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-30));

        ERealmTimerStamp actual = RealmSwitchingPolicy.GetStampAction(timer, eRealm.Albion, now, 60, TimeSpan.FromMinutes(3));

        Assert.Equal(ERealmTimerStamp.None, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetEffectiveTimer_UsesDeviceTimerBeforeAccountTimer()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot accountTimer = new RealmTimerSnapshot((int)eRealm.Albion, now.AddMinutes(-10));
        RealmTimerSnapshot deviceTimer = new RealmTimerSnapshot((int)eRealm.Midgard, now.AddMinutes(-20));

        RealmTimerSnapshot actual = RealmSwitchingPolicy.GetEffectiveTimer(accountTimer, deviceTimer);

        Assert.Equal((int)eRealm.Midgard, actual.Realm);
        Assert.Equal(deviceTimer.LastCombatAt, actual.LastCombatAt);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetEffectiveTimer_UsesAccountTimerWhenDeviceTimerIsMissing()
    {
        DateTime now = DateTime.UtcNow;
        RealmTimerSnapshot accountTimer = new RealmTimerSnapshot((int)eRealm.Albion, now.AddMinutes(-10));

        RealmTimerSnapshot actual = RealmSwitchingPolicy.GetEffectiveTimer(accountTimer, RealmTimerSnapshot.Empty);

        Assert.Equal((int)eRealm.Albion, actual.Realm);
        Assert.Equal(accountTimer.LastCombatAt, actual.LastCombatAt);
    }
}
