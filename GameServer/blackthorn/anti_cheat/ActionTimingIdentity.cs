using System;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DOL.GS.Styles;

namespace DOL.GS.AntiCheat
{
    /// <summary>Uses already-resolved skills; never queries the database in the packet path.</summary>
    public static class ActionTimingIdentity
    {
        private static readonly ConditionalWeakTable<Skill, CachedIdentity> Identities = new();

        public static string Resolve(Skill skill)
        {
            if (skill == null) return null;
            CachedIdentity cached = Identities.GetValue(skill, static s => new CachedIdentity(s));
            // Abilities can change rank on the same object.
            lock (cached)
            {
                if (cached.Id != skill.ID || cached.Level != skill.Level)
                    cached.Refresh(skill);
                return cached.Key;
            }
        }

        private sealed class CachedIdentity
        {
            public int Id;
            public int Level;
            public string Key;
            public CachedIdentity(Skill skill) => Refresh(skill);
            public void Refresh(Skill skill)
            {
                Id = skill.ID;
                Level = skill.Level;
                Key = skill switch
                {
                    Style style when style.ID > 0 => $"S:{style.ClassID}:{style.ID}",
                    Spell spell when spell.ID > 0 => $"P:{spell.ID}",
                    NamedSkill named when !string.IsNullOrEmpty(named.KeyName) => $"N:{(int)named.SkillType}:{Compact(named.KeyName)}:{named.Level}",
                    _ => $"U:{(int)skill.SkillType}:{skill.ID}:{skill.Level}"
                };
            }
        }

        private static string Compact(string key)
        {
            key ??= string.Empty;
            return key.Length <= 60 ? key : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        }
    }
}
