using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.Services;
using DOL.GS.PacketHandler;
using Blackthorn.GS;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Blackthorn.UnitTests;

[Collection("MoneyAudit")]
public class MoneyAuditServiceTests
{
    private const string AccountName = "money-audit-test";

    [Fact]
    public void GainAndSpendRecordReasonAmountAndBalances()
    {
        var player = CreatePlayer();
        List<(string Type, JObject Details)> events = Capture(() =>
        {
            player.AddMoney(EMoneySource.GMCommand, 5000);
            Assert.True(player.RemoveMoney(EMoneySink.Repair, "Repair all", 1200));
        });

        Assert.Equal(2, events.Count);
        (string gainType, JObject gain) = events[0];
        Assert.Equal(MoneyAuditService.MoneyChanged, gainType);
        Assert.Equal("in", (string)gain["Direction"]);
        Assert.Equal("GMCommand", (string)gain["Reason"]);
        Assert.Equal(5000, (long)gain["Amount"]);
        Assert.Equal(0, (long)gain["Before"]);
        Assert.Equal(5000, (long)gain["After"]);

        JObject spend = events[1].Details;
        Assert.Equal("out", (string)spend["Direction"]);
        Assert.Equal("Repair", (string)spend["Reason"]);
        Assert.Equal(1200, (long)spend["Amount"]);
        Assert.Equal(5000, (long)spend["Before"]);
        Assert.Equal(3800, (long)spend["After"]);
        Assert.Equal("Repair all", (string)spend["Context"]["Name"]);
    }

    [Fact]
    public void FailedOrZeroSpendRecordsNothing()
    {
        var player = CreatePlayer();
        List<(string Type, JObject Details)> events = Capture(() =>
        {
            Assert.False(player.RemoveMoney(EMoneySink.MerchantPurchase, 100));
            Assert.True(player.RemoveMoney(EMoneySink.Trade, 0));
        });

        Assert.Empty(events);
    }

    [Fact]
    public void ItemContextNamesTheItem()
    {
        var player = CreatePlayer();
        player.AddMoney(EMoneySource.GMCommand, 900);
        var template = new DbItemTemplate { Id_nb = "test_sword", Name = "Test Sword" };
        List<(string Type, JObject Details)> events = Capture(() =>
            player.RemoveMoney(EMoneySink.MerchantPurchase, new MoneyContext("Item", template.Id_nb, template.Name, 3), 300));

        JObject context = (JObject)Assert.Single(events).Details["Context"];
        Assert.Equal("Item", (string)context["Kind"]);
        Assert.Equal("test_sword", (string)context["Id"]);
        Assert.Equal(3, (int)context["Count"]);
    }

    private static List<(string, JObject)> Capture(System.Action action)
    {
        List<(string, JObject)> events = new();
        void Observe(string type, object details)
        {
            JObject json = JObject.FromObject(details);
            if ((string)json["Account"] == AccountName)
                events.Add((type, json));
        }

        MoneyAuditService.Observer += Observe;
        try { action(); }
        finally { MoneyAuditService.Observer -= Observe; }
        return events;
    }

    private static GamePlayer CreatePlayer()
    {
        var client = new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = AccountName, Language = "EN", PrivLevel = 1, Characters = [] }
        };
        return new GamePlayer(client, new DbCoreCharacter { Name = "MoneyAuditTest", Race = (int)eRace.Norseman, Level = 1 });
    }
}
