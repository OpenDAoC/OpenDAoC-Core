using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotSpellCatalogTests
{
    static Spell Spell(int id, int level) => new("spell " + id, id, 0, level, 0, eSpellType.Heal);
    static SpellLine Line(string key, bool baseline) => new(key, key, "spec", baseline);

    static List<(Spell Spell, SpellLine Line)> Reference(IList<Specialization> specs, int classId, int level,
        Func<string, IList<Tuple<SpellLine, int>>> readLines, Func<string, List<Spell>> readSpells)
    {
        var found = new List<(Spell Spell, SpellLine Line)>();
        foreach (Specialization spec in specs)
        {
            var lines = readLines(spec.KeyName);
            var bases = lines.Where(x => x.Item1.IsBaseLine && x.Item2 == classId).ToList();
            if (bases.Count == 0) bases = lines.Where(x => x.Item1.IsBaseLine && x.Item2 == 0).ToList();
            var trained = lines.Where(x => !x.Item1.IsBaseLine && x.Item2 == classId).ToList();
            if (trained.Count == 0) trained = lines.Where(x => !x.Item1.IsBaseLine && x.Item2 == 0).ToList();
            foreach ((SpellLine line, int max) in bases.Select(x => (x.Item1, level)).Concat(trained.Select(x => (x.Item1, spec.Level))))
                foreach (Spell spell in readSpells(line.KeyName))
                    if (spell.Level <= max && !found.Any(x => x.Spell.ID == spell.ID)) found.Add((spell, line));
        }
        return found;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(9)]
    public void DiscoveryMatchesClassFallbackAndLevelRulesInOriginalOrder(int classId)
    {
        var random = new Random(948);
        var specs = new List<Specialization> { new("one", "one", 0), new("two", "two", 0) };
        var bySpec = new Dictionary<string, IList<Tuple<SpellLine, int>>>();
        var byLine = new Dictionary<string, List<Spell>>();
        foreach (Specialization spec in specs)
        {
            var lines = new List<Tuple<SpellLine, int>>(); bySpec.Add(spec.KeyName, lines);
            // Mixed input order deliberately puts spec lines before base lines.
            for (int i = 0; i < 8; i++)
            {
                // Class 2 has only a base override; class 3 only a spec override.
                if (i is 4 or 7) continue;
                var line = Line(spec.KeyName + i, (i & 1) != 0);
                lines.Add(Tuple.Create(line, i / 2));
                var spells = new List<Spell>(); byLine.Add(line.KeyName, spells);
                for (int j = 0; j < 20; j++) spells.Add(Spell(random.Next(1, 40), random.Next(1, 51)));
            }
        }
        for (int level = 1; level <= 50; level++)
        {
            specs[0].Level = Math.Max(1, level / 2); specs[1].Level = level;
            var expected = Reference(specs, classId, level, key => bySpec[key], key => byLine[key]);
            var actual = BotSpellCatalog.Read(specs, classId, level, key => bySpec[key], key => byLine[key]);
            Assert.Equal(expected.Count, actual.Entries.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Same(expected[i].Spell, actual.Entries[i].Spell);
                Assert.Same(expected[i].Line, actual.Entries[i].Line);
            }
        }
    }

    [Fact]
    public void CooldownGroupsPreserveFirstLineAndExcludeUsableSkillAdditions()
    {
        var catalog = new BotSpellCatalog();
        SpellLine first = Line("same", true), second = Line("same", false), differentCase = Line("Same", true);
        SpellLine nullKey = Line(null, true);
        Spell a = Spell(1, 5), b = Spell(2, 10), c = Spell(3, 10);
        catalog.Add(a, first); catalog.Add(b, second); catalog.Add(c, differentCase);
        catalog.Add(Spell(4, 1), nullKey); catalog.Add(Spell(5, 1), nullKey);
        var expected = catalog.Entries.GroupBy(x => x.Line.KeyName).Select(g => (g.First().Line, g.Select(x => (Skill)x.Spell).ToList())).ToList();
        var groups = catalog.GroupListSpells();
        catalog.AppendUsableSkills(new() { (Spell(1, 50), second), (Spell(6, 50), second), (first, second), (Spell(7, 50), a) });
        catalog.SortByLevel();
        Assert.Equal(expected.Count, groups.Count);
        for (int i = 0; i < groups.Count; i++) { Assert.Same(expected[i].Item1, groups[i].Item1); Assert.Equal(expected[i].Item2, groups[i].Item2); }
        Assert.Same(first, groups[0].Item1);
        Assert.DoesNotContain(groups.SelectMany(x => x.Item2), x => x.ID is 6 or 7);
        Assert.Same(a, catalog.Entries.Single(x => x.Spell.ID == 1).Spell);
    }

    [Fact]
    public void StableLevelOrderAndDuplicateFilteringMatchOriginal()
    {
        var catalog = new BotSpellCatalog(); var line = Line("line", true);
        foreach (int level in new[] { 5, 50, 50, 1, 20, 50, 0 }) catalog.Add(Spell(catalog.Entries.Count, level), line);
        catalog.AppendUsableSkills(new() { (Spell(1, 99), line), (Spell(99, 50), line), (line, line), (Spell(100, 60), Spell(101, 1)) });
        var expected = catalog.Entries.OrderByDescending(x => x.Spell.Level).ToArray();
        catalog.SortByLevel();
        Assert.Equal(expected, catalog.Entries);
        Assert.Equal(new[] { 1, 2, 5, 99 }, catalog.Entries.Take(4).Select(x => x.Spell.ID));
        Assert.DoesNotContain(catalog.Entries, x => x.Spell.ID == 100);
        catalog.SortByLevel();
        Assert.Equal(expected, catalog.Entries);
    }

    [Fact]
    public void EmptyAndIndependentCataloguesDoNotShareMutableGroups()
    {
        var empty = BotSpellCatalog.Read(Array.Empty<Specialization>(), 1, 50, _ => throw new Exception(), _ => throw new Exception());
        Assert.Empty(empty.GroupListSpells()); empty.SortByLevel();
        SpellLine line = Line("line", true); empty.Add(Spell(1, 1), line);
        var first = empty.GroupListSpells(); var second = empty.GroupListSpells();
        first[0].Item2.Clear();
        Assert.Single(second[0].Item2);
        Assert.Single(empty.Entries);
    }
}
