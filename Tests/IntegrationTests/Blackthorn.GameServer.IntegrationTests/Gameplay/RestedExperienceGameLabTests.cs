using Blackthorn.GameLab;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class RestedExperienceGameLabTests
{
    [Theory]
    [InlineData(4, 100, false)]
    [InlineData(5, 150, true)]
    public void Rested_xp_starts_at_level_five(byte level, long expectedExperienceGain, bool spendsBuffer)
    {
        using GameLabWorld game = GameLabWorld.Start();
        var player = game.SpawnPlayer(builder => builder.AtLevel(level)).Value;
        player.RestedExperience.RestedBuffer = RestedExperienceUtil.MAX_RESTED_BUFFER;
        long startingExperience = player.ExperienceForCurrentLevel;
        player.Experience = startingExperience;

        player.GainExperience(eXPSource.Quest, 100);

        Assert.Equal(expectedExperienceGain, player.Experience - startingExperience);
        Assert.Equal(spendsBuffer, player.RestedExperience.RestedBuffer < RestedExperienceUtil.MAX_RESTED_BUFFER);
    }
}
