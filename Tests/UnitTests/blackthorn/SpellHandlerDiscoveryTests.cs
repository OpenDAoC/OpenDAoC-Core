using DOL.GS;
using DOL.GS.Spells;

namespace Blackthorn.UnitTests;

public sealed class SpellHandlerDiscoveryTests
{
    [Fact]
    public void BulkDiscovery_PreservesFirstHandlerAndAllAttributes()
    {
        var constructors = ScriptMgr.BuildSpellHandlerConstructors(
            [typeof(MultiHandler), typeof(ReplacementHandler)]);

        Assert.Equal(2, constructors.Count);
        Assert.IsType<MultiHandler>(constructors[eSpellType.CombatHeal](null!, null!, null!));
        Assert.IsType<MultiHandler>(constructors[eSpellType.DamageAdd](null!, null!, null!));

        constructors = ScriptMgr.BuildSpellHandlerConstructors(
            [typeof(ReplacementHandler), typeof(MultiHandler)]);
        Assert.IsType<ReplacementHandler>(constructors[eSpellType.CombatHeal](null!, null!, null!));
        Assert.IsType<MultiHandler>(constructors[eSpellType.DamageAdd](null!, null!, null!));
    }

    [Fact]
    public void BulkDiscovery_InvalidConstructorDoesNotHideLaterHandler()
    {
        var constructors = ScriptMgr.BuildSpellHandlerConstructors(
            [typeof(MissingConstructorHandler), typeof(AbstractHandler), typeof(ReplacementHandler)]);

        Assert.Single(constructors);
        Assert.IsType<ReplacementHandler>(constructors[eSpellType.CombatHeal](null!, null!, null!));
    }

    [Fact]
    public void BulkDiscovery_IgnoresNonHandlersAndUndefinedSpellTypes()
    {
        var constructors = ScriptMgr.BuildSpellHandlerConstructors(
            [typeof(NotAHandler), typeof(UndefinedSpellHandler)]);

        Assert.Empty(constructors);
    }

    [SpellHandler(eSpellType.CombatHeal)]
    [SpellHandler(eSpellType.DamageAdd)]
    [SpellHandler(eSpellType.DamageAdd)]
    public sealed class MultiHandler(GameLiving caster, Spell spell, SpellLine line)
        : SpellHandler(caster, spell, line);

    [SpellHandler(eSpellType.CombatHeal)]
    public sealed class ReplacementHandler(GameLiving caster, Spell spell, SpellLine line)
        : SpellHandler(caster, spell, line);

    [SpellHandler(eSpellType.CombatHeal)]
    public sealed class MissingConstructorHandler() : SpellHandler(null!, null!, null!);

    [SpellHandler(eSpellType.CombatHeal)]
    public abstract class AbstractHandler(GameLiving caster, Spell spell, SpellLine line)
        : SpellHandler(caster, spell, line);

    [SpellHandler(eSpellType.CombatHeal)]
    public sealed class NotAHandler;

    [SpellHandler((eSpellType)short.MaxValue)]
    public sealed class UndefinedSpellHandler(GameLiving caster, Spell spell, SpellLine line)
        : SpellHandler(caster, spell, line);
}
