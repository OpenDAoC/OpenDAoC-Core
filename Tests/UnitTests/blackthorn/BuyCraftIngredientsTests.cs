namespace Blackthorn.UnitTests;

public sealed class BuyCraftIngredientsTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void MerchantPurchases_DoNotCallTownPurchaseTracking()
    {
        string source = File.ReadAllText(GetGameMerchantPath()).ReplaceLineEndings("\n");

        Assert.Contains("/*\n\t\tprivate void TrackTownPurchase", source);
        Assert.DoesNotContain("\n\t\t\t\tTrackTownPurchase(player, item);", source);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuyIngredientsEndpoint_UsesMerchantPurchaseWithoutTrackingOption()
    {
        string endpointPath = Path.Combine(
            FindRepoRoot(),
            "GameServer",
            "blackthorn",
            "api",
            "craft",
            "BuyCraftIngredients.cs");
        string source = File.ReadAllText(endpointPath);

        Assert.DoesNotContain("trackTownPurchase", source);
    }

    private static string GetGameMerchantPath() =>
        Path.Combine(FindRepoRoot(), "GameServer", "gameobjects", "GameMerchant.cs");

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "api", "craft", "BuyCraftIngredients.cs")) &&
                File.Exists(Path.Combine(directory.FullName, "Tests", "UnitTests", "blackthorn", "Blackthorn.UnitTests.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root from test output directory.");
    }
}
