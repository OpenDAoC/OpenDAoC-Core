using System;
using System.Collections.Generic;

namespace DOL.GS.Bots
{
    /// <summary>One spell refresh, preserving the first occurrence of each ID and stable level order.</summary>
    internal sealed class BotSpellCatalog
    {
        internal readonly record struct Entry(Spell Spell, SpellLine Line, int Order);
        internal List<Entry> Entries { get; } = new();
        private readonly HashSet<int> _ids = new();

        internal void Add(Spell spell, SpellLine line)
        {
            if (_ids.Add(spell.ID)) Entries.Add(new(spell, line, Entries.Count));
        }

        internal static BotSpellCatalog Read(IList<Specialization> specs, int classId, int level,
            Func<string, IList<Tuple<SpellLine, int>>> readLines, Func<string, List<Spell>> readSpells)
        {
            BotSpellCatalog catalog = new();
            foreach (Specialization spec in specs)
            {
                IList<Tuple<SpellLine, int>> lines = readLines(spec.KeyName);
                bool classBase = false, classSpec = false;
                foreach (Tuple<SpellLine, int> item in lines)
                {
                    bool baseline = item.Item1.IsBaseLine;
                    if (item.Item2 == classId)
                    {
                        if (baseline) classBase = true;
                        else classSpec = true;
                    }
                }
                // Native discovery visits baseline spells before spec spells. Class hints
                // suppress generic lines independently for each of those two categories.
                for (int category = 0; category < 2; category++)
                {
                    bool baseline = category == 0;
                    int hint = (baseline ? classBase : classSpec) ? classId : 0;
                    int maximum = baseline ? level : spec.Level;
                    foreach (Tuple<SpellLine, int> item in lines)
                    {
                        SpellLine line = item.Item1;
                        if (line.IsBaseLine != baseline || item.Item2 != hint) continue;
                        foreach (Spell spell in readSpells(line.KeyName))
                            if (spell.Level <= maximum) catalog.Add(spell, line);
                    }
                }
            }
            return catalog;
        }

        internal void AppendUsableSkills(List<(Skill Skill, Skill Line)> skills)
        {
            foreach ((Skill skill, Skill line) in skills)
                if (skill is Spell spell && line is SpellLine spellLine) Add(spell, spellLine);
        }

        internal List<(SpellLine, List<Skill>)> GroupListSpells()
        {
            List<(SpellLine, List<Skill>)> groups = new();
            Dictionary<string, int> byKey = new(StringComparer.Ordinal);
            int nullKey = -1;
            foreach (Entry entry in Entries)
            {
                string key = entry.Line.KeyName;
                int index;
                if (key == null) index = nullKey;
                else if (!byKey.TryGetValue(key, out index)) index = -1;
                if (index < 0)
                {
                    index = groups.Count;
                    groups.Add((entry.Line, new List<Skill>()));
                    if (key == null) nullKey = index;
                    else byKey.Add(key, index);
                }
                groups[index].Item2.Add(entry.Spell);
            }
            return groups;
        }

        internal void SortByLevel()
        {
            Entries.Sort(static (a, b) =>
            {
                int level = b.Spell.Level.CompareTo(a.Spell.Level);
                // List.Sort is unstable: the discovery index retains OrderByDescending's
                // tie order, which decides equal-level buffs, resurrection and pet choices.
                return level != 0 ? level : a.Order.CompareTo(b.Order);
            });
        }
    }
}
