using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Scripts;
using log4net;

namespace DOL.GS
{
    public class PatternLootGen : LootGeneratorBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static List<DbItemTemplate> CommonPatterns = new List<DbItemTemplate>();
        public static List<DbItemTemplate> RarePatterns = new List<DbItemTemplate>();
        public static List<DbItemTemplate> ExceptionalPatterns = new List<DbItemTemplate>();
        public static List<DbItemTemplate> LegendaryPatterns = new List<DbItemTemplate>();
        private static readonly eRealm[] PatternRealms = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };
        private static Dictionary<int, List<DbItemTemplate>> CommonPatternsByRealm = new();
        private static Dictionary<int, List<DbItemTemplate>> RarePatternsByRealm = new();
        private static Dictionary<int, List<DbItemTemplate>> ExceptionalPatternsByRealm = new();
        private static Dictionary<int, List<DbItemTemplate>> LegendaryPatternsByRealm = new();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            FillPatternCache();
        }

        public static DbItemTemplate GetRandomPattern(ePatternLootRarity rarity, string keyword, eRealm realm)
        {
            Dictionary<int, List<DbItemTemplate>> patternsByRealm = GetRealmPatternCache(rarity);
            if (patternsByRealm == null || patternsByRealm.Count == 0)
            {
                FillPatternCache();
                patternsByRealm = GetRealmPatternCache(rarity);
            }

            List<DbItemTemplate> patterns = GetRealmPatterns(patternsByRealm, realm);
            if (patterns == null || patterns.Count == 0)
            {
                return null;
            }

            if (string.IsNullOrEmpty(keyword))
            {
                return GetRandomPattern(patterns);
            }

            DbItemTemplate selected = null;
            int matches = 0;
            foreach (DbItemTemplate pattern in patterns)
            {
                if (pattern?.Name == null || !pattern.Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase))
                {
                    continue;
                }

                matches++;
                if (Util.Random(0, matches - 1) == 0)
                {
                    selected = pattern;
                }
            }

            return selected;
        }

        private static void FillPatternCache()
        {
            IList<DbItemTemplate> patterns = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("BTPatterns"));
            List<DbItemTemplate> commonPatterns = new();
            List<DbItemTemplate> rarePatterns = new();
            List<DbItemTemplate> exceptionalPatterns = new();
            List<DbItemTemplate> legendaryPatterns = new();

            foreach (DbItemTemplate pattern in patterns)
            {
                string id = pattern?.Id_nb;
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (id.StartsWith("common_", StringComparison.OrdinalIgnoreCase))
                {
                    commonPatterns.Add(pattern);
                }
                else if (id.StartsWith("rare_", StringComparison.OrdinalIgnoreCase))
                {
                    rarePatterns.Add(pattern);
                }
                else if (id.StartsWith("exceptional_", StringComparison.OrdinalIgnoreCase))
                {
                    exceptionalPatterns.Add(pattern);
                }
                else if (id.StartsWith("legendary_", StringComparison.OrdinalIgnoreCase))
                {
                    legendaryPatterns.Add(pattern);
                }
            }

            CommonPatterns = commonPatterns;
            RarePatterns = rarePatterns;
            ExceptionalPatterns = exceptionalPatterns;
            LegendaryPatterns = legendaryPatterns;
            CommonPatternsByRealm = BuildRealmPatternCache(commonPatterns);
            RarePatternsByRealm = BuildRealmPatternCache(rarePatterns);
            ExceptionalPatternsByRealm = BuildRealmPatternCache(exceptionalPatterns);
            LegendaryPatternsByRealm = BuildRealmPatternCache(legendaryPatterns);
        }

        private static Dictionary<int, List<DbItemTemplate>> GetRealmPatternCache(ePatternLootRarity rarity)
        {
            return rarity switch
            {
                ePatternLootRarity.Common => CommonPatternsByRealm,
                ePatternLootRarity.Rare => RarePatternsByRealm,
                ePatternLootRarity.Exceptional => ExceptionalPatternsByRealm,
                ePatternLootRarity.Legendary => LegendaryPatternsByRealm,
                _ => throw new NotImplementedException("Get random pattern for unknown pattern rarity: " + rarity)
            };
        }

        private static Dictionary<int, List<DbItemTemplate>> BuildRealmPatternCache(List<DbItemTemplate> patterns)
        {
            Dictionary<int, List<DbItemTemplate>> patternsByRealm = new();
            foreach (eRealm realm in PatternRealms)
            {
                List<DbItemTemplate> realmPatterns = new();
                int realmId = (int)realm;
                foreach (DbItemTemplate pattern in patterns)
                {
                    if (pattern == null)
                    {
                        continue;
                    }

                    if (pattern.Realm == 0 || pattern.Realm == realmId)
                    {
                        realmPatterns.Add(pattern);
                    }
                }

                patternsByRealm[realmId] = realmPatterns;
            }

            return patternsByRealm;
        }

        private static List<DbItemTemplate> GetRealmPatterns(Dictionary<int, List<DbItemTemplate>> patternsByRealm, eRealm realm)
        {
            if (patternsByRealm == null)
            {
                return null;
            }

            if (patternsByRealm.TryGetValue((int)realm, out List<DbItemTemplate> patterns))
            {
                return patterns;
            }

            return null;
        }

        private static DbItemTemplate GetRandomPattern(ePatternLootRarity rarity, eRealm realm)
        {
            List<DbItemTemplate> patterns = GetRealmPatterns(GetRealmPatternCache(rarity), realm);
            if (patterns == null || patterns.Count == 0)
            {
                FillPatternCache();
                patterns = GetRealmPatterns(GetRealmPatternCache(rarity), realm);
            }

            return GetRandomPattern(patterns);
        }

        private static DbItemTemplate GetRandomPattern(List<DbItemTemplate> patterns)
        {
            if (patterns == null || patterns.Count == 0)
            {
                return null;
            }

            return patterns[Util.Random(0, patterns.Count - 1)];
        }

        private static void AddRandomPattern(LootList loot, ePatternLootRarity rarity, eRealm realm)
        {
            DbItemTemplate pattern = GetRandomPattern(rarity, realm);
            if (pattern != null)
            {
                loot.AddFixed(pattern, 1);
            }
        }

        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);

            try
            {
                if (mob is FrontierNamedMob)
                {
                    GenerateFrontierNamedMobLoot(mob, killer, loot);
                }
                else if (mob is AlbGolestandt or MidGjalpinulva or HibCuuldurach)
                {
                    GenerateDragonLoot(mob, killer, loot);
                }
                else if (mob is GameNPC)
                {
                    GenerateNormalMobLoot(mob, killer, loot);
                }

                GenerateSpecialNamedLoot(mob, killer, loot);
            }
            catch (Exception e)
            {
                log.Error("Error generating pattern loot", e);
            }

            return loot;
        }

        private void GenerateFrontierNamedMobLoot(GameNPC mob, GameObject killer, LootList loot)
        {
            int mobLevel = mob.Level;
            bool isRvR = mob.CurrentZone.IsRvR;

            if (mobLevel is >= 50 and <= 54 && Util.Chance(isRvR ? 10 : 2))
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
            else if (mobLevel is >= 55 and <= 59 && Util.Chance(isRvR ? 20 : 5))
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
            else if (mobLevel is >= 60 and <= 64 && Util.Chance(isRvR ? 30 : 10))
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
            else if (mobLevel is >= 65 and <= 69 && Util.Chance(isRvR ? 40 : 15))
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
            else if (mobLevel >= 70)
            {
                if (isRvR)
                {
                    AddRandomPattern(loot, ePatternLootRarity.Rare, killer.Realm);
                    if (Util.Chance(35)) AddRandomPattern(loot, ePatternLootRarity.Rare, killer.Realm);
                    if (Util.Chance(10)) AddRandomPattern(loot, ePatternLootRarity.Rare, killer.Realm);
                    if (Util.Chance(1)) loot.AddFixed(GetRandomPattern(ePatternLootRarity.Common, "glow", killer.Realm), 1);
                    
                }
                else
                {
                    if (Util.Chance(25)) AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
                    if (Util.Chance(5)) AddRandomPattern(loot, ePatternLootRarity.Rare, killer.Realm);
                }
            }
        }

        /*
         * Dragon:
            Common Pattern chance: 15%
            Rare Pattern chance: 5%
            Exceptional Pattern chance: 1%
        One roll per player who participated in the kill. Odds are summed for a total chance of 21% for any pattern
         */
        private void GenerateDragonLoot(GameNPC mob, GameObject killer, LootList loot)
        {
            int roll = Util.Random(1, 100);

            if (roll == 1) 
            {
                AddRandomPattern(loot, ePatternLootRarity.Exceptional, killer.Realm);
            }
            else if (roll >= 2 && roll <= 6) 
            {
                AddRandomPattern(loot, ePatternLootRarity.Rare, killer.Realm);
            }
            else if (roll >= 7 && roll <= 21) 
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
        }

        /*
         * Mainland:
            Common Pattern chance:
            50-54: 1%
            55-59: 3%
            60-64: 5%
            65-69: 7%

            Rare Pattern chance:
            65-69: 1%
            70+: 2%
         */
        private void GenerateNormalMobLoot(GameNPC mob, GameObject killer, LootList loot)
        {
            int mobLevel = mob.Level;
            
            if (mobLevel is >= 50 and <= 54 && Util.Chance(1))
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
            else if (mobLevel is >= 55 and <= 59 && Util.Chance(3))
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
            else if (mobLevel is >= 60 and <= 64 && Util.Chance(5))
            {
                AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
            }
            else if (mobLevel is >= 65 and <= 69)
            {
                if (Util.Chance(7))
                {
                    AddRandomPattern(loot, ePatternLootRarity.Common, killer.Realm);
                }

                if (Util.Chance(1))
                {
                    AddRandomPattern(loot, ePatternLootRarity.Rare, killer.Realm);
                }
            }
            else if (mobLevel >= 70)
            {
                if (Util.Chance(2))
                {
                    AddRandomPattern(loot, ePatternLootRarity.Rare, killer.Realm);
                }
            }
        }

        /*
         * 1% Exceptional Pattern chance from Legion, Grand Summoner and the Green Knight, Glacial Giant and Evern
         */
        private void GenerateSpecialNamedLoot(GameNPC mob, GameObject killer, LootList loot)
        {
            if (mob is Legion or GrandSummonerGovannon or OFGreenKnight or GlacierGiant or Evern)
            {
                if (Util.Chance(1))
                {
                    AddRandomPattern(loot, ePatternLootRarity.Exceptional, killer.Realm);
                }
            }

            if (mob is Legion or AlbGolestandt or MidGjalpinulva or HibCuuldurach)
            {
                if (Util.Chance(3)) loot.AddFixed(GetRandomPattern(ePatternLootRarity.Common, "glow", killer.Realm), 1);
            }

            if (mob is GrandSummonerGovannon or Evern or GlacierGiant or OFGreenKnight)
            {
                if (Util.Chance(2)) loot.AddFixed(GetRandomPattern(ePatternLootRarity.Common, "glow", killer.Realm), 1);
            }
        }
    }

    public enum ePatternLootRarity
    {
        Common,
        Rare,
        Exceptional,
        Legendary
    }
}
