using System;
using System.Globalization;
using System.Text;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS;

public class Instant50WepSpeed : GameNPC
{
    private const string PendingItemKey = "Instant50WepSpeed.PendingItem";

    private readonly record struct SpeedRange(int Min, int Max);

    public override bool Interact(GamePlayer player)
    {
        if (!base.Interact(player))
            return false;

        TurnTo(player, 500);
        if (!CanUseService(player))
            return true;

        SayTo(player, "Aye, I can hear the balance of steel before it leaves the hand. Pass me a weapon or shield, and I will tune its weight and rhythm to the pace you choose.");
        return true;
    }

    public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
    {
        if (source is not GamePlayer player || item == null)
            return false;

        if (!CanUseService(player))
            return false;

        if (GetDistanceTo(player) > WorldMgr.GIVE_ITEM_DISTANCE)
        {
            player.Out.SendMessage("You are too far away to give anything to " + GetName(0, false) + ".",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        if (!TryGetRange(item, out SpeedRange range))
        {
            SayTo(player, "This one resists my tools. Bring me a proper level 50 weapon or shield, and I will set its rhythm true.");
            return false;
        }

        player.TempProperties.SetProperty(PendingItemKey, item);
        SendSpeedOptions(player, item, range);
        return false;
    }

    public override bool WhisperReceive(GameLiving source, string text)
    {
        if (!base.WhisperReceive(source, text) || source is not GamePlayer player)
            return false;

        if (!CanUseService(player))
        {
            player.TempProperties.RemoveProperty(PendingItemKey);
            return true;
        }

        DbInventoryItem item = player.TempProperties.GetProperty<DbInventoryItem>(PendingItemKey);
        if (item == null)
            return false;

        if (!TryGetRange(item, out SpeedRange range))
        {
            player.TempProperties.RemoveProperty(PendingItemKey);
            SayTo(player, "The measure has slipped from my grasp. Hand me the item again, and we will begin anew.");
            return true;
        }

        string normalized = NormalizeChoice(text);
        if (!TryParseSpeed(normalized, out int selectedSpeed) || selectedSpeed < range.Min || selectedSpeed > range.Max)
            return false;

        if (!ReplaceWithUniqueSpeedItem(player, item, selectedSpeed))
            return true;

        player.TempProperties.RemoveProperty(PendingItemKey);
        return true;
    }

    private bool CanUseService(GamePlayer player)
    {
        if (player?.HasCharacterMode(CharacterMode.I50) == true)
            return true;

        SayTo(player, "These tools are sworn to the instant fifty path. Come back when that mark is upon you, and I will hear your steel.");
        return false;
    }

    private static void SendSpeedOptions(GamePlayer player, DbInventoryItem item, SpeedRange range)
    {
        StringBuilder options = new();
        for (int speed = range.Min; speed <= range.Max; speed++)
        {
            if (options.Length > 0)
                options.Append(' ');

            options.Append('[').Append(FormatSpeed(speed)).Append(']');
        }

        player.Out.SendMessage(
            $"The weight of {item.Name} can be tuned to these tempos:\n{options}",
            eChatType.CT_System,
            eChatLoc.CL_PopupWindow);
    }

    private static bool TryGetRange(DbInventoryItem item, out SpeedRange range)
    {
        int slot = item.Item_Type;
        int damage = item.Type_Damage;

        range = (eObjectType)item.Object_Type switch
        {
            eObjectType.Piercing when slot == Slot.LEFTHAND => new SpeedRange(22, 33),
            eObjectType.Piercing => new SpeedRange(22, 39),
            eObjectType.Blades when slot == Slot.LEFTHAND => new SpeedRange(24, 38),
            eObjectType.Blades => new SpeedRange(24, 43),
            eObjectType.Blunt when slot == Slot.LEFTHAND => new SpeedRange(26, 42),
            eObjectType.Blunt => new SpeedRange(26, 43),
            eObjectType.Scythe => new SpeedRange(35, 55),
            eObjectType.CelticSpear => new SpeedRange(35, 57),
            eObjectType.LargeWeapons when damage == (int)eDamageType.Crush => new SpeedRange(45, 55),
            eObjectType.LargeWeapons => new SpeedRange(44, 55),
            eObjectType.RecurveBow => new SpeedRange(40, 55),

            eObjectType.Sword when slot == Slot.TWOHAND => new SpeedRange(40, 57),
            eObjectType.Sword => new SpeedRange(23, 42),
            eObjectType.Hammer when slot == Slot.TWOHAND => new SpeedRange(45, 58),
            eObjectType.Hammer => new SpeedRange(28, 41),
            eObjectType.Axe when slot == Slot.TWOHAND => new SpeedRange(46, 57),
            eObjectType.Axe when slot == Slot.LEFTHAND => new SpeedRange(24, 40),
            eObjectType.Axe => new SpeedRange(24, 42),
            eObjectType.LeftAxe => new SpeedRange(24, 40),
            eObjectType.Spear when damage == (int)eDamageType.Thrust => new SpeedRange(39, 55),
            eObjectType.Spear => new SpeedRange(43, 55),
            eObjectType.HandToHand when damage == (int)eDamageType.Thrust => new SpeedRange(28, 40),
            eObjectType.HandToHand => new SpeedRange(25, 40),
            eObjectType.CompositeBow => new SpeedRange(40, 51),

            eObjectType.ThrustWeapon when slot == Slot.LEFTHAND => new SpeedRange(22, 33),
            eObjectType.ThrustWeapon => new SpeedRange(22, 42),
            eObjectType.SlashingWeapon when slot == Slot.LEFTHAND => new SpeedRange(23, 32),
            eObjectType.SlashingWeapon => new SpeedRange(23, 43),
            eObjectType.CrushingWeapon when slot == Slot.LEFTHAND => new SpeedRange(25, 41),
            eObjectType.CrushingWeapon => new SpeedRange(25, 44),
            eObjectType.Flexible => new SpeedRange(30, 41),
            eObjectType.TwoHandedWeapon when damage == (int)eDamageType.Thrust => new SpeedRange(37, 55),
            eObjectType.TwoHandedWeapon when damage == (int)eDamageType.Crush => new SpeedRange(45, 55),
            eObjectType.TwoHandedWeapon => new SpeedRange(40, 55),
            eObjectType.PolearmWeapon when damage == (int)eDamageType.Thrust => new SpeedRange(42, 57),
            eObjectType.PolearmWeapon when damage == (int)eDamageType.Crush => new SpeedRange(50, 59),
            eObjectType.PolearmWeapon => new SpeedRange(45, 60),
            eObjectType.Longbow => new SpeedRange(40, 56),
            eObjectType.Crossbow => new SpeedRange(38, 54),

            eObjectType.Staff => new SpeedRange(30, 55),
            eObjectType.Shield when damage >= 3 => new SpeedRange(35, 48),
            eObjectType.Shield when damage == 2 => new SpeedRange(30, 43),
            eObjectType.Shield => new SpeedRange(25, 34),
            _ => default
        };

        return range.Min > 0 && range.Max >= range.Min;
    }

    private bool ReplaceWithUniqueSpeedItem(GamePlayer player, DbInventoryItem originalItem, int selectedSpeed)
    {
        if (originalItem.OwnerID != player.InternalID)
        {
            SayTo(player, "I will not lay hammer to another soul's steel.");
            return false;
        }

        eInventorySlot replacementSlot = GetReplacementSlot(player, originalItem);
        if (replacementSlot == eInventorySlot.Invalid)
        {
            player.Out.SendMessage("Make room in your pack. Fine work needs somewhere safe to rest when it leaves the anvil.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            return false;
        }

        DbInventoryItem newInventoryItem = CreateUniqueSpeedItem(originalItem, selectedSpeed);
        if (!player.Inventory.RemoveItem(originalItem))
        {
            SayTo(player, "The item slipped before I could set it upon the anvil.");
            return false;
        }

        if (!player.Inventory.AddItem(replacementSlot, newInventoryItem))
        {
            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, originalItem);
            SayTo(player, "The work is done, but I could not place it safely back in your keeping.");
            return false;
        }

        player.Out.SendInventoryItemsUpdate([newInventoryItem]);
        GameInventoryObjectExtensions.SaveItem(newInventoryItem);
        player.Inventory.SaveIntoDatabase(player.InternalID);
        SayTo(player, $"There. {newInventoryItem.Name} now carries a {FormatSpeed(selectedSpeed)} tempo. May it answer cleanly when battle calls.");
        return true;
    }

    private static DbInventoryItem CreateUniqueSpeedItem(DbInventoryItem originalItem, int selectedSpeed)
    {
        DbItemUnique unique = new(originalItem.Template);
        BlackthornPatternItemCopyHelper.CopyItemProperties(originalItem, unique);
        unique.SPD_ABS = selectedSpeed;

        DbInventoryItem newInventoryItem = GameInventoryItem.Create(unique);
        newInventoryItem.IsCrafted = originalItem.IsCrafted;
        newInventoryItem.Creator = originalItem.Creator;
        newInventoryItem.Color = originalItem.Color;
        newInventoryItem.Count = 1;
        newInventoryItem.CopyBreadcrumbsFrom(originalItem.GetBreadcrumbs());
        BlackthornPatternItemCopyHelper.CopyProgressionData(originalItem, newInventoryItem);
        return newInventoryItem;
    }

    private static eInventorySlot GetReplacementSlot(GamePlayer player, DbInventoryItem item)
    {
        if (item.SlotPosition >= (int)eInventorySlot.MinEquipable && item.SlotPosition <= (int)eInventorySlot.MaxEquipable)
            return (eInventorySlot)item.SlotPosition;

        if (item.SlotPosition >= (int)eInventorySlot.FirstBackpack && item.SlotPosition <= (int)eInventorySlot.LastBackpack)
            return (eInventorySlot)item.SlotPosition;

        return player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
    }

    private static string NormalizeChoice(string text)
    {
        return (text ?? string.Empty).Trim().Trim('[', ']').Trim();
    }

    private static bool TryParseSpeed(string text, out int speed)
    {
        speed = 0;
        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
            return false;

        decimal tenths = parsed * 10m;
        if (tenths != decimal.Truncate(tenths))
            return false;

        speed = (int)tenths;
        return true;
    }

    private static string FormatSpeed(int speed)
    {
        return (speed / 10m).ToString("0.0", CultureInfo.InvariantCulture);
    }
}
