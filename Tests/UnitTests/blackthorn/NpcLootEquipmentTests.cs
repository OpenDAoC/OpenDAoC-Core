using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Scripts;

namespace Blackthorn.UnitTests;

[CollectionDefinition("NPC loot equipment", DisableParallelization = true)]
public sealed class NpcLootEquipmentCollection { }

[Collection("NPC loot equipment")]
public sealed class NpcLootEquipmentTests : IDisposable
{
    private static readonly string[] CacheFields =
        ["Items", "ItemsById", "ItemLookupsBuilt", "ObjectTypesByModelAndItemType", "ItemTemplateByModelAndItemType"];
    private readonly object?[] _savedCache = new object?[CacheFields.Length];

    public NpcLootEquipmentTests()
    {
        for (int i = 0; i < CacheFields.Length; i++)
            _savedCache[i] = CacheField(CacheFields[i]).GetValue(null);
        StartDbCache.Items = [];
        CacheField("ItemLookupsBuilt").SetValue(null, false);
    }

    [Theory]
    [InlineData(NpcTemplateMgr.eBodyType.Humanoid, true)]
    [InlineData(NpcTemplateMgr.eBodyType.Humanoid, false)]
    [InlineData(NpcTemplateMgr.eBodyType.Humanoid, null)]
    [InlineData(NpcTemplateMgr.eBodyType.Undead, true)]
    [InlineData(NpcTemplateMgr.eBodyType.Undead, false)]
    [InlineData(NpcTemplateMgr.eBodyType.Undead, null)]
    public void LootEquipment_ExcludesHelmetsAndFillsOtherEmptySlots(NpcTemplateMgr.eBodyType bodyType, bool? replace)
    {
        TestNpc npc = CreateNpc(bodyType, replace);
        var inventory = new GameNpcInventoryTemplate();
        Assert.True(inventory.AddNPCEquipment(eInventorySlot.TorsoArmor, 100));
        npc.Inventory = inventory.CloseTemplate();

        npc.EquipLootEquipment(Loot(
            Item(eInventorySlot.HeadArmor, 200),
            Item(eInventorySlot.TorsoArmor, 999),
            Item(eInventorySlot.ArmsArmor, 201),
            Item(eInventorySlot.LegsArmor, 202),
            Item(eInventorySlot.RightHandWeapon, 203, eObjectType.Sword),
            Item(eInventorySlot.TwoHandWeapon, 204, eObjectType.TwoHandedWeapon),
            Item(eInventorySlot.DistanceWeapon, 205, eObjectType.Longbow)));

        Assert.Null(npc.Inventory.GetItem(eInventorySlot.HeadArmor));
        Assert.Null(npc.Inventory.GetItem(eInventorySlot.DistanceWeapon));
        Assert.Equal(100, npc.Inventory.GetItem(eInventorySlot.TorsoArmor).Model);
        Assert.Equal(201, npc.Inventory.GetItem(eInventorySlot.ArmsArmor).Model);
        Assert.Equal(202, npc.Inventory.GetItem(eInventorySlot.LegsArmor).Model);
        Assert.Equal(203, npc.Inventory.GetItem(eInventorySlot.RightHandWeapon).Model);
        Assert.Equal(204, npc.Inventory.GetItem(eInventorySlot.TwoHandWeapon).Model);
        Assert.Equal(1, npc.EquipmentUpdates);
    }

    [Fact]
    public void ExistingTemplateHelmet_IsKeptWhenOtherLootEquipmentIsAdded()
    {
        TestNpc npc = CreateNpc(NpcTemplateMgr.eBodyType.Humanoid, true);
        var inventory = new GameNpcInventoryTemplate();
        Assert.True(inventory.AddNPCEquipment(eInventorySlot.HeadArmor, 300, 17, 2, 1, 42));
        npc.Inventory = inventory.CloseTemplate();

        npc.EquipLootEquipment(Loot(Item(eInventorySlot.HeadArmor, 200), Item(eInventorySlot.ArmsArmor, 201)));

        DbInventoryItem helmet = npc.Inventory.GetItem(eInventorySlot.HeadArmor);
        Assert.Equal(300, helmet.Model);
        Assert.Equal(17, helmet.Color);
        Assert.Equal(2, helmet.Effect);
        Assert.Equal(1, helmet.Extension);
        Assert.Equal(42, helmet.Emblem);
        Assert.Equal(201, npc.Inventory.GetItem(eInventorySlot.ArmsArmor).Model);
        Assert.Equal(1, npc.EquipmentUpdates);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void OnlyExcludedLoot_DoesNotChangeInventory(bool? replace)
    {
        TestNpc npc = CreateNpc(NpcTemplateMgr.eBodyType.Humanoid, replace);
        npc.Inventory = new GameNpcInventoryTemplate().CloseTemplate();
        IGameInventory original = npc.Inventory;

        npc.EquipLootEquipment(Loot(Item(eInventorySlot.HeadArmor, 200),
            Item(eInventorySlot.DistanceWeapon, 205, eObjectType.Longbow),
            Item(eInventorySlot.ArmsArmor, 206, eObjectType.GenericItem), null!));

        Assert.Same(original, npc.Inventory);
        Assert.Empty(npc.Inventory.AllItems);
        Assert.Equal(0, npc.EquipmentUpdates);
    }

    [Fact]
    public void OtherBodyType_DoesNotEquipLoot()
    {
        TestNpc npc = CreateNpc(NpcTemplateMgr.eBodyType.Animal, false);

        npc.EquipLootEquipment(Loot(Item(eInventorySlot.ArmsArmor, 201)));

        Assert.Null(npc.Inventory);
        Assert.Equal(0, npc.EquipmentUpdates);
    }

    [Fact]
    public void MultipleItemsForOneSlot_KeepTheFirstEligibleItem()
    {
        TestNpc npc = CreateNpc(NpcTemplateMgr.eBodyType.Humanoid, false);

        npc.EquipLootEquipment(Loot(Item(eInventorySlot.ArmsArmor, 201), Item(eInventorySlot.ArmsArmor, 999)));

        Assert.Equal(201, npc.Inventory.GetItem(eInventorySlot.ArmsArmor).Model);
        Assert.Single(npc.Inventory.AllItems);
        Assert.Equal(1, npc.EquipmentUpdates);
    }

    [Fact]
    public void EmptyOrMissingLoot_DoesNotChangeInventory()
    {
        TestNpc npc = CreateNpc(NpcTemplateMgr.eBodyType.Humanoid, false);

        npc.EquipLootEquipment(null!);
        npc.EquipLootEquipment(Loot());

        Assert.Null(npc.Inventory);
        Assert.Equal(0, npc.EquipmentUpdates);
    }

    public void Dispose()
    {
        for (int i = 0; i < CacheFields.Length; i++)
            CacheField(CacheFields[i]).SetValue(null, _savedCache[i]);
    }

    private static FieldInfo CacheField(string name) => typeof(StartDbCache)
        .GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private static TestNpc CreateNpc(NpcTemplateMgr.eBodyType bodyType, bool? replace)
    {
        var npc = (TestNpc)RuntimeHelpers.GetUninitializedObject(typeof(TestNpc));
        npc.BodyType = (ushort)bodyType;
        if (replace.HasValue)
            npc.NPCTemplate = new NpcTemplate { ReplaceMobValues = replace.Value };
        return npc;
    }

    private static DbItemTemplate Item(eInventorySlot slot, int model, eObjectType objectType = eObjectType.Cloth) => new()
    {
        Id_nb = $"loot_equipment_test_{model}", Item_Type = (int)slot,
        Object_Type = (int)objectType, Model = model
    };

    private static LootListSet Loot(params DbItemTemplate[] items)
    {
        var loot = new LootListSet();
        foreach (DbItemTemplate item in items)
            loot.Items.Add(new LootListSetItem { Item = item });
        return loot;
    }

    private sealed class TestNpc : GameNPC
    {
        public int EquipmentUpdates { get; private set; }
        public override void BroadcastLivingEquipmentUpdate() => EquipmentUpdates++;
    }
}
