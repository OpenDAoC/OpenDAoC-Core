using Blackthorn.GameLab;
using DOL.Database;
using DOL.GS;
using DOL.GS.SalvageCalc;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class DarknessFallsRecoveredGameLabTests
{
    [Fact]
    public void Recovered_drop_keeps_merchant_identity_and_records_progression_metadata()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate merchantItem = CreateMerchantSword(game, "Exceptional Maligned Avernal Great Sword", 20, 37);
        merchantItem.Bonus1 = 18;

        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(
            merchantItem, 20, "EmeraldSeal", eRealm.Midgard);
        DbInventoryItem recoveredItem = GameInventoryItem.Create(drop);
        DarknessFallsMerchantDropService.InitializeDroppedItem(recoveredItem, drop);
        game.GiveItem(game.SpawnPlayer(builder => builder
            .Named("Recovery Tester")
            .InRealm(eRealm.Midgard)
            .AtLevel(20)), recoveredItem);

        Assert.Equal("Recovered Exceptional Maligned Avernal Great Sword", recoveredItem.Name);
        Assert.Equal(20, recoveredItem.Level);
        Assert.Equal(10, recoveredItem.Bonus1);
        Assert.Equal(merchantItem.Price, recoveredItem.Price);
        Assert.True(DarknessFallsMerchantDropService.IsDormantDrop(recoveredItem));
        Assert.Equal(36, DarknessFallsMerchantDropService.GetLevelCap(recoveredItem));
        Assert.Equal("EmeraldSeal", DarknessFallsMerchantDropService.GetSealId(recoveredItem));
        Assert.Equal(merchantItem.Id_nb, DarknessFallsMerchantDropService.GetSourceItemId(recoveredItem));
        Assert.Empty(game.Report.Errors);
    }

    [Theory]
    [InlineData("Exceptional Maligned Avernal Great Sword", "EmeraldSeal", 5, 1)]
    [InlineData("Superior Maligned Avernal Great Sword", "SapphireSeal", 11, 2)]
    [InlineData("Exquisite Maligned Avernal Great Sword", "DiamondSeal", 33, 8)]
    public void Unused_recovered_weapon_salvages_for_one_quarter_of_the_normal_DF_yield(
        string itemName, string sealId, int expectedNormal, int expectedRecovered)
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Salvage Tester")
            .InRealm(eRealm.Midgard)
            .AtLevel(50));
        DbItemTemplate merchantItem = CreateMerchantSword(game, itemName, 20, 49);
        DbInventoryItem normalItem = GameInventoryItem.Create(merchantItem);
        DbInventoryItem recoveredItem = CreateRecoveredItem(merchantItem, 50, sealId, eRealm.Midgard);
        var calculator = new DarknessFallsSalvageCalculator();

        SalvageReturn normal = calculator.GetSalvage(player.Value, normalItem);
        SalvageReturn recovered = calculator.GetSalvage(player.Value, recoveredItem);

        Assert.Equal(expectedNormal, normal.Count);
        Assert.Equal(expectedRecovered, recovered.Count);
        Assert.Equal(normal.ID, recovered.ID);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Recovered_weapon_that_has_seen_combat_gets_the_normal_DF_salvage_yield()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Salvage Tester")
            .InRealm(eRealm.Midgard)
            .AtLevel(50));
        DbItemTemplate merchantItem = CreateMerchantSword(game, "Exceptional Maligned Avernal Great Sword", 20, 37);
        DbInventoryItem normalItem = GameInventoryItem.Create(merchantItem);
        DbInventoryItem recoveredItem = CreateRecoveredItem(merchantItem, 20, "EmeraldSeal", eRealm.Midgard);
        normalItem.SalvageWornPercent = 1;
        recoveredItem.SalvageWornPercent = 1;
        var calculator = new DarknessFallsSalvageCalculator();

        SalvageReturn normal = calculator.GetSalvage(player.Value, normalItem);
        SalvageReturn recovered = calculator.GetSalvage(player.Value, recoveredItem);

        Assert.Equal(5, normal.Count);
        Assert.Equal(normal.Count, recovered.Count);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Recovered_item_vendor_value_uses_the_seal_price_as_copper()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(builder => builder
            .Named("Merchant Tester")
            .InRealm(eRealm.Midgard)
            .AtLevel(50));
        DbItemTemplate merchantItem = CreateMerchantSword(game, "Exceptional Maligned Avernal Great Sword", 20, 37);
        DbInventoryItem recoveredItem = CreateRecoveredItem(merchantItem, 20, "EmeraldSeal", eRealm.Midgard);
        var merchant = new GameMerchant();

        long offer = merchant.OnPlayerAppraise(player.Value, recoveredItem, silent: true);

        Assert.Equal(20, recoveredItem.Price);
        Assert.Equal(10, offer);
        Assert.Empty(game.Report.Errors);
    }

    private static DbItemTemplate CreateMerchantSword(GameLabWorld game, string name, long sealPrice, int level)
    {
        DbItemTemplate item = game.CreateItemTemplate($"gamelab-df-{Guid.NewGuid():N}", name);
        item.Object_Type = (int)eObjectType.Sword;
        item.Item_Type = (int)eInventorySlot.TwoHandWeapon;
        item.Realm = (int)eRealm.Midgard;
        item.Level = level;
        item.Price = sealPrice;
        return item;
    }

    private static DbInventoryItem CreateRecoveredItem(
        DbItemTemplate merchantItem, int playerLevel, string sealId, eRealm realm)
    {
        DarknessFallsMerchantDrop drop = DarknessFallsMerchantDropService.CreateDrop(
            merchantItem, playerLevel, sealId, realm);
        DbInventoryItem item = GameInventoryItem.Create(drop);
        DarknessFallsMerchantDropService.InitializeDroppedItem(item, drop);
        return item;
    }
}
