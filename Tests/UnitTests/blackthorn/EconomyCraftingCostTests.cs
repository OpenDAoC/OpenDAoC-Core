using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class EconomyCraftingCostTests
{
    private const long Platinum = EconomyGuardOptions.Platinum;
    private static EconomyGain Money(long amount, string account = "crafter", EMoneySource source = EMoneySource.SellItem) =>
        new(account, "character", "Crafter", 45, 2, 240, 100, 200, 300,
            EconomyExploitDetector.ClassifyMoney(source), (int)source, amount, 0, 0, amount);
    private static EconomyGain Spend(long amount, string account = "crafter") =>
        Money(amount, account, EMoneySource.CraftingMaterialPurchase) with { BalanceBefore = amount, BalanceAfter = 0 };

    [Fact]
    public void CraftingAtALossRetainsGrossEvidenceButDoesNotWarnAfterMinuteOrSummaryBoundaries()
    {
        var detector = new EconomyExploitDetector(new());
        Assert.Null(detector.Record(Spend(20 * Platinum), 0));
        var expense = Assert.Single(detector.Sweep(60_000).Summaries);
        Assert.Equal(20 * Platinum, Assert.Single(expense.Sources).Amount);
        Assert.Equal(default, expense.Hour);
        Assert.Null(detector.Record(Money(10 * Platinum), 180_000));
        var sales = Assert.Single(detector.Sweep(240_000).Summaries);
        Assert.Equal(0, sales.Hour.Money);
        Assert.Equal(10 * Platinum, sales.Hour.CraftingCostOffset);
        Assert.Equal(10 * Platinum, Assert.Single(sales.Sources).Amount);
        // Once applied, the offset stays with the sale even after the original expense expires.
        Assert.Null(detector.Record(Money(1, source: EMoneySource.MobKill), 3_660_000));
        Assert.Equal(1, Assert.Single(detector.Sweep(3_660_000).Summaries).Hour.Money);
    }

    [Fact]
    public void SaleProfitWarnsAndStillEscalatesToCriticalWithGrossReceiptsAndAppliedCost()
    {
        var detector = new EconomyExploitDetector(new());
        detector.Record(Spend(2 * Platinum), 0);
        var warning = detector.Record(Money(3 * Platinum), 1)!;
        Assert.False(warning.Critical);
        Assert.Equal(Platinum, warning.Account.Minute.Money);
        Assert.Equal(Platinum, warning.GlobalMoneyMinute);
        Assert.Equal(3 * Platinum, warning.Account.LastGain.Amount);
        Assert.Equal(2 * Platinum, warning.Account.LastGain.CraftingCostOffset);
        var critical = detector.Record(Money(9 * Platinum), 2)!;
        Assert.True(critical.Critical);
        Assert.Equal(10 * Platinum, critical.Account.Minute.Money);
        Assert.Equal(0, critical.Account.LastGain.CraftingCostOffset);
    }

    [Theory]
    [InlineData(EMoneySource.MobKill)]
    [InlineData(EMoneySource.QuestReward)]
    [InlineData(EMoneySource.Unknown)]
    [InlineData(EMoneySource.Trade)]
    public void MaterialSpendingCannotMaskOtherMoneySources(EMoneySource source)
    {
        var detector = new EconomyExploitDetector(new());
        detector.Record(Spend(100 * Platinum), 0);
        var alert = detector.Record(Money(10 * Platinum, source: source), 1)!;
        Assert.NotNull(alert);
        Assert.Equal(0, alert.Account.LastGain.CraftingCostOffset);
        Assert.Equal(source != EMoneySource.Trade, alert.Critical);
        Assert.Null(detector.Record(Money(Platinum), 2)); // Other income did not consume the credit.
        Assert.Equal(Platinum, Assert.Single(detector.Sweep(2).Summaries).Hour.CraftingCostOffset);
    }

    [Fact]
    public void CraftingSpendCannotMaskXpExploits()
    {
        var detector = new EconomyExploitDetector(new());
        detector.Record(Spend(100 * Platinum), 0);
        var critical = detector.Record(Money(100) with
            { Kind = EconomyGainKind.Experience, Source = (int)eXPSource.Crafting, LevelFractions = 10 }, 1)!;
        Assert.True(critical.Critical);
        Assert.Equal(10, critical.Account.Minute.Xp);
    }

    [Fact]
    public void CreditsAreAccountScopedAndSurviveCharacterSwitchesWithoutBeingReusable()
    {
        var detector = new EconomyExploitDetector(new());
        detector.Record(Spend(2 * Platinum, "ACCOUNT"), 0);
        Assert.NotNull(detector.Record(Money(Platinum, "someone-else"), 1));
        Assert.Null(detector.Record(Money(2 * Platinum, "account") with { CharacterId = "alt" }, 2));
        Assert.NotNull(detector.Record(Money(Platinum, "account"), 3));
    }

    [Fact]
    public void OldestCreditsAreUsedFirstAndNewPurchasesDoNotRefreshOldCredit()
    {
        var detector = new EconomyExploitDetector(new());
        detector.Record(Spend(2 * Platinum), 0);
        detector.Record(Spend(3 * Platinum), 60_000);
        Assert.Null(detector.Record(Money(3 * Platinum), 120_000)); // Old 2p + new 1p.
        Assert.Null(detector.Record(Money(2 * Platinum), 3_660_000)); // Remaining new 2p survives.
        Assert.NotNull(detector.Record(Money(Platinum), 3_660_001));

        detector = new(new());
        detector.Record(Spend(2 * Platinum), 0);
        detector.Record(Spend(1), 3_600_000);
        var warning = detector.Record(Money(Platinum + 1), 3_660_000)!;
        Assert.Equal(Platinum, warning.Account.Minute.Money); // New 1c did not refresh the old 2p.
    }

    [Fact]
    public void ConcurrentSalesCannotSpendTheSameCreditTwice()
    {
        var detector = new EconomyExploitDetector(new());
        detector.Record(Spend(100 * Platinum), 0);
        Parallel.For(0, 200, _ => detector.Record(Money(Platinum), 1));
        var summary = Assert.Single(detector.Sweep(1).Summaries);
        Assert.Equal(100 * Platinum, summary.Hour.Money);
        Assert.Equal(100 * Platinum, summary.Hour.CraftingCostOffset);
    }

    [Fact]
    public void LossMakingSalesAcrossAccountsDoNotTripGlobalOrPeerMoneyAlarms()
    {
        var detector = new EconomyExploitDetector(new());
        for (int i = 0; i < 25; i++) detector.Record(Spend(10 * Platinum, "crafter" + i), 0);
        for (int i = 0; i < 25; i++) Assert.Null(detector.Record(Money(8 * Platinum, "crafter" + i), 600_000));
        Assert.Empty(detector.Sweep(600_000).Alerts);
        // A true distributed minting exploit is still critical despite unused crafting credit.
        EconomyAlert? critical = null;
        for (int i = 0; i < 25; i++)
            critical = detector.Record(Money(4 * Platinum, "crafter" + i, EMoneySource.Unknown), 600_001);
        Assert.True(critical!.Critical);
        Assert.Equal(100 * Platinum, critical.GlobalMoneyMinute);
    }

    [Fact]
    public void CapacityExhaustionFallsBackToGrossGlobalProtection()
    {
        var detector = new EconomyExploitDetector(new() { MaxAccounts = 1 });
        detector.Record(Spend(200 * Platinum, "tracked"), 0);
        detector.Record(Spend(200 * Platinum, "untracked"), 0);
        var alert = detector.Record(Money(100 * Platinum, "untracked"), 1)!;
        Assert.True(alert.Critical);
        Assert.Equal(100 * Platinum, alert.GlobalMoneyMinute);
    }

    [Fact]
    public void CreditSaturationAndLongIdleExpiryDoNotWrapOrRestoreSpentCredit()
    {
        var detector = new EconomyExploitDetector(new());
        detector.Record(Spend(long.MaxValue), 0);
        detector.Record(Spend(long.MaxValue), 0);
        Assert.Null(detector.Record(Money(long.MaxValue), 1));
        var summary = Assert.Single(detector.Sweep(1).Summaries);
        Assert.Equal(0, summary.Hour.Money);
        Assert.Equal(long.MaxValue, summary.Hour.CraftingCostOffset);
        Assert.NotNull(detector.Record(Money(Platinum), 2));
        detector.Record(Spend(Platinum), 3);
        Assert.NotNull(detector.Record(Money(Platinum), 10_000_000));
        Assert.Equal(0, Assert.Single(detector.Sweep(10_000_000).Summaries).Hour.CraftingCostOffset);
    }
}

[CollectionDefinition("Economy merchant receipts", DisableParallelization = true)]
public sealed class EconomyMerchantReceiptCollection;

[Collection("Economy merchant receipts")]
public sealed class EconomyMerchantReceiptTests
{
    [Fact]
    public void OnlySuccessfulGoldPaymentsForRecipeIngredientsCreateExpenseCredit()
    {
        var detector = new EconomyExploitDetector(new());
        FieldInfo detectorField = typeof(EconomyGuardService).GetField("_detector", BindingFlags.Static | BindingFlags.NonPublic)!;
        FieldInfo materialsField = typeof(EconomyGuardService).GetField("_craftingMaterials", BindingFlags.Static | BindingFlags.NonPublic)!;
        object? oldDetector = detectorField.GetValue(null), oldMaterials = materialsField.GetValue(null);
        try
        {
            detectorField.SetValue(null, detector);
            materialsField.SetValue(null, EconomyGuardService.BuildCraftingMaterialIds([
                new() { IngredientId_nb = "metal", Count = 2 },
                new() { IngredientId_nb = "METAL", Count = 1 },
                new() { IngredientId_nb = "fake", Count = 0 }
            ]));
            GameClient client = new(null)
            {
                Out = new DummyPacketLib(),
                Account = new DbAccount { Name = "crafter", Language = "EN", PrivLevel = 1, Characters = [] }
            };
            GamePlayer player = new(client, new DbCoreCharacter { Name = "Crafter", Race = (int)eRace.Norseman, Level = 45 });
            var material = new DbItemTemplate { Id_nb = "Metal", Name = "Metal" };
            EconomyGuardService.RecordMerchantPurchase(player, material, 100, 200, 100);
            EconomyGuardService.RecordMerchantPurchase(player, material, 100, 200, 200); // No debit.
            EconomyGuardService.RecordMerchantPurchase(player, material, 0, 200, 200); // Free.
            EconomyGuardService.RecordMerchantPurchase(player, material, -1, 200, 201);
            EconomyGuardService.RecordMerchantPurchase(player, new() { Id_nb = "sword" }, 100, 200, 100);
            EconomyGuardService.RecordMerchantPurchase(player, new() { Id_nb = "fake" }, 100, 200, 100);
            EconomyGuardService.RecordMoney(player, EMoneySource.CraftingMaterialPurchase, 200, 100, 300);
            EconomyGuardService.RecordMoney(player, EMoneySource.SellItem, 200, 300, 500);
            var summary = Assert.Single(detector.Sweep(Environment.TickCount64).Summaries);
            Assert.Equal(300, summary.Hour.Money); // 200c mislabeled incoming + 100c sale profit.
            Assert.Equal(100, summary.Hour.CraftingCostOffset);
            var cost = Assert.Single(summary.Sources, s => s.Kind == EconomyGainKind.CraftingExpense);
            Assert.Equal(100, cost.Amount);
            Assert.Equal(1, cost.Count);
            Assert.Contains(summary.Sources, s => s.Source == (int)EMoneySource.Unknown && s.Amount == 200);
        }
        finally
        {
            detectorField.SetValue(null, oldDetector);
            materialsField.SetValue(null, oldMaterials);
        }
    }
}
