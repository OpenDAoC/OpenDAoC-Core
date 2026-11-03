using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class Instant50WepSpeedTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eObjectType.Sword, Slot.RIGHTHAND, eDamageType.Slash, 23, 42)]
    [InlineData(eObjectType.Sword, Slot.TWOHAND, eDamageType.Slash, 40, 57)]
    [InlineData(eObjectType.Axe, Slot.RIGHTHAND, eDamageType.Slash, 24, 42)]
    [InlineData(eObjectType.Axe, Slot.LEFTHAND, eDamageType.Slash, 24, 40)]
    [InlineData(eObjectType.Axe, Slot.TWOHAND, eDamageType.Slash, 46, 57)]
    [InlineData(eObjectType.LeftAxe, Slot.LEFTHAND, eDamageType.Slash, 24, 40)]
    [InlineData(eObjectType.Hammer, Slot.RIGHTHAND, eDamageType.Crush, 28, 41)]
    [InlineData(eObjectType.Hammer, Slot.TWOHAND, eDamageType.Crush, 45, 58)]
    [InlineData(eObjectType.Spear, Slot.TWOHAND, eDamageType.Thrust, 39, 55)]
    [InlineData(eObjectType.Spear, Slot.TWOHAND, eDamageType.Slash, 43, 55)]
    [InlineData(eObjectType.HandToHand, Slot.RIGHTHAND, eDamageType.Thrust, 28, 40)]
    [InlineData(eObjectType.HandToHand, Slot.LEFTHAND, eDamageType.Slash, 25, 40)]
    [InlineData(eObjectType.CompositeBow, Slot.RANGED, eDamageType.Thrust, 40, 51)]
    public void TryGetRange_SupportsMidgardWeaponSpeeds(
        eObjectType objectType,
        int itemType,
        eDamageType damageType,
        int expectedMin,
        int expectedMax)
    {
        var item = new DbInventoryItem
        {
            Object_Type = (int)objectType,
            Item_Type = itemType,
            Type_Damage = (int)damageType
        };

        (bool accepted, int min, int max) = InvokeTryGetRange(item);

        Assert.True(accepted);
        Assert.Equal(expectedMin, min);
        Assert.Equal(expectedMax, max);
    }

    private static (bool Accepted, int Min, int Max) InvokeTryGetRange(DbInventoryItem item)
    {
        MethodInfo method = typeof(Instant50WepSpeed).GetMethod(
            "TryGetRange",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(nameof(Instant50WepSpeed), "TryGetRange");

        object?[] arguments = [item, null];
        bool accepted = Assert.IsType<bool>(method.Invoke(null, arguments));
        object range = arguments[1] ?? throw new InvalidOperationException("Speed range was not returned.");
        Type rangeType = range.GetType();

        int min = Assert.IsType<int>(rangeType.GetProperty("Min")?.GetValue(range));
        int max = Assert.IsType<int>(rangeType.GetProperty("Max")?.GetValue(range));
        return (accepted, min, max);
    }
}
