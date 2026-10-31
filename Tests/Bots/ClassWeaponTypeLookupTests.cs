using System.Reflection;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.Bots.Tests;

public sealed class ClassWeaponTypeLookupTests
{
    private static readonly Func<eRealm, eCharacterClass, int, DbItemTemplate, bool> Eligible =
        typeof(BTUtils).GetMethod("IsItemGoodForRealmClass", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<eRealm, eCharacterClass, int, DbItemTemplate, bool>>();

    private static List<eObjectType> Reference(eRealm realm, eCharacterClass characterClass) => realm switch
    {
        eRealm.Albion => GeneratedUniqueItem.GetAlbionWeaponTypes(characterClass),
        eRealm.Midgard => GeneratedUniqueItem.GetMidgardWeaponTypes(characterClass),
        eRealm.Hibernia => GeneratedUniqueItem.GetHiberniaWeaponTypes(characterClass),
        _ => new()
    };

    [Fact]
    public void EveryByteClassAndObjectTypeMatchesTheOriginalRealmLists()
    {
        for (int realm = 1; realm <= 3; realm++)
        {
            for (int classValue = 0; classValue <= byte.MaxValue; classValue++)
            {
                eRealm r = (eRealm)realm;
                eCharacterClass c = (eCharacterClass)classValue;
                List<eObjectType> expected = Reference(r, c);
                for (int type = 0; type <= byte.MaxValue; type++)
                    Assert.Equal(expected.Contains((eObjectType)type), ClassWeaponTypeLookup.Contains(r, c, (eObjectType)type));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(255)]
    public void UnknownRealmsRemainEmpty(int realm)
    {
        for (int classValue = 0; classValue <= byte.MaxValue; classValue++)
            for (int type = 0; type <= byte.MaxValue; type++)
                Assert.False(ClassWeaponTypeLookup.Contains((eRealm)realm, (eCharacterClass)classValue, (eObjectType)type));
    }

    [Fact]
    public void EquipmentFilteringPreservesAxeMappingAndShieldSizeForEveryClass()
    {
        DbItemTemplate item = new();
        for (int realm = 0; realm <= 4; realm++)
        {
            for (int classValue = 0; classValue <= byte.MaxValue; classValue++)
            {
                eRealm r = (eRealm)realm;
                eCharacterClass c = (eCharacterClass)classValue;
                List<eObjectType> allowed = Reference(r, c);
                for (int type = 0; type <= byte.MaxValue; type++)
                {
                    if (!GlobalConstants.IsWeapon(type)) continue;
                    item.Object_Type = type;
                    eObjectType mapped = type == (int)eObjectType.LeftAxe ? eObjectType.Axe : (eObjectType)type;
                    for (int size = -1; size <= 4; size++)
                    {
                        item.Type_Damage = size;
                        bool expected = allowed.Contains(mapped) &&
                            (type != (int)eObjectType.Shield || size <= GeneratedUniqueItem.GetMaxShieldSizeFromClass(c));
                        Assert.Equal(expected, Eligible(r, c, 50, item));
                    }
                }
            }
        }
    }

    [Fact]
    public void CallerOwnedListsRemainIndependentOfTheLookup()
    {
        Assert.True(ClassWeaponTypeLookup.Contains(eRealm.Albion, eCharacterClass.Armsman, eObjectType.SlashingWeapon));
        List<eObjectType> first = Reference(eRealm.Albion, eCharacterClass.Armsman);
        first.Clear();
        first.Add(eObjectType.Scythe);
        Assert.True(ClassWeaponTypeLookup.Contains(eRealm.Albion, eCharacterClass.Armsman, eObjectType.SlashingWeapon));
        Assert.False(ClassWeaponTypeLookup.Contains(eRealm.Albion, eCharacterClass.Armsman, eObjectType.Scythe));
        List<eObjectType> second = Reference(eRealm.Albion, eCharacterClass.Armsman);
        Assert.Contains(eObjectType.SlashingWeapon, second);
        Assert.DoesNotContain(eObjectType.Scythe, second);
    }

    [Fact]
    public void WarmLookupsDoNotAllocate()
    {
        for (int i = 0; i < 10_000; i++)
            ClassWeaponTypeLookup.Contains(eRealm.Midgard, eCharacterClass.Warrior, eObjectType.Axe);
        int matches = 0;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100_000; i++)
            if (ClassWeaponTypeLookup.Contains(eRealm.Midgard, eCharacterClass.Warrior, eObjectType.Axe)) matches++;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(100_000, matches);
        Assert.Equal(0, allocated);
    }
}
