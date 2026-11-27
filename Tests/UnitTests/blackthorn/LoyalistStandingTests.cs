using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace Blackthorn.UnitTests;

public sealed class LoyalistStandingTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    public void ChannelMembershipComesFromTheOathRatherThanRank(int rank)
    {
        Assert.Equal(0, RealmStandingBonusMgr.BuildBonusTable(rank, null).Values[(int)EStandingBonus.StandingChannel]);
        Assert.Equal(1, RealmStandingBonusMgr.BuildBonusTable(rank, null, isSworn: true).Values[(int)EStandingBonus.StandingChannel]);
    }

    [Theory]
    [InlineData(eRealm.Albion)]
    [InlineData(eRealm.Midgard)]
    [InlineData(eRealm.Hibernia)]
    public void RebuildingAfterSwearingAndForsakingAddsAndRemovesOnlyTheSwornChannel(eRealm realm)
    {
        RealmStandingState state = new("loyalist-test") { Account = new DBRealmStandingAccount() };
        // Even a high unsworn or flexible rank must not silently open the channel.
        for (int r = 1; r < RealmStandingState.RealmSlots; r++)
            state.SetRow(r, new DBRealmStanding { Rank = 8, Realm = (byte)r });

        state.RebuildAllBonuses();
        AssertNoChannels(state);
        state.Account.SwornRealm = (byte)realm;
        state.RebuildAllBonuses();
        for (int r = 1; r < RealmStandingState.RealmSlots; r++)
            Assert.Equal(r == (int)realm ? 1 : 0, state.GetBonusTable(r).Values[(int)EStandingBonus.StandingChannel]);

        state.Account.SwornRealm = 0;
        state.RebuildBonuses((int)realm);
        AssertNoChannels(state);
        state.Account.StandingMode = (byte)EStandingMode.Flexible;
        state.RebuildAllBonuses();
        AssertNoChannels(state);
    }

    [Fact]
    public void AutomaticRewardsMoveDownWithoutMovingStoredChoices()
    {
        Assert.Equal(EStandingBonus.StandingMerchant, RealmStandingCatalog.GetAutomatic(6)[0].Bonus);
        Assert.Equal(EStandingBonus.AccountVault, RealmStandingCatalog.GetAutomatic(7)[0].Bonus);
        Assert.Equal(EStandingBonus.RoyalRealmCosmetics, RealmStandingCatalog.GetAutomatic(8)[0].Bonus);
        for (int rank = 1; rank <= RealmStandingCatalog.MaxRank; rank++)
            Assert.DoesNotContain(RealmStandingCatalog.GetAutomatic(rank), g => g.Bonus == EStandingBonus.StandingChannel);

        Assert.True(RealmStandingCatalog.TryGetChoice(6, EStandingBonus.MasterpieceChance, out _));
        Assert.True(RealmStandingCatalog.TryGetChoice(7, EStandingBonus.RealmPointSharing, out _));
        Assert.True(RealmStandingCatalog.TryGetChoice(8, EStandingBonus.ExtractionCrafter, out _));
        Assert.Equal(0, RealmStandingBonusMgr.BuildBonusTable(6, null).Values[(int)EStandingBonus.AccountVault]);
        Assert.Equal(1, RealmStandingBonusMgr.BuildBonusTable(7, null).Values[(int)EStandingBonus.AccountVault]);
        Assert.Equal(0, RealmStandingBonusMgr.BuildBonusTable(7, null).Values[(int)EStandingBonus.RoyalRealmCosmetics]);
        Assert.Equal(1, RealmStandingBonusMgr.BuildBonusTable(8, null).Values[(int)EStandingBonus.RoyalRealmCosmetics]);
    }

    [Theory]
    [InlineData("royal_realm_cosmetic_example", true)]
    [InlineData("dbe_598475", false)]
    [InlineData("zonetome_247", false)]
    [InlineData(null, false)]
    public void RoyalCosmeticPurchaseGateDoesNotRetierExistingMerchantStock(string? templateId, bool expected)
    {
        Assert.Equal(expected, GameVeilDustMerchant.IsRoyalRealmCosmetic(templateId!));
    }

    [Fact]
    public void RoyalSkinPurchaseRequiresRankEightWithoutRetieringOrdinaryStock()
    {
        bool oldEnabled = Properties.REALM_STANDING_ENABLED;
        try
        {
            Properties.REALM_STANDING_ENABLED = true;
            BTPlayer player = Player("MerchantLoyalist", eRealm.Albion, true);
            player.RealmStanding.SetRow((int)eRealm.Albion, new DBRealmStanding { Rank = 6 });
            player.RealmStanding.RebuildAllBonuses();
            Assert.True(GameVeilDustMerchant.CanPurchaseItem(player, "dbe_598475"));
            Assert.False(GameVeilDustMerchant.CanPurchaseItem(player, "royal_realm_cosmetic_test"));
            player.RealmStanding.SetRow((int)eRealm.Albion, new DBRealmStanding { Rank = 8 });
            player.RealmStanding.RebuildAllBonuses();
            Assert.True(GameVeilDustMerchant.CanPurchaseItem(player, "royal_realm_cosmetic_test"));
        }
        finally { Properties.REALM_STANDING_ENABLED = oldEnabled; }
    }

    private static void AssertNoChannels(RealmStandingState state)
    {
        for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
            Assert.Equal(0, state.GetBonusTable(realm).Values[(int)EStandingBonus.StandingChannel]);
    }

    [Theory]
    [InlineData(eRealm.Albion)]
    [InlineData(eRealm.Midgard)]
    [InlineData(eRealm.Hibernia)]
    public void PledgeAnnouncementIncludesTheNewMemberAndOnlySwornRealmMates(eRealm realm)
    {
        bool oldEnabled = Properties.REALM_STANDING_ENABLED;
        try
        {
            Properties.REALM_STANDING_ENABLED = true;
            BTPlayer pledger = Player("NewLoyalist", realm, true);
            BTPlayer member = Player("ExistingLoyalist", realm, true);
            BTPlayer unsworn = Player("Unsworn", realm, false);
            eRealm otherRealm = realm == eRealm.Albion ? eRealm.Midgard : eRealm.Albion;
            BTPlayer enemy = Player("OtherRealm", otherRealm, true);
            GamePlayer[] members = [pledger, member, unsworn, enemy];

            LoyalistChatService.AnnouncePledge(pledger, realm, members);
            Assert.Single(((DummyPacketLib)pledger.Out).Messages);
            Assert.Single(((DummyPacketLib)member.Out).Messages);
            DummyPacketMessage announcement = ((DummyPacketLib)pledger.Out).Messages[0];
            Assert.Equal($"[Loyalist] NewLoyalist has pledged allegiance to {GlobalConstants.RealmToName(realm)}!", announcement.Text);
            Assert.Equal(eChatType.CT_Chat, announcement.Type);
            Assert.Equal(eChatLoc.CL_ChatWindow, announcement.Location);
            Assert.Equal(announcement, ((DummyPacketLib)member.Out).Messages[0]);
            Assert.Empty(((DummyPacketLib)unsworn.Out).Messages);
            Assert.Empty(((DummyPacketLib)enemy.Out).Messages);

            // Even if callers attempt to announce an unsworn player, nothing leaks.
            LoyalistChatService.AnnouncePledge(unsworn, realm, members);
            Assert.Single(((DummyPacketLib)member.Out).Messages);
        }
        finally { Properties.REALM_STANDING_ENABLED = oldEnabled; }
    }

    private static BTPlayer Player(string name, eRealm realm, bool sworn)
    {
        GameClient client = new(null)
        {
            Account = new DbAccount { Name = name, Language = "EN", Characters = [] },
            Out = new DummyPacketLib()
        };
        BTPlayer player = new(client, new DbCoreCharacter
        {
            Name = name, Realm = (int)realm, Level = 1, Class = (int)eCharacterClass.Armsman
        });
        client.Player = player;
        RealmStandingState state = new(name)
        {
            Account = new DBRealmStandingAccount { SwornRealm = sworn ? (byte)realm : (byte)0 }
        };
        state.SetRow((int)realm, new DBRealmStanding { Rank = 1, Realm = (byte)realm });
        state.RebuildAllBonuses();
        player.RealmStanding = state;
        ((DummyPacketLib)player.Out).Messages.Clear();
        return player;
    }
}
