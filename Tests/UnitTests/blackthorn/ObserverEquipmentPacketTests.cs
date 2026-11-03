using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.UnitTests;

public sealed class ObserverEquipmentPacketTests
{
    [Theory]
    [InlineData(eObjectType.Thrown, 0, eActiveWeaponSlot.Distance, 0xF3, 0x33)]
    [InlineData(eObjectType.Thrown, 1, eActiveWeaponSlot.Distance, 0x33, 0x33)]
    [InlineData(eObjectType.Thrown, 0, eActiveWeaponSlot.Standard, 0xF0, 0xF0)]
    [InlineData(eObjectType.Longbow, 1, eActiveWeaponSlot.Distance, 0x33, 0x33)]
    [InlineData(eObjectType.Instrument, 0, eActiveWeaponSlot.Distance, 0xF3, 0xF3)]
    public void InventoryMask_HighlightsThrownWithoutChangingGameplayOrObserverMask(
        eObjectType type, int hand, eActiveWeaponSlot activeSlot, int gameplayMask, int inventoryMask)
    {
        var living = new TestLiving { Inventory = new TestInventory() };
        AddItem(living, eInventorySlot.RightHandWeapon, eObjectType.SlashingWeapon, 100);
        DbInventoryItem ranged = AddItem(living, eInventorySlot.DistanceWeapon, type, 638);
        ranged.Hand = hand;
        living.SwitchWeapon(activeSlot);

        Assert.Equal(inventoryMask, PacketLib1124.GetInventoryWeaponSlots(living));
        Assert.Equal(gameplayMask, living.VisibleActiveWeaponSlots);
        Assert.Equal(hand, ranged.Hand);
        if (type == eObjectType.Thrown)
        {
            using var packet = new GSTCPPacketOut().Init((byte)eServerPackets.EquipmentUpdate);
            PacketLib1124.WriteLivingEquipmentUpdate(packet, living);
            Assert.Equal(gameplayMask, packet.ToArray()[5]);
        }
    }

    [Theory]
    [InlineData(eActiveWeaponSlot.TwoHanded, eObjectType.Instrument, 0x12, 12, 13)]
    [InlineData(eActiveWeaponSlot.Standard, eObjectType.Instrument, 0x10, 12, 13)]
    [InlineData(eActiveWeaponSlot.Distance, eObjectType.Instrument, 0x22, 13, 12)]
    [InlineData(eActiveWeaponSlot.Distance, eObjectType.Longbow, 0x33, 12, 13)]
    public void EquipmentPacket_PreservesDistinctModelsAndEffectsAcrossWeaponSwitches(
        eActiveWeaponSlot activeSlot, eObjectType rangedType, int expectedMask,
        int expectedMeleeSlot, int expectedRangedSlot)
    {
        var living = new TestLiving { Inventory = new TestInventory() };
        AddItem(living, eInventorySlot.RightHandWeapon, eObjectType.SlashingWeapon, 100);
        AddItem(living, eInventorySlot.LeftHandWeapon, eObjectType.Shield, 200);
        DbInventoryItem melee = AddItem(living, eInventorySlot.TwoHandWeapon, eObjectType.SlashingWeapon, 300);
        melee.Color = 42;
        melee.Effect = 1234;
        DbInventoryItem ranged = AddItem(living, eInventorySlot.DistanceWeapon, rangedType, 400);
        ranged.Hand = 1;

        // Exercise the transitions that previously allowed the harp to overwrite the sword.
        living.SwitchWeapon(eActiveWeaponSlot.Distance);
        living.SwitchWeapon(activeSlot);
        byte originalMask = living.VisibleActiveWeaponSlots;
        using var packet = new GSTCPPacketOut().Init((byte)eServerPackets.EquipmentUpdate);
        PacketLib1124.WriteLivingEquipmentUpdate(packet, living);
        byte[] bytes = packet.ToArray();

        Assert.Equal(expectedMask, bytes[5]);
        Assert.Equal(4, bytes[9]);
        var models = new Dictionary<int, int>();
        var effects = new Dictionary<int, int>();
        var colors = new Dictionary<int, int>();
        int offset = 10;
        for (int i = 0; i < bytes[9]; i++)
        {
            int slot = bytes[offset++];
            int model = ReadShort(bytes, ref offset);
            Assert.True(models.TryAdd(slot, model & 0x1FFF), $"Duplicate equipment slot {slot}");
            if ((model & 0x8000) != 0)
                colors.Add(slot, ReadShort(bytes, ref offset));
            else if ((model & 0x4000) != 0)
                colors.Add(slot, bytes[offset++]);
            if ((model & 0x2000) != 0)
                effects.Add(slot, ReadShort(bytes, ref offset));
        }

        Assert.Equal(bytes.Length, offset);
        Assert.Equal(100, models[(int)eInventorySlot.RightHandWeapon]);
        Assert.Equal(200, models[(int)eInventorySlot.LeftHandWeapon]);
        Assert.Equal(300, models[expectedMeleeSlot]);
        Assert.Equal(400, models[expectedRangedSlot]);
        Assert.Equal(42, colors[expectedMeleeSlot]);
        Assert.Equal(1234, effects[expectedMeleeSlot]);
        Assert.Equal(originalMask, living.VisibleActiveWeaponSlots);
        Assert.Equal((int)eInventorySlot.TwoHandWeapon, melee.SlotPosition);
        Assert.Equal((int)eInventorySlot.DistanceWeapon, ranged.SlotPosition);
    }

    private static DbInventoryItem AddItem(GameLiving living, eInventorySlot slot, eObjectType type, int model)
    {
        var item = new DbInventoryItem { Object_Type = (int)type, Model = model };
        Assert.True(living.Inventory.AddItem(slot, item));
        return item;
    }

    private static int ReadShort(byte[] bytes, ref int offset)
    {
        int value = (bytes[offset] << 8) | bytes[offset + 1];
        offset += 2;
        return value;
    }

    private sealed class TestLiving : GameLiving
    {
        public override eGameObjectType GameObjectType => eGameObjectType.PLAYER;
    }
    private sealed class TestInventory : GameLivingInventory { }
}
