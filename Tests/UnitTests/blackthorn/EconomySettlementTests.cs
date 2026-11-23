using DOL.Database;
using DOL.Database.Handlers;
using DOL.Database.Connection;
using DOL.GS.Services;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class EconomySettlementTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"economy-{Guid.NewGuid():N}.sqlite");
    private readonly SqliteObjectDatabase _database;
    private readonly EconomySettlementPersistence _settlements;

    public EconomySettlementTests()
    {
        string connectionString = $"Data Source={_path};Pooling=False";
        _database = new SqliteObjectDatabase(connectionString);
        _settlements = new EconomySettlementPersistence(EConnectionType.DATABASE_SQLITE, connectionString);
        _database.RegisterDataObject(typeof(DbAccountXMoney));
        _database.RegisterDataObject(typeof(DbCraftOrder));
        _database.RegisterDataObject(typeof(DBMail));
    }

    [Theory]
    [InlineData(1, 20, 1L)]
    [InlineData(10_000, 20, 12_000L)]
    [InlineData(int.MaxValue, 20, 2_576_980_376L)]
    [InlineData(10_000, -1, 10_000L)]
    public void MarketFeeNeverReducesAValidListing(int price, int fee, long expected)
    {
        long total = Money.GetMarketPurchasePrice(price, fee);
        Assert.Equal(expected, total);
        Assert.True(total >= price);
    }

    [Fact]
    public void WalletArithmeticRejectsUnrepresentableBalances()
    {
        Assert.False(Money.TryChangeBalance(10, -11, out long overdraft));
        Assert.Equal(10, overdraft);
        Assert.False(Money.TryChangeBalance(Money.MaximumBalance, 1, out long overflow));
        Assert.Equal(Money.MaximumBalance, overflow);
        Assert.True(Money.TryChangeBalance(10, -10, out long empty));
        Assert.Equal(0, empty);
    }

    [Fact]
    public void EscrowStateAndWalletCommitTogether()
    {
        var wallet = new DbAccountXMoney { AccountId = "wallet", Realm = 1, Copper = 70 };
        Assert.True(_database.AddObject(wallet));
        wallet = _database.FindObjectByKey<DbAccountXMoney>(wallet.AccountxMoney_ID);
        var order = new DbCraftOrder
        {
            OrdererName = "buyer",
            ItemIdNb = "test",
            ItemName = "Test item",
            Status = "open",
            Quantity = 1,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        Assert.True(_database.AddObject(order));
        order = _database.FindObjectByKey<DbCraftOrder>(order.ObjectId);

        wallet.Copper -= 20;
        order.Status = "assigned";
        order.TotalEscrowed = 20;
        Assert.True(_settlements.Write([order, wallet], []));

        Assert.Equal(50, _database.FindObjectByKey<DbAccountXMoney>(wallet.AccountxMoney_ID).Copper);
        var saved = _database.FindObjectByKey<DbCraftOrder>(order.ObjectId);
        Assert.Equal("assigned", saved.Status);
        Assert.Equal(20, saved.TotalEscrowed);
    }

    [Fact]
    public void FailedMailInsertRollsBackWalletUpdate()
    {
        var wallet = new DbAccountXMoney { AccountId = "buyer", Realm = 1, Copper = 70 };
        Assert.True(_database.AddObject(wallet));
        wallet = _database.FindObjectByKey<DbAccountXMoney>(wallet.AccountxMoney_ID);
        DBMail existing = NewMail();
        Assert.True(_database.AddObject(existing));
        DBMail duplicate = NewMail();
        duplicate.ObjectId = existing.ObjectId;
        DBMail second = NewMail();
        wallet.Copper = 50;

        Assert.False(_settlements.Write([wallet], [second, duplicate]));
        Assert.Equal(70, _database.FindObjectByKey<DbAccountXMoney>(wallet.AccountxMoney_ID).Copper);
        Assert.Null(_database.FindObjectByKey<DBMail>(second.ObjectId));
        Assert.False(second.IsPersisted);
    }

    [Fact]
    public void AClaimRetryDoesNotChangeTheWalletAgain()
    {
        DBMail mail = NewMail();
        Assert.True(_database.AddObject(mail));
        var wallet = new DbAccountXMoney { AccountId = "seller", Realm = 1 };
        Assert.True(_database.AddObject(wallet));
        wallet = _database.FindObjectByKey<DbAccountXMoney>(wallet.AccountxMoney_ID);
        DBMail pending = _database.FindObjectByKey<DBMail>(mail.ObjectId);
        mail = _database.FindObjectByKey<DBMail>(mail.ObjectId);

        mail.IsClaimed = true;
        wallet.Copper = 20;
        Assert.True(_settlements.Write([mail, wallet], []));

        pending.IsClaimed = true;
        wallet.Copper = 40;
        Assert.False(_settlements.Write([wallet, pending], []));
        Assert.Equal(20, _database.FindObjectByKey<DbAccountXMoney>(wallet.AccountxMoney_ID).Copper);
    }

    private static DBMail NewMail() => new()
    {
        OwnerID = "seller", SenderID = "buyer", Title = "Market sale", Text = "Test item",
        SentTime = DateTime.UtcNow, Money = 20
    };

    public void Dispose() => File.Delete(_path);
}
