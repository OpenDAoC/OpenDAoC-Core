using DOL.Database;
using DOL.GS;
using DOL.GS.ServerRules;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public class StaffLoginAccessTests
{
    [Fact]
    public void MissingAccountIsDenied()
    {
        Assert.False(AbstractServerRules.IsStaffLoginAllowed(null));
    }

    [Theory]
    [InlineData(1u, null, false)]
    [InlineData(1u, "BlackthornSimulator", true)]
    [InlineData(1u, "ordinary-discord-id", false)]
    [InlineData(2u, null, true)]
    [InlineData(3u, null, true)]
    public void StaffLoginPreservesExistingAccess(uint privilege, string? discordId, bool expected)
    {
        var account = new DbAccount
        {
            PrivLevel = privilege,
            DiscordID = discordId
        };

        Assert.Equal(expected, AbstractServerRules.IsStaffLoginAllowed(account));
    }

    [Theory]
    [InlineData(false, true, false, 0, false)]
    [InlineData(true, false, false, 0, false)]
    [InlineData(true, true, false, 0, true)]
    [InlineData(true, false, true, 0, false)]
    [InlineData(true, false, false, 1, true)]
    [InlineData(true, false, false, 2, false)]
    public void LoginFlagUsesAccountAndPrivilegeRulesOnly(bool active, bool accountGrant, bool characterGrant, int minPrivilege, bool expected)
    {
        const string key = "bypass-staff-login";
        var snapshot = new FeatureFlagSnapshot(
            new[] { new DbFeatureFlag { Key = key, IsActive = active, MinPrivLevel = minPrivilege, Revision = 1 } },
            characterGrant ? new[] { new DbFeatureFlagCharacter { FlagKey = key, CharacterId = "character" } } : Array.Empty<DbFeatureFlagCharacter>(),
            accountGrant ? new[] { new DbFeatureFlagAccount { FlagKey = key, AccountName = "player" } } : Array.Empty<DbFeatureFlagAccount>());

        Assert.Equal(expected, snapshot.IsEnabled(FeatureFlagKey.BypassStaffLogin, "player", 1, null));
    }
}
