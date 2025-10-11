using System;
using System.Collections.Generic;
using System.Linq;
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

        /*
         * Dragon:
            Common Pattern chance: 15%
            Rare Pattern chance: 5%
            Exceptional Pattern chance: 1%
        One roll per player who participated in the kill. Odds are summed for a total chance of 21% for any pattern
         */
        private void GenerateDragonLoot(GameNPC mob, GameObject killer, LootList loot)
        {
            var xpGainers = mob.XPGainers;
            if (xpGainers == null || xpGainers.Count == 0)
                return;
            
            //only players get a roll
            var players = xpGainers.Keys.OfType<GamePlayer>().ToList();
            if (players.Count == 0)
                return;
            
            foreach (var player in players)
            {
                int roll = Util.Random(1, 100);

                if (roll == 1) 
                {
                    var realmPatterns = ExceptionalPatterns.Where(x => x.Realm == 0 || x.Realm == (int)player.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
                else if (roll >= 2 && roll <= 6) 
                {
                    var realmPatterns = RarePatterns.Where(x => x.Realm == 0 || x.Realm == (int)player.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
                else if (roll >= 7 && roll <= 21) 
                {
                    var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)player.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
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
                var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
            }
            else if (mobLevel is >= 55 and <= 59 && Util.Chance(3))
            {
                var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
            }
            else if (mobLevel is >= 60 and <= 64 && Util.Chance(5))
            {
                var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
            }
            else if (mobLevel is >= 65 and <= 69)
            {
                if (Util.Chance(7))
                {
                    var realmPatterns = CommonPatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }

                if (Util.Chance(1))
                {
                    var realmPatterns = RarePatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
            }
            else if (mobLevel >= 70)
            {
                if (Util.Chance(2))
                {
                    var realmPatterns = RarePatterns.Where(x => x.Realm == 0 || x.Realm == (int)killer.Realm).ToList();
                    if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                }
            }
        }

        /*
         * 1% Exceptional Pattern chance from Legion, Grand Summoner and the Green Knight, Glacial Giant and Evern
         * One roll per player who participated in the kill
         */
        private void GenerateSpecialNamedLoot(GameNPC mob, GameObject killer, LootList loot)
        {
            if (mob is Legion or GrandSummonerGovannon or OFGreenKnight or GlacierGiant or Evern)
            {
                var xpGainers = mob.XPGainers;
                if (xpGainers == null || xpGainers.Count == 0)
                    return;

                // Only players get a roll
                var players = xpGainers.Keys.OfType<GamePlayer>().ToList();
                if (players.Count == 0)
                    return;

                foreach (var player in players)
                {
                    if (Util.Chance(1))
                    {
                        var realmPatterns = ExceptionalPatterns.Where(x => x.Realm == 0 || x.Realm == (int)player.Realm).ToList();
                        if (realmPatterns.Count > 0) loot.AddFixed(realmPatterns[Util.Random(0, realmPatterns.Count-1)], 1);
                    }
                }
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