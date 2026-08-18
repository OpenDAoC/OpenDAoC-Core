using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RealmLoyaltyPolicyTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CanDeclare_BlocksWhenPlayerIsNotInGame()
    {
        RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(new RealmLoyaltyDeclarationContext
        {
            HasPlayer = false,
            Now = DateTime.UtcNow
        });

        Assert.False(result.Allowed);
        Assert.Contains("in game", result.Reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanDeclare_BlocksBelowLevel40()
    {
        RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(DefaultDeclarationContext() with
        {
            PlayerLevel = 39
        });

        Assert.False(result.Allowed);
        Assert.Contains("level 40", result.Reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanDeclare_BlocksWithoutLauncherDevice()
    {
        RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(DefaultDeclarationContext() with
        {
            HasLauncherDevice = false
        });

        Assert.False(result.Allowed);
        Assert.Contains("Blackthorn Launcher", result.Reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanDeclare_BlocksActiveLoyalty()
    {
        RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(DefaultDeclarationContext() with
        {
            HasLatestLoyalty = true,
            LatestRealm = (int)eRealm.Albion,
            LatestStatus = RealmLoyaltyService.StatusActive
        });

        Assert.False(result.Allowed);
        Assert.Contains("already loyal", result.Reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanDeclare_BlocksSameRealmCooldown()
    {
        DateTime now = DateTime.UtcNow;

        RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(DefaultDeclarationContext() with
        {
            Now = now,
            HasLatestLoyalty = true,
            LatestRealm = (int)eRealm.Midgard,
            LatestStatus = RealmLoyaltyService.StatusBroken,
            CanRedeclareSameRealmAt = now.AddDays(1)
        });

        Assert.False(result.Allowed);
        Assert.Contains("this realm again", result.Reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanDeclare_BlocksOtherRealmCooldown()
    {
        DateTime now = DateTime.UtcNow;

        RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(DefaultDeclarationContext() with
        {
            Now = now,
            HasLatestLoyalty = true,
            LatestRealm = (int)eRealm.Albion,
            LatestStatus = RealmLoyaltyService.StatusBroken,
            CanDeclareOtherRealmAt = now.AddDays(1)
        });

        Assert.False(result.Allowed);
        Assert.Contains("another realm", result.Reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanDeclare_AllowsEligiblePlayer()
    {
        RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(DefaultDeclarationContext());

        Assert.True(result.Allowed);
        Assert.Null(result.Reason);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("launcher-hwid", true)]
    [InlineData(" blackthorn-website ", false)]
    [InlineData("BLACKTHORN-WEBSITE", false)]
    [InlineData("HWID Error", false)]
    [InlineData("", false)]
    public void IsRealmLoyaltyLauncherDevice_BlocksWebsiteHwid(string hwidHash, bool expected)
    {
        bool actual = RealmLoyaltyService.IsRealmLoyaltyLauncherDevice(hwidHash);

        Assert.Equal(expected, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void IsRealmLoyaltyLauncherDevice_BlocksNullHwid()
    {
        string hwidHash = null;

        bool actual = RealmLoyaltyService.IsRealmLoyaltyLauncherDevice(hwidHash);

        Assert.False(actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(true, true, 60, 60)]
    [InlineData(false, false, 60, 60)]
    [InlineData(false, true, 60, 30)]
    [InlineData(false, true, 8, 5)]
    public void GetAdviceSlowModeSeconds_AppliesLoyaltyDiscountWithFloor(bool isStaff, bool isLoyalToCurrentRealm, int baseSeconds, int expected)
    {
        int actual = RealmLoyaltyPolicy.GetAdviceSlowModeSeconds(isStaff, isLoyalToCurrentRealm, baseSeconds);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(true, 1, 2, true)]
    [InlineData(false, 0, 2, true)]
    [InlineData(false, 1, 1, true)]
    [InlineData(false, 1, 2, false)]
    public void IsCharacterAllowed_HonorsRealmLock(bool isStaff, int activeLoyaltyRealm, int characterRealm, bool expected)
    {
        bool actual = RealmLoyaltyPolicy.IsCharacterAllowed(isStaff, activeLoyaltyRealm, characterRealm);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(true, 1, eRealm.Midgard, eRealm.Midgard)]
    [InlineData(false, 0, eRealm.Midgard, eRealm.Midgard)]
    [InlineData(false, 1, eRealm.Midgard, eRealm.Albion)]
    [InlineData(false, 2, eRealm.Albion, eRealm.Midgard)]
    public void ResolveSelectedRealm_UsesActiveLoyaltyRealmForPlayers(bool isStaff, int activeLoyaltyRealm, eRealm selectedRealm, eRealm expected)
    {
        eRealm actual = RealmLoyaltyPolicy.ResolveSelectedRealm(isStaff, activeLoyaltyRealm, selectedRealm);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false, 0, 0, "Unsworn", 1, "Loyalist I", 0)]
    [InlineData(true, 0, 1, "Loyalist I", 2, "Loyalist II", 50)]
    [InlineData(true, 49, 1, "Loyalist I", 2, "Loyalist II", 1)]
    [InlineData(true, 50, 2, "Loyalist II", 3, "Loyalist III", 50)]
    [InlineData(true, 100, 3, "Loyalist III", 4, "Loyalist IV", 150)]
    [InlineData(true, 250, 4, "Loyalist IV", 5, "Loyalist V", 250)]
    [InlineData(true, 500, 5, "Loyalist V", 0, "", 0)]
    public void GetTierProgress_UsesPointThresholds(
        bool isActive,
        int loyaltyPoints,
        int expectedTier,
        string expectedTierName,
        int expectedNextTier,
        string expectedNextTierName,
        int expectedPointsToNextTier)
    {
        RealmLoyaltyTierProgress progress = RealmLoyaltyPolicy.GetTierProgress(isActive, loyaltyPoints);

        Assert.Equal(expectedTier, progress.Tier);
        Assert.Equal(expectedTierName, progress.TierName);
        Assert.Equal(expectedNextTier, progress.NextTier);
        Assert.Equal(expectedNextTierName, progress.NextTierName ?? string.Empty);
        Assert.Equal(expectedPointsToNextTier, progress.PointsToNextTier);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, 2, false, RealmLoyaltyConflictAction.None)]
    [InlineData(2, 1, false, RealmLoyaltyConflictAction.None)]
    [InlineData(2, 2, false, RealmLoyaltyConflictAction.CreateWarning)]
    [InlineData(2, 2, true, RealmLoyaltyConflictAction.UpdateWarning)]
    public void GetConflictAction_ReturnsExpectedWarningAction(int deviceAccountCount, int activeRealmCount, bool hasOpenWarning, RealmLoyaltyConflictAction expected)
    {
        DateTime now = DateTime.UtcNow;

        RealmLoyaltyConflictAction actual = RealmLoyaltyPolicy.GetConflictAction(
            deviceAccountCount,
            activeRealmCount,
            hasOpenWarning,
            now.AddHours(1),
            now);

        Assert.Equal(expected, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetConflictAction_DoesNotRevokeExpiredPassiveWarning()
    {
        DateTime now = DateTime.UtcNow;

        RealmLoyaltyConflictAction actual = RealmLoyaltyPolicy.GetConflictAction(2, 2, true, now.AddMinutes(-1), now);

        Assert.Equal(RealmLoyaltyConflictAction.UpdateWarning, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetForeignRealmPlayAction_StartsWarningWhenCountdownHasNotStarted()
    {
        DateTime now = DateTime.UtcNow;

        RealmLoyaltyConflictAction actual = RealmLoyaltyPolicy.GetForeignRealmPlayAction(true, false, DateTime.MaxValue, now);

        Assert.Equal(RealmLoyaltyConflictAction.CreateWarning, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetForeignRealmPlayAction_RevokesExpiredPlayCountdown()
    {
        DateTime now = DateTime.UtcNow;

        RealmLoyaltyConflictAction actual = RealmLoyaltyPolicy.GetForeignRealmPlayAction(true, true, now.AddMinutes(-1), now);

        Assert.Equal(RealmLoyaltyConflictAction.Revoke, actual);
    }

    private static RealmLoyaltyDeclarationContext DefaultDeclarationContext()
    {
        return new RealmLoyaltyDeclarationContext
        {
            HasPlayer = true,
            PlayerLevel = 40,
            PlayerRealm = (int)eRealm.Midgard,
            HasLauncherDevice = true,
            Now = DateTime.UtcNow
        };
    }
}
