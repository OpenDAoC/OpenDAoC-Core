using DOL.GS;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class BuyCraftIngredientsTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void MerchantPurchase_TracksTownPurchaseByDefault()
    {
        MethodInfo method = typeof(GameMerchant).GetMethod(
            nameof(GameMerchant.OnPlayerBuy),
            [typeof(GamePlayer), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool)])
            ?? throw new MissingMethodException(nameof(GameMerchant), nameof(GameMerchant.OnPlayerBuy));

        ParameterInfo trackTownPurchase = method.GetParameters()[5];

        Assert.True(trackTownPurchase.HasDefaultValue);
        Assert.Equal(true, trackTownPurchase.DefaultValue);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuyIngredientsEndpoint_DisablesTownPurchaseTracking()
    {
        string repoRoot = FindRepoRoot();
        string endpointPath = Path.Combine(
            repoRoot,
            "GameServer",
            "blackthorn",
            "api",
            "craft",
            "BuyCraftIngredients.cs");
        string source = File.ReadAllText(endpointPath);

        Assert.Contains("trackTownPurchase: false", source);
    }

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
