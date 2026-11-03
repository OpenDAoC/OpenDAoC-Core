using DOL.Database;
using DOL.GS;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class MarketSearchItemAbilityTests
{
    [Fact]
    public void NativeOffensiveProcAbilityMatchesOnlyOffensiveProcSpells()
    {
        Assert.True(ItemSpellTypeCache.MatchesLegacyItemAbility(25, eSpellType.OffensiveProc));
        Assert.True(ItemSpellTypeCache.MatchesLegacyItemAbility(25, eSpellType.OffensiveProcPvE));
        Assert.False(ItemSpellTypeCache.MatchesLegacyItemAbility(25, eSpellType.DefensiveProc));
    }

    [Fact]
    public void NativeDefensiveProcAbilityMatchesOnlyDefensiveProcSpells()
    {
        Assert.True(ItemSpellTypeCache.MatchesLegacyItemAbility(64, eSpellType.DefensiveProc));
        Assert.False(ItemSpellTypeCache.MatchesLegacyItemAbility(64, eSpellType.OffensiveProc));
    }

    [Fact]
    public void ProcCategoryUsesTheItemContainerToSeparateOffensiveAndDefensiveProcs()
    {
        var weapon = new DbInventoryItem(new DbItemTemplate
        {
            Id_nb = "test_weapon_proc",
            Object_Type = (int)eObjectType.Sword,
            ProcSpellID = 1001
        });
        var armor = new DbInventoryItem(new DbItemTemplate
        {
            Id_nb = "test_armor_proc",
            Object_Type = (int)eObjectType.Chain,
            ProcSpellID = 1002
        });

        MethodInfo hasLegacyItemAbility = typeof(MarketSearch).GetMethod(
            "HasLegacyItemAbility",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        Assert.True((bool)hasLegacyItemAbility.Invoke(null, [weapon, 25])!);
        Assert.False((bool)hasLegacyItemAbility.Invoke(null, [weapon, 64])!);
        Assert.False((bool)hasLegacyItemAbility.Invoke(null, [armor, 25])!);
        Assert.True((bool)hasLegacyItemAbility.Invoke(null, [armor, 64])!);
    }

    [Fact]
    public void NativeAbilityDescriptionsUseGame1127Ids()
    {
        Assert.Equal("25 - Offensive Proc", ItemSpellTypeCache.GetLegacyItemAbilityDescription(25));
        Assert.Equal("64 - Defensive Proc", ItemSpellTypeCache.GetLegacyItemAbilityDescription(64));
    }
}
