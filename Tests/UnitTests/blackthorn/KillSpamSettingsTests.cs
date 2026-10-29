using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class KillSpamSettingsTests
{
    [Theory]
    [InlineData(KillSpamMode.Global, false, false, true)] // Capital/PvE observer.
    [InlineData(KillSpamMode.Global, true, false, true)]
    [InlineData(KillSpamMode.Pvp, false, false, false)]
    [InlineData(KillSpamMode.Pvp, true, false, true)] // Another frontier zone.
    [InlineData(KillSpamMode.Zone, true, false, false)]
    [InlineData(KillSpamMode.Zone, true, true, true)]
    [InlineData(KillSpamMode.Off, true, true, false)]
    [InlineData(KillSpamMode.Off, false, false, false)]
    public void FrontierMessages_RespectRecipientPreference(KillSpamMode mode, bool pvp, bool sameZone, bool expected)
        => Assert.Equal(expected, KillSpamSettingsService.ShouldReceive(mode, pvp, sameZone));

    [Theory]
    [InlineData("GLOBAL", KillSpamMode.Global)]
    [InlineData(" pvp ", KillSpamMode.Pvp)]
    [InlineData("zone", KillSpamMode.Zone)]
    [InlineData("off", KillSpamMode.Off)]
    public void CommandAndApi_UseTheSameModes(string text, KillSpamMode expected)
    {
        Assert.True(KillSpamSettingsService.TryParse(text, out var actual));
        Assert.Equal(expected, actual);
        Assert.True(KillSpamSettingsService.TryParse(KillSpamSettingsService.Name(actual), out var roundTrip));
        Assert.Equal(actual, roundTrip);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Global,Pvp")]
    [InlineData("invalid")]
    public void InvalidModes_AreRejected(string? text)
        => Assert.False(KillSpamSettingsService.TryParse(text!, out _));

    [Fact]
    public void ExistingAccountsAndInvalidStoredValues_DefaultToGlobal()
    {
        Assert.Equal(0, new DBAccountSettings().KillSpamMode);
        Assert.Equal(KillSpamMode.Global, KillSpamSettingsService.Normalize(-1));
        Assert.Equal(KillSpamMode.Global, KillSpamSettingsService.Normalize(99));
    }

    [Fact]
    public void CachedPreference_DoesNotRequireAnAccountOrDatabase()
    {
        // With no database configured, reading this must never call the lazy AccountSettings getter.
        var player = CreatePlayer();
        Assert.Equal(KillSpamMode.Global, player.KillSpamMode);
        player.AccountSettings = new DBAccountSettings { KillSpamMode = (int)KillSpamMode.Off };
        Assert.Equal(KillSpamMode.Off, player.KillSpamMode);
        player.AccountSettings = new DBAccountSettings { KillSpamMode = (int)KillSpamMode.Pvp };
        Assert.Equal(KillSpamMode.Pvp, player.KillSpamMode);
    }

    [Fact]
    public void Off_DoesNotMuteYourOwnDeathMessage()
    {
        var player = CreatePlayer();
        player.AccountSettings = new DBAccountSettings { KillSpamMode = (int)KillSpamMode.Off };
        Assert.True(KillSpamSettingsService.ShouldReceive(player, player));
        Assert.False(KillSpamSettingsService.ShouldReceive(player, CreatePlayer()));
    }

    [Theory]
    [InlineData(15, eRealm.Midgard, true)] // Frontier enemy kill.
    [InlineData(15, eRealm.Albion, false)] // Friendly kill.
    [InlineData(15, eRealm.None, false)]
    [InlineData(299, eRealm.Midgard, false)] // Battlegrounds keep existing delivery.
    [InlineData(1, eRealm.Midgard, false)] // No global PvE-zone deaths.
    public void OnlyFrontierEnemyKills_UseTheNewBroadcast(ushort zoneId, eRealm killerRealm, bool expected)
    {
        var region = new Region(new RegionData { Id = 1, Name = "Test", Description = "Test", Mobs = [] });
        region.Zones.Add(new Zone(region, zoneId, "Test", 0, 0, 65536, 65536,
            zoneId, false, 0, false, 0, 0, 0, 0, 0, true));
        var victim = CreatePlayer();
        victim.CurrentRegion = region;
        victim.Realm = eRealm.Albion;
        var killer = CreatePlayer();
        killer.Realm = killerRealm;
        Assert.Equal(expected, KillSpamSettingsService.IsFrontierKill(victim, killer));
        Assert.False(KillSpamSettingsService.IsFrontierKill(victim, new GameNPC { Realm = killerRealm }));
        Assert.False(KillSpamSettingsService.IsFrontierKill(victim, victim));
        Assert.False(KillSpamSettingsService.IsFrontierKill(victim, null!));
    }

    private static BTPlayer CreatePlayer() => new(new GameClient(null)
    {
        Account = new DbAccount { Name = "killspam-test", Language = "EN", Characters = [] },
        Out = new DummyPacketLib()
    }, new DbCoreCharacter
    {
        Name = "KillSpamTest", Level = 50, Class = (int)eCharacterClass.Armsman, Realm = (int)eRealm.Albion
    });
}
