using System.Globalization;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeResourceSelectionTests
{
    [Fact]
    public void SelectedDeposit_ConsumesTwoOfTen_AndLeavesOtherKindsUntouched()
    {
        var player = new TestPlayer();
        var herbs = Add(player, eInventorySlot.FirstBackpack, eRealm.Albion, 10);
        var ore = Add(player, eInventorySlot.FirstBackpack + 1, eRealm.Midgard, 5);
        var order = Order();
        var requested = new FrontierResourceCounts { albion = 2 };
        Assert.True(KeepReforgeService.ValidateTimerResourceSelection(order, requested, Version(order),
            KeepReforgeService.GetCarriedResourceCounts(player), out _));

        int taken = KeepReforgeService.TakeCarriedResourcesForTimer(player, requested, out int albion, out int midgard, out int hibernia);

        Assert.Equal(2, taken);
        Assert.Equal(2, albion);
        Assert.Equal(0, midgard + hibernia);
        Assert.Equal(8, herbs.Count);
        Assert.Equal(5, ore.Count);
        Assert.Equal(30 * 60, taken * KeepReforgeService.ResourceTimeReductionSeconds);
    }

    [Fact]
    public void SelectedDeposit_SpansStacks_AndNeverConsumesUnselectedKinds()
    {
        var player = new TestPlayer();
        var herbs = Add(player, eInventorySlot.FirstBackpack, eRealm.Albion, 5);
        Add(player, eInventorySlot.FirstBackpack + 1, eRealm.Midgard, 1);
        var ore = Add(player, eInventorySlot.FirstBackpack + 2, eRealm.Midgard, 4);
        int taken = KeepReforgeService.TakeCarriedResourcesForTimer(player, new() { midgard = 3 }, out _, out int midgard, out _);
        Assert.Equal(3, taken);
        Assert.Equal(3, midgard);
        Assert.Equal(5, herbs.Count);
        Assert.Equal(2, ore.Count);
        Assert.Null(player.Inventory.GetItem(eInventorySlot.FirstBackpack + 1));
    }

    [Theory]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 0, 0, 1)]
    [InlineData(11, 0, 0, 0)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, 0)]
    public void InvalidSelection_IsRejectedBeforeAnyDebit(int albion, int midgard, int hibernia, int dust)
    {
        var order = Order();
        Assert.False(KeepReforgeService.ValidateTimerResourceSelection(order,
            new() { albion = albion, midgard = midgard, hibernia = hibernia, veilDust = dust },
            Version(order), new() { albion = 10, midgard = 10, hibernia = 10 }, out _));
    }

    [Fact]
    public void MissingSelection_AndMissingVersion_AreRejected()
    {
        var order = Order();
        Assert.False(KeepReforgeService.ValidateTimerResourceSelection(order, null!, Version(order), new(), out _));
        Assert.False(KeepReforgeService.ValidateTimerResourceSelection(order, new() { albion = 1 }, null!, new() { albion = 5 }, out _));
    }

    [Fact]
    public void InsufficientSelectedKind_DoesNotSubstituteOtherCarriedResources()
    {
        var order = Order();
        Assert.False(KeepReforgeService.ValidateTimerResourceSelection(order, new() { midgard = 2 },
            Version(order), new() { albion = 10, midgard = 1, hibernia = 10 }, out _));
    }

    [Fact]
    public void TimerLimit_RejectsOverpayment_AndAllowsLastPartialFifteenMinutes()
    {
        var order = Order();
        order.CompletesAt = DateTime.UtcNow.AddMinutes(20);
        Assert.False(KeepReforgeService.ValidateTimerResourceSelection(order, new() { albion = 3 }, Version(order), new() { albion = 10 }, out _));
        Assert.True(KeepReforgeService.ValidateTimerResourceSelection(order, new() { albion = 2 }, Version(order), new() { albion = 10 }, out _));
    }

    [Fact]
    public void RepeatedSelection_WithOldTimerVersion_IsRejected()
    {
        var order = Order();
        string version = Version(order);
        var requested = new FrontierResourceCounts { albion = 2 };
        var carried = new FrontierResourceCounts { albion = 10 };
        Assert.True(KeepReforgeService.ValidateTimerResourceSelection(order, requested, version, carried, out _));
        order.CompletesAt = order.CompletesAt.AddSeconds(-2 * KeepReforgeService.ResourceTimeReductionSeconds);
        Assert.False(KeepReforgeService.ValidateTimerResourceSelection(order, requested, version, carried, out _));
        order.Status = (int)KeepReforgeOrderStatus.Complete;
        Assert.False(KeepReforgeService.ValidateTimerResourceSelection(order, requested, Version(order), carried, out _));
    }

    private static DbKeepReforgeOrder Order() => new() { Status = (int)KeepReforgeOrderStatus.InProgress, CompletesAt = DateTime.UtcNow.AddHours(4) };
    private static string Version(DbKeepReforgeOrder order) => order.CompletesAt.Ticks.ToString(CultureInfo.InvariantCulture);

    private static DbInventoryItem Add(TestPlayer player, eInventorySlot slot, eRealm realm, int count)
    {
        var template = new DbItemTemplate
        {
            Id_nb = KeepReforgeService.GetFrontierResourceInfo(realm).templateId,
            Name = "Test resources", MaxCount = 100, PackSize = 1,
            Item_Type = 40, Object_Type = (int)eObjectType.GenericItem,
        };
        var item = GameInventoryItem.Create(template);
        item.Count = count;
        Assert.True(player.Inventory.AddItem(slot, item));
        return item;
    }

    private sealed class TestPlayer : GamePlayer
    {
        public TestPlayer() : base(new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "reforge-selection-test", Language = "EN", PrivLevel = 2, Characters = [] }
        }, new DbCoreCharacter { Name = "ReforgeTest", Class = (int)eCharacterClass.Warrior })
        {
            SetCharacterClass((int)eCharacterClass.Warrior);
            Inventory = new TestInventory(this);
        }
    }

    private sealed class TestInventory(GamePlayer player) : GamePlayerInventory(player)
    {
        protected override void UpdateChangedSlots() { }
    }
}
