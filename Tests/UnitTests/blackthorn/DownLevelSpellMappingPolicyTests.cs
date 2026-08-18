using System.Collections.Generic;
using System.Linq;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class DownLevelSpellMappingPolicyTests
{
    private static Spell CreateSpell(int id, int level, eSpellType type = eSpellType.DamageOverTime)
    {
        // The lightweight Spell constructor doesn't populate CustomParamsDictionary (only the
        // DbSpell-backed constructor does), but HasSubSpell/MultipleSubSpells dereference it, so it
        // must be initialized manually for these synthetic test spells.
        return new Spell($"TestSpell{id}", id, 0, level, 0, type)
        {
            CustomParamsDictionary = new Dictionary<string, object>()
        };
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetSpecLineMultiplier_BaseLine_AlwaysReturnsOne()
    {
        double actual = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: true, specLineLevel: 5, characterLevel: 50);

        Assert.Equal(1, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(40, 40, 1.0)]
    [InlineData(20, 40, 0.5)]
    public void GetSpecLineMultiplier_NonBaseLine_ReturnsSpecOverCharacterLevelRatio(int specLineLevel, int characterLevel, double expected)
    {
        double actual = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: false, specLineLevel, characterLevel);

        Assert.Equal(expected, actual, precision: 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetSpecLineMultiplier_GuardsAgainstZeroCharacterLevel()
    {
        double actual = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: false, specLineLevel: 10, characterLevel: 0);

        Assert.Equal(1, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetMaxSpellLevel_ToleratesOneLevelUpWithoutRetraining()
    {
        // Player was real level 40, fully trained (spec == level), downleveled to 18: exact match.
        double multBeforeLevelUp = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: false, specLineLevel: 40, characterLevel: 40);
        int maxBefore = DownLevelSpellMappingPolicy.GetMaxSpellLevel(multBeforeLevelUp, downLevelTo: 18);
        Assert.Equal(18, maxBefore);

        // Dings to 41 without retraining yet. Flooring used to knock this down to 17 and drop the
        // level-18 spell out of range on every single level-up -- this is the reported bug.
        double multAfterLevelUp = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: false, specLineLevel: 40, characterLevel: 41);
        int maxAfter = DownLevelSpellMappingPolicy.GetMaxSpellLevel(multAfterLevelUp, downLevelTo: 18);

        Assert.Equal(18, maxAfter);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetMaxSpellLevel_EventuallyDropsAsTrainingLagsFurtherBehind()
    {
        // A wide, sustained gap between spec level and character level should still lower the cap --
        // rounding should only smooth over small, transient lag, not remove the scaling entirely.
        double mult = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: false, specLineLevel: 30, characterLevel: 40);
        int max = DownLevelSpellMappingPolicy.GetMaxSpellLevel(mult, downLevelTo: 18);

        Assert.True(max < 18, $"Expected max spell level to drop below 18 for a large training gap, got {max}");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildSpellMapping_MapsHighestCurrentSpellToHighestAvailableTier()
    {
        var allSpells = new List<Spell>
        {
            CreateSpell(1, 12),
            CreateSpell(2, 18),
            CreateSpell(3, 24),
            CreateSpell(4, 30),
            CreateSpell(5, 36),
        };

        // Fully trained (specLineLevel 40, so all 5 tiers are "current"), downleveled such that only
        // the level-18 tier and below qualify -- mirrors "real level 40 downleveled to 18" from the
        // original bug report, where the level-36 spell correctly became the level-18 spell.
        var mapping = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 40, maxSpellLevel: 18);

        Assert.True(mapping.ContainsKey(5));
        Assert.Equal(18, mapping[5].Level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildSpellMapping_PreservesPetTiersAlreadyUnderDownlevelCap()
    {
        var allSpells = new List<Spell>
        {
            CreateSpell(1, 7, eSpellType.SummonUnderhill),
            CreateSpell(2, 15, eSpellType.SummonUnderhill),
            CreateSpell(3, 23, eSpellType.SummonUnderhill),
            CreateSpell(4, 32, eSpellType.SummonUnderhill),
            CreateSpell(5, 40, eSpellType.SummonUnderhill),
        };

        var mapping = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 40, maxSpellLevel: 30);

        Assert.Equal(7, mapping[1].Level);
        Assert.Equal(15, mapping[2].Level);
        Assert.Equal(23, mapping[3].Level);
        Assert.Equal(23, mapping[4].Level);
        Assert.Equal(23, mapping[5].Level);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildSpellMapping_LevelUpDoesNotDropSpellFromMapWhenLowerTierExists()
    {
        // Regression test: after a level-up nudges maxSpellLevel down by one (18 -> 17) before the
        // player retrains, the previously-mapped level-36 spell must still resolve to *some* legal
        // tier instead of disappearing from the map entirely -- that's what caused spells to become
        // uncastable ("too high level to cast") after leveling up while downleveled.
        var allSpells = new List<Spell>
        {
            CreateSpell(1, 12),
            CreateSpell(2, 18),
            CreateSpell(3, 24),
            CreateSpell(4, 30),
            CreateSpell(5, 36),
        };

        var mapping = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 40, maxSpellLevel: 17);

        Assert.True(mapping.ContainsKey(5));
        Assert.Equal(12, mapping[5].Level); // falls back to the next tier down, not dropped entirely
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildSpellMapping_EveryCurrentSpellGetsAMappingWhenAnyTierIsAvailable()
    {
        var allSpells = Enumerable.Range(1, 8).Select(i => CreateSpell(i, i * 5)).ToList(); // levels 5,10,...,40

        // Only the level-5 tier qualifies under the cap, but every one of the 8 current spells should
        // still map to it instead of some being silently dropped (the original bug: grouping by
        // "available" spells skipped a group entirely once none of its tiers qualified).
        var mapping = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 40, maxSpellLevel: 7);

        Assert.Equal(8, mapping.Count);
        Assert.All(mapping.Values, spell => Assert.Equal(5, spell.Level));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildSpellMapping_SpellWithNoTierUnderCapIsLeftUnmapped()
    {
        // If the entire ability line sits above the downlevel target, there's genuinely nothing to
        // downgrade to. Leaving it unmapped (and therefore blocked from casting) is correct here.
        var allSpells = new List<Spell>
        {
            CreateSpell(1, 24),
            CreateSpell(2, 36),
        };

        var mapping = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 40, maxSpellLevel: 10);

        Assert.Empty(mapping);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildSpellMapping_OnlyMapsSpellsUpToSpecLineLevel()
    {
        var allSpells = new List<Spell>
        {
            CreateSpell(1, 18),
            CreateSpell(2, 36), // above specLineLevel -- player hasn't trained this tier yet
        };

        var mapping = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 20, maxSpellLevel: 18);

        Assert.True(mapping.ContainsKey(1));
        Assert.False(mapping.ContainsKey(2));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildSpellMapping_DoesNotGroupSpellsOfDifferentSpellTypesTogether()
    {
        var dot = CreateSpell(1, 36, eSpellType.DamageOverTime);
        var bolt = CreateSpell(2, 36, eSpellType.Bolt);
        var allSpells = new List<Spell> { dot, bolt };

        var mapping = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 40, maxSpellLevel: 36);

        Assert.Equal(2, mapping.Count);
        Assert.Equal(eSpellType.DamageOverTime, mapping[1].SpellType);
        Assert.Equal(eSpellType.Bolt, mapping[2].SpellType);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyHighWaterMark_ReturnsNaturalValueWhenNoPreviousMark()
    {
        int actual = DownLevelSpellMappingPolicy.ApplyHighWaterMark(naturalMaxSpellLevel: 18, previousHighWaterMark: null);

        Assert.Equal(18, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyHighWaterMark_NeverDropsBelowPreviousMark()
    {
        // Natural value dipped from 18 to 17 (e.g. a level-up without retraining) -- the grace period
        // should hold the ceiling at the previously-granted 18 instead of letting it regress.
        int actual = DownLevelSpellMappingPolicy.ApplyHighWaterMark(naturalMaxSpellLevel: 17, previousHighWaterMark: 18);

        Assert.Equal(18, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyHighWaterMark_RisesWhenNaturalValueIncreases()
    {
        // Actually retraining the line (raising specLineLevel) should still let the cap climb.
        int actual = DownLevelSpellMappingPolicy.ApplyHighWaterMark(naturalMaxSpellLevel: 20, previousHighWaterMark: 18);

        Assert.Equal(20, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HighWaterMark_PreventsLevelUpFromRevokingAnAbilityWithNoLowerTier()
    {
        // Reproduces the exact reported scenario: a level 24 character, fully trained in a spec line,
        // downlevels to 18. The ability in question only has a single tier at level 18 (no lower tier
        // to fall back on -- e.g. a "Matter" line DoT). Leveling up to 25 without retraining must not
        // revoke it.
        var allSpells = new List<Spell> { CreateSpell(1, 18) };

        // At downlevel activation: real level 24, spec line fully trained to 24.
        double multAtStart = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: false, specLineLevel: 24, characterLevel: 24);
        int naturalAtStart = DownLevelSpellMappingPolicy.GetMaxSpellLevel(multAtStart, downLevelTo: 18);
        int maxAtStart = DownLevelSpellMappingPolicy.ApplyHighWaterMark(naturalAtStart, previousHighWaterMark: null);

        Assert.Equal(18, maxAtStart);
        var mappingAtStart = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 24, maxSpellLevel: maxAtStart);
        Assert.True(mappingAtStart.ContainsKey(1), "Spell should be castable immediately after downleveling.");

        // Dings to 25 without retraining that line (specLineLevel stays 24).
        double multAfterLevelUp = DownLevelSpellMappingPolicy.GetSpecLineMultiplier(isBaseLine: false, specLineLevel: 24, characterLevel: 25);
        int naturalAfterLevelUp = DownLevelSpellMappingPolicy.GetMaxSpellLevel(multAfterLevelUp, downLevelTo: 18);

        // Without the grace period this drops to 17, which would silently remove the level-18-only
        // ability from the map -- this is the bug the player hit in practice.
        Assert.Equal(17, naturalAfterLevelUp);
        var mappingWithoutGrace = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 24, maxSpellLevel: naturalAfterLevelUp);
        Assert.False(mappingWithoutGrace.ContainsKey(1), "Sanity check: without the grace period the ability would be revoked.");

        // With the grace period applied (feeding the previous session's high-water mark back in), the
        // ability must remain castable.
        int maxAfterLevelUp = DownLevelSpellMappingPolicy.ApplyHighWaterMark(naturalAfterLevelUp, previousHighWaterMark: maxAtStart);
        Assert.Equal(18, maxAfterLevelUp);
        var mappingAfterLevelUp = DownLevelSpellMappingPolicy.BuildSpellMapping(allSpells, specLineLevel: 24, maxSpellLevel: maxAfterLevelUp);
        Assert.True(mappingAfterLevelUp.ContainsKey(1), "Leveling up without retraining must not revoke an already-granted ability.");
    }
}
