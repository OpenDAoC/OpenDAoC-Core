using Blackthorn.GameLab;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class RestedLinkDeathRefillTests
{
    [Fact]
    public void Logging_in_again_without_a_clean_quit_does_not_refill_the_rested_pool()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Restedtester");
        DbRestedExperience rested = player.Value.RestedExperience;
        rested.LastLogoutTime = DateTime.Now.AddHours(-24);
        rested.RestedBuffer = 0;

        // First login after a day offline.
        RestedExperienceUtil.ApplyRestedExperience(player.Value);
        long afterFirstLogin = rested.RestedBuffer;
        Assert.True(afterFirstLogin > 0, "A day offline should earn some rested buffer.");

        // The session ends in a link death, so the Quit handler never stores a new logout time
        // before the character is saved. The next login reads back the stored row.
        DbRestedExperience stored = DOL.GS.GameServer.Database.SelectObject<DbRestedExperience>(
            DB.Column("CharacterId").IsEqualTo(player.Value.InternalID));
        Assert.NotNull(stored);
        Assert.True(stored.LastLogoutTime > DateTime.Now.AddMinutes(-1),
            $"The stored reference time should have moved to the login, but was {stored.LastLogoutTime:O}.");

        RestedExperienceUtil.ApplyRestedExperience(player.Value);

        Assert.Equal(afterFirstLogin, rested.RestedBuffer);
    }
}
