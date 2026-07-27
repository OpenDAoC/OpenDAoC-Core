using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class LauncherQueuePolicyTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void OnlyElevatedAccounts_BypassTheQueue()
    {
        Assert.False(LauncherQueueService.IsQueueBypassAccount(new DbAccount
        {
            IsTester = true
        }));

        Assert.True(LauncherQueueService.IsQueueBypassAccount(new DbAccount
        {
            PrivLevel = 2
        }));

        Assert.False(LauncherQueueService.IsQueueBypassAccount(new DbAccount()));
        Assert.False(LauncherQueueService.IsQueueBypassAccount(null));
    }
}
