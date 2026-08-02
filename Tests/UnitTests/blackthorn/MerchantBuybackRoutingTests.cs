namespace Blackthorn.UnitTests;

public sealed class MerchantBuybackRoutingTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ClientBuyRequestsHandleBuybackBeforeMerchantSpecificPurchaseOverrides()
    {
        string source = File.ReadAllText(GetPath(
            "GameServer",
            "packets",
            "Client",
            "168",
            "PlayerBuyRequestHandler.cs"));

        int buybackGate = source.IndexOf("TryHandleBuybackPurchase", StringComparison.Ordinal);
        int merchantPurchase = source.IndexOf("merchant.OnPlayerBuy", StringComparison.Ordinal);

        Assert.Contains("TryHandleActiveBuybackPurchase", source);
        Assert.True(buybackGate >= 0, "The client buy handler must route buyback requests.");
        Assert.True(merchantPurchase > buybackGate,
            "Buyback must be handled before dispatching to a merchant-specific purchase override.");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuybackModeIsBoundToMerchantInstanceInsteadOfNullableInternalId()
    {
        string source = File.ReadAllText(GetPath("GameServer", "gameobjects", "GameMerchant.cs"));

        Assert.Contains("player.TempProperties.SetProperty(BUYBACK_MODE_PROPERTY, this);", source);
        Assert.Contains("ReferenceEquals(buybackMerchant, this)", source);
    }

    [Theory]
    [InlineData("GameServer/gameobjects/CustomNPC/GameBoatStableMaster.cs")]
    [InlineData("GameServer/gameobjects/CustomNPC/GameStableMaster.cs")]
    [InlineData("GameServer/gameobjects/CustomNPC/BuffMerchant.cs")]
    [InlineData("GameServer/scripts/customnpc/BuffMerchantEvent.cs")]
    [InlineData("GameServer/blackthorn/npcs/TownSupplyMerchant.cs")]
    [InlineData("GameServer/blackthorn/npcs/GameCraftedItemsMerchant.cs")]
    [InlineData("GameServer/blackthorn/npcs/TeleportMerchant.cs")]
    [InlineData("GameServer/scripts/teleporters/OFMerchant.cs")]
    public void SpecializedMerchantPurchasePathsGateBuybackBeforeCustomLogic(string relativePath)
    {
        string source = File.ReadAllText(Path.Combine(FindRepoRoot(), relativePath));

        Assert.Contains("TryHandleBuybackPurchase", source);
    }

    private static string GetPath(params string[] parts) =>
        Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray());

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GameServer", "gameobjects", "GameMerchant.cs")) &&
                File.Exists(Path.Combine(directory.FullName, "Tests", "UnitTests", "blackthorn", "Blackthorn.UnitTests.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root from test output directory.");
    }
}
