using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

[Collection("bot-server")]
public sealed class AutoBotGuildTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(250, 2)]
    [InlineData(1000, 10)]
    public void OneGuildPerHundredBotsOfARealm(int bots, int guilds)
        => Assert.Equal(guilds, AutoBotGuilds.MaxGuilds(bots));

    [Fact]
    public void FunnyNamesAreValidGuildNames()
    {
        Random random = new(7);
        HashSet<string> names = new();
        for (int i = 0; i < 2000; i++)
        {
            string name = AutoBotGuilds.FunnyName(n => random.Next(n));
            Assert.NotNull(name);
            Assert.True(name.Length <= GuildMgr.GUILD_NAME_MAX_LENGTH, name);
            Assert.True(GuildMgr.IsValidGuildName(name), name);
            names.Add(name);
        }
        Assert.True(names.Count > 200);
    }
}
