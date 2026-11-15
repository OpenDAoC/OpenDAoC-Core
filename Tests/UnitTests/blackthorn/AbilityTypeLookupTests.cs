using DOL.GS;

namespace Blackthorn.UnitTests;

/// <summary>
/// <see cref="GameLiving.HasAbility(System.Type)"/> and <see cref="GameLiving.GetAbility{T}"/> are served from a type
/// index. They must agree with a scan of the abilities: an ability of exactly that runtime type, while one is held.
/// </summary>
public sealed class AbilityTypeLookupTests
{
    [Fact]
    public void Lookup_MatchesExactRuntimeTypeOnly()
    {
        var living = new TestLiving();
        living.AddAbility(new DerivedAbility("derived"), false);

        Assert.True(living.HasAbility(typeof(DerivedAbility)));
        Assert.False(living.HasAbility(typeof(BaseAbility)));
        Assert.Null(living.GetAbility<BaseAbility>());
        Assert.Equal("derived", living.GetAbility<DerivedAbility>()!.KeyName);
    }

    [Fact]
    public void SharedType_RemovingOneKeyKeepsTheOther()
    {
        // Mirrors 'Mastery of Stealth' / 'AtlasOF_MasteryOfStealth', which share one ability type.
        var living = new TestLiving();
        living.AddAbility(new BaseAbility("first"), false);
        living.AddAbility(new BaseAbility("second"), false);
        Assert.Equal("first", living.GetAbility<BaseAbility>()!.KeyName);

        Assert.True(living.RemoveAbility("first", false));
        Assert.True(living.HasAbility(typeof(BaseAbility)));
        Assert.Equal("second", living.GetAbility<BaseAbility>()!.KeyName);

        Assert.True(living.RemoveAbility("second", false));
        Assert.False(living.HasAbility(typeof(BaseAbility)));
        Assert.Null(living.GetAbility<BaseAbility>());
    }

    [Fact]
    public void RemoveAllAbilities_ClearsTheIndex()
    {
        var living = new TestLiving();
        living.AddAbility(new BaseAbility("first"), false);
        living.AddAbility(new OtherAbility("other"), false);

        living.ClearAbilities();

        Assert.False(living.HasAbility(typeof(BaseAbility)));
        Assert.False(living.HasAbility(typeof(OtherAbility)));
        Assert.Null(living.GetAbility<OtherAbility>());
    }

    [Fact]
    public void RandomAddRemove_MatchesAbilityScan()
    {
        var random = new Random(1234);
        var living = new TestLiving();
        Func<string, Ability>[] factories = [k => new BaseAbility(k), k => new DerivedAbility(k), k => new OtherAbility(k)];

        for (int step = 0; step < 2_000; step++)
        {
            string key = $"key-{random.Next(24)}";

            if (random.Next(3) == 0)
                living.RemoveAbility(key, false);
            else if (living.GetAbility(key) == null)
                living.AddAbility(factories[random.Next(factories.Length)](key), false);

            if (random.Next(500) == 0)
                living.ClearAbilities();

            AssertMatchesScan<BaseAbility>(living);
            AssertMatchesScan<DerivedAbility>(living);
            AssertMatchesScan<OtherAbility>(living);
        }
    }

    private static void AssertMatchesScan<T>(GameLiving living) where T : Ability
    {
        List<Ability> held = (living.GetAbilities() ?? []).Where(a => a.GetType() == typeof(T)).ToList();
        T found = living.GetAbility<T>();

        Assert.Equal(held.Count > 0, living.HasAbility(typeof(T)));

        if (held.Count == 0)
            Assert.Null(found);
        else
            Assert.Contains(found, held);
    }

    private class BaseAbility(string key) : Ability(key, key, "", 0, 0, 1, 0);
    private sealed class DerivedAbility(string key) : BaseAbility(key);
    private sealed class OtherAbility(string key) : Ability(key, key, "", 0, 0, 1, 0);

    private sealed class TestLiving : GameLiving
    {
        public override eGameObjectType GameObjectType => eGameObjectType.NPC;

        public void ClearAbilities()
        {
            lock (_abilitiesLock)
            {
                ClearAbilitiesUnlocked();
            }
        }
    }
}
