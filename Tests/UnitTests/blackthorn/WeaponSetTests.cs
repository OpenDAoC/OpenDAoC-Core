using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using static DOL.GS.Commands.WeaponSetCommandHandler;

namespace Blackthorn.UnitTests;

public sealed class WeaponSetTests
{
    [Fact]
    public void MeleeSet_PreservesUnspecifiedTwoHandAndThrowingStack_AcrossRepeatedSwaps()
    {
        var player = new TestPlayer();
        var first = Add(player, eInventorySlot.RightHandWeapon, "First axe");
        var second = Add(player, eInventorySlot.FirstBackpack, "Second axe");
        var twoHand = Add(player, eInventorySlot.TwoHandWeapon, "Two-handed axe", eInventorySlot.TwoHandWeapon);
        var thrown = Add(player, eInventorySlot.DistanceWeapon, "Throwing axes", eInventorySlot.DistanceWeapon, 100);
        int items = player.Inventory.AllItems.Count;

        for (int i = 0; i < 10; i++)
        {
            Assert.True(SwapWeapons(player, (second, null, null, null)));
            Assert.Same(second, player.Inventory.GetItem(eInventorySlot.RightHandWeapon));
            Assert.True(SwapWeapons(player, (first, null, null, null)));
        }

        Assert.Same(twoHand, player.Inventory.GetItem(eInventorySlot.TwoHandWeapon));
        Assert.Same(thrown, player.Inventory.GetItem(eInventorySlot.DistanceWeapon));
        Assert.Equal(100, thrown.Count);
        Assert.Equal(items, player.Inventory.AllItems.Count);
        Assert.True(IsWeaponSetAlreadyActive(player, new WeaponSetData { RightHandItemId = first.ObjectId, ActiveSlot = player.ActiveWeaponSlot }));
    }

    [Fact]
    public void LoadingSavedThrowingStack_MovesEntireDisplacedStack_WithoutSplitting()
    {
        var player = new TestPlayer();
        var original = Add(player, eInventorySlot.DistanceWeapon, "Throwing axes", eInventorySlot.DistanceWeapon, 87);
        var saved = Add(player, eInventorySlot.FirstBackpack, "Throwing hammers", eInventorySlot.DistanceWeapon, 60);

        Assert.True(SwapWeapons(player, (null, null, null, saved)));
        Assert.Same(saved, player.Inventory.GetItem(eInventorySlot.DistanceWeapon));
        Assert.Same(original, player.Inventory.GetItem(eInventorySlot.FirstBackpack));
        Assert.Equal(87, original.Count);
        Assert.Equal(60, saved.Count);
        Assert.Equal(2, player.Inventory.AllItems.Count);
    }

    [Fact]
    public void LoadingSameTemplateThrowingStack_DoesNotMergeOrLoseSavedItemIdentity()
    {
        var player = new TestPlayer();
        var original = Add(player, eInventorySlot.DistanceWeapon, "Throwing axes", eInventorySlot.DistanceWeapon, 87);
        var saved = Add(player, eInventorySlot.FirstBackpack, "Throwing axes", eInventorySlot.DistanceWeapon, 60);

        Assert.True(SwapWeapons(player, (null, null, null, saved)));
        Assert.Same(saved, player.Inventory.GetItem(eInventorySlot.DistanceWeapon));
        Assert.Equal(87, original.Count);
        Assert.Equal(60, saved.Count);
        Assert.Equal(2, player.Inventory.AllItems.Count);
        Assert.True(SwapWeapons(player, (null, null, null, original)));
        Assert.Same(original, player.Inventory.GetItem(eInventorySlot.DistanceWeapon));
        Assert.Equal(87, original.Count);
        Assert.Equal(60, saved.Count);
    }

    [Fact]
    public void UnspecifiedSlots_DoNotRequireBackpackSpace()
    {
        var player = new TestPlayer();
        var first = Add(player, eInventorySlot.RightHandWeapon, "First axe");
        var second = Add(player, eInventorySlot.FirstBackpack, "Second axe");
        var thrown = Add(player, eInventorySlot.DistanceWeapon, "Throwing axes", eInventorySlot.DistanceWeapon, 100);
        for (var slot = eInventorySlot.FirstBackpack + 1; slot <= eInventorySlot.LastBackpack; slot++)
            Add(player, slot, "Filler");

        Assert.True(SwapWeapons(player, (second, null, null, null)));
        Assert.Same(first, player.Inventory.GetItem(eInventorySlot.FirstBackpack));
        Assert.Same(thrown, player.Inventory.GetItem(eInventorySlot.DistanceWeapon));
        Assert.Equal(100, thrown.Count);
    }

    [Theory]
    [InlineData("WeaponSets.TwoHandEnabled", eActiveWeaponSlot.TwoHanded)]
    [InlineData("WeaponSets.RangedEnabled", eActiveWeaponSlot.Distance)]
    public void DisabledSlot_IgnoresSavedItemAndActiveSlot_WithoutChangingCachedSet(string preference, eActiveWeaponSlot activeSlot)
    {
        var player = new TestPlayer();
        player.DBCharacter.CustomParams = [new DbCoreCharacterXCustomParam(player.ObjectId, preference, "false")];
        var saved = new WeaponSetData { TwoHandItemId = "old-2h", RangedItemId = "depleted-stack", ActiveSlot = activeSlot };

        var effective = ApplySlotPreferences(player, saved);

        Assert.Equal(player.ActiveWeaponSlot, effective.ActiveSlot);
        Assert.Equal(activeSlot == eActiveWeaponSlot.TwoHanded ? null : "old-2h", effective.TwoHandItemId);
        Assert.Equal(activeSlot == eActiveWeaponSlot.Distance ? null : "depleted-stack", effective.RangedItemId);
        Assert.Equal("old-2h", saved.TwoHandItemId);
        Assert.Equal("depleted-stack", saved.RangedItemId);
        player.DBCharacter.CustomParams[0].Value = "true";
        Assert.Same(saved, ApplySlotPreferences(player, saved));
    }

    [Fact]
    public void DisabledTwoHandSlot_CannotSupplyASavedMainHandWeapon()
    {
        var player = new TestPlayer();
        var savedMainHand = Add(player, eInventorySlot.TwoHandWeapon, "Saved main hand");
        player.DBCharacter.CustomParams = [new DbCoreCharacterXCustomParam(player.ObjectId, "WeaponSets.TwoHandEnabled", "false")];
        var saved = new WeaponSetData { RightHandItemId = savedMainHand.ObjectId };

        Assert.Null(FindSavedItems(player, ApplySlotPreferences(player, saved)).rightHand);
        Assert.Same(savedMainHand, player.Inventory.GetItem(eInventorySlot.TwoHandWeapon));
    }

    [Fact]
    public void SavedSlots_RemainRequired_WhenPreferencesAreEnabled()
    {
        var player = new TestPlayer();
        Assert.False(IsWeaponSetAlreadyActive(player, new WeaponSetData { RangedItemId = "missing", ActiveSlot = player.ActiveWeaponSlot }));
    }

    private static DbInventoryItem Add(TestPlayer player, eInventorySlot slot, string name,
        eInventorySlot itemType = eInventorySlot.RightHandWeapon, int count = 1)
    {
        var item = GameInventoryItem.Create(new DbItemTemplate
        {
            Id_nb = name, Name = name, Item_Type = (int)itemType,
            Object_Type = (int)(itemType == eInventorySlot.DistanceWeapon ? eObjectType.Thrown : eObjectType.Axe),
            MaxCount = itemType == eInventorySlot.DistanceWeapon ? 200 : 1,
            PackSize = 1, IsDropable = true
        });
        item.Count = count;
        Assert.True(player.Inventory.AddItem(slot, item));
        return item;
    }

    private sealed class TestPlayer : GamePlayer
    {
        public TestPlayer() : base(new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "wepset-test", Language = "EN", PrivLevel = 2, Characters = [] }
        }, new DbCoreCharacter { Name = "WepTest", Class = (int)eCharacterClass.Warrior })
        {
            SetCharacterClass((int)eCharacterClass.Warrior);
            Inventory = new TestInventory(this);
        }

        public override bool IsAlive => true;
        public override bool HasAbilityToUseItem(DbItemTemplate item) => true;
        public override void SwitchWeapon(eActiveWeaponSlot slot) { }
        public override void OnItemEquipped(DbInventoryItem item, eInventorySlot slot) { }
        public override void OnItemUnequipped(DbInventoryItem item, eInventorySlot slot) { }
    }

    private sealed class TestInventory(GamePlayer player) : GamePlayerInventory(player)
    {
        protected override void UpdateChangedSlots() { }
        public override void OnItemMove(DbInventoryItem fromItem, DbInventoryItem toItem, eInventorySlot fromSlot, eInventorySlot toSlot) { }
    }
}
