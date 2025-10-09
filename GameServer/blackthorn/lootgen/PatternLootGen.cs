using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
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

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            FillPatternCache();
        }

        public static DbItemTemplate GetRandomPattern(ePatternLootRarity rarity, string keyword, eRealm realm)
        {
            List<DbItemTemplate> patterns = rarity switch
            {
                ePatternLootRarity.Common => CommonPatterns,
                ePatternLootRarity.Rare => RarePatterns,
                ePatternLootRarity.Exceptional => ExceptionalPatterns,
                ePatternLootRarity.Legendary => LegendaryPatterns,
                _ => throw new NotImplementedException("Get random pattern for unknown pattern rarity: " + rarity + " and keyword: " + keyword)
            };

            if (patterns == null || patterns.Count == 0)
                FillPatternCache();

            var filteredPatterns = patterns?.Where(x => x.Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase) && (x.Realm == 0 || x.Realm == (int)realm)).ToList();
            if (filteredPatterns?.Count == 0)
                return null;

            return filteredPatterns?[Util.Random(0, filteredPatterns.Count-1)];
        }

        private static void FillPatternCache()
        {
            var patterns = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("BTPatterns")).ToList();
            CommonPatterns = patterns.Where(A => A.Id_nb.ToLower().StartsWith("common_")).ToList();
            RarePatterns = patterns.Where(A => A.Id_nb.ToLower().StartsWith("rare_")).ToList();
            ExceptionalPatterns = patterns.Where(A => A.Id_nb.ToLower().StartsWith("exceptional_")).ToList();
            LegendaryPatterns = patterns.Where(A => A.Id_nb.ToLower().StartsWith("legendary_")).ToList();
        }

        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);

            try
            {
                if (mob is not FrontierNamedMob) return loot;

                int mobLevel = mob.Level;
                bool isRvR = mob.CurrentZone.IsRvR;

                if (mobLevel is >= 50 and <= 54 && Util.Chance(isRvR ? 10 : 2))
                {
                    var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
                else if (mobLevel is >= 55 and <= 59 && Util.Chance(isRvR ? 20 : 5))
                {
                    var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
                else if (mobLevel is >= 60 and <= 64 && Util.Chance(isRvR ? 30 : 10))
                {
                    var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
                else if (mobLevel is >= 65 and <= 69 && Util.Chance(isRvR ? 40 : 15))
                {
                    var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
                else if (mobLevel >= 70)
                {
                    if (isRvR)
                    {
                        var realmRarePatterns = RarePatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                        if (realmRarePatterns.Count > 0)
                        {
                            loot.AddFixed(realmRarePatterns[Util.Random(0, realmRarePatterns.Count-1)], 1);
                            if (Util.Chance(35)) loot.AddFixed(realmRarePatterns[Util.Random(0, realmRarePatterns.Count-1)], 1);
                            if (Util.Chance(10)) loot.AddFixed(realmRarePatterns[Util.Random(0, realmRarePatterns.Count-1)], 1);
                        }
                        if (Util.Chance(2)) loot.AddFixed(GetRandomPattern(ePatternLootRarity.Common, "glow", killer.Realm), 1);
                    }
                    else
                    {
                        var realmCommonPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                        var realmRarePatterns = RarePatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                        if (Util.Chance(25) && realmCommonPatterns.Count > 0) loot.AddFixed(realmCommonPatterns[Util.Random(0, realmCommonPatterns.Count-1)], 1);
                        if (Util.Chance(5) && realmRarePatterns.Count > 0) loot.AddFixed(realmRarePatterns[Util.Random(0, realmRarePatterns.Count-1)], 1);
                    }
                }
            }
            catch (Exception e)
            {
                log.Error("Error generating pattern loot", e);
            }

            return loot;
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