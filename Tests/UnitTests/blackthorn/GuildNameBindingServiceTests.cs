using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class GuildNameBindingServiceTests
{
    [Fact]
    public void BoundName_OnlyAllowedForBoundAccount()
    {
        GuildNameBindingService.SetBindingsForTests(new Dictionary<string, string> { ["Iron Wolves"] = "owner" });

        try
        {
            Assert.True(GuildNameBindingService.IsAllowed("Iron Wolves", "owner"));
            Assert.True(GuildNameBindingService.IsAllowed("iron wolves", "OWNER"));
            Assert.False(GuildNameBindingService.IsAllowed("IRON WOLVES", "someone"));
            Assert.False(GuildNameBindingService.IsAllowed(" Iron Wolves ", "someone"));
            Assert.True(GuildNameBindingService.IsAllowed("Other Guild", "someone"));
        }
        finally
        {
            GuildNameBindingService.SetBindingsForTests(new Dictionary<string, string>());
        }
    }
}
