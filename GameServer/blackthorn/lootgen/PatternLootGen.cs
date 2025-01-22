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
        private static readonly ILog log = LogManager.GetLogger(
            MethodBase.GetCurrentMethod().DeclaringType
        );
        public static List<DbItemTemplate> CommonPatterns = new List<DbItemTemplate>();
        public static List<DbItemTemplate> RarePatterns = new List<DbItemTemplate>();
        public static List<DbItemTemplate> ExceptionalPatterns = new List<DbItemTemplate>();
        public static List<DbItemTemplate> LegendaryPatterns = new List<DbItemTemplate>();

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            CommonPatterns = GameServer.Database
                .SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("BTPatterns"))
                .ToList().Where(A => A.Id_nb.ToLower().StartsWith("common_")).ToList();
            RarePatterns = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("BTPatterns"))
                .ToList().Where(A => A.Id_nb.ToLower().StartsWith("rare_")).ToList();
            ExceptionalPatterns = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("BTPatterns")) 
                .ToList().Where(A => A.Id_nb.ToLower().StartsWith("exceptional_")).ToList();
            LegendaryPatterns = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("BTPatterns")) 
                .ToList().Where(A => A.Id_nb.ToLower().StartsWith("legendary_")).ToList();
        }

        public static DbItemTemplate GetRandomCommonSkinPattern()
        {
            return CommonPatterns.Where(x=>x.Name.Contains("skin", StringComparison.CurrentCultureIgnoreCase)).ToList()[Util.Random(0, CommonPatterns.Count)];
        }
        
        public static DbItemTemplate GetRandomRareSkinPattern()
        {
            return RarePatterns.Where(x=>x.Name.Contains("skin", StringComparison.CurrentCultureIgnoreCase)).ToList()[Util.Random(0, RarePatterns.Count)];
        }
        
        public static DbItemTemplate GetRandomExceptionalSkinPattern()
        {
            return ExceptionalPatterns.Where(x=>x.Name.Contains("skin", StringComparison.CurrentCultureIgnoreCase)).ToList()[Util.Random(0, ExceptionalPatterns.Count)];
        }
        
        public static DbItemTemplate GetRandomLegendarySkinPattern()
        {
            return LegendaryPatterns.Where(x=>x.Name.Contains("skin", StringComparison.CurrentCultureIgnoreCase)).ToList()[Util.Random(0, LegendaryPatterns.Count)];
        }
        
        public static DbItemTemplate GetRandomCommonGlowPattern()
        {
            return CommonPatterns.Where(x=>x.Name.Contains("glow", StringComparison.CurrentCultureIgnoreCase)).ToList()[Util.Random(0, CommonPatterns.Count)];
        }

        /// <summary>
        /// Generate loot for given mob
        /// </summary>
        /// <param name="mob"></param>
        /// <param name="killer"></param>
        /// <returns></returns>
        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);
            
            try
            {
                if (!mob.Name.Any(char.IsUpper))
                    return loot;
                
                int mobLevel = mob.Level;

                if (mobLevel is >= 50 and <= 54)
                {
                    if ((!mob.CurrentZone.IsRvR && Util.Chance(2)) || (mob.CurrentZone.IsRvR && Util.Chance(10)))
                    {
                        var item = CommonPatterns[Util.Random(0, CommonPatterns.Count)];
                        loot.AddFixed(item, 1);
                    }
                }
                else if (mobLevel is >= 55 and <= 59)
                {
                    if ((!mob.CurrentZone.IsRvR && Util.Chance(5)) || (mob.CurrentZone.IsRvR && Util.Chance(20)))
                    {
                        var item = CommonPatterns[Util.Random(0, CommonPatterns.Count)];
                        loot.AddFixed(item, 1);
                    }
                }
                else if (mobLevel is >= 60 and <= 64)
                {
                    if ((!mob.CurrentZone.IsRvR && Util.Chance(10)) || (mob.CurrentZone.IsRvR && Util.Chance(30)))
                    {
                        var item = CommonPatterns[Util.Random(0, CommonPatterns.Count)];
                        loot.AddFixed(item, 1);
                    }
                }
                else if (mobLevel is >= 65 and <= 69)
                {
                    if ((!mob.CurrentZone.IsRvR && Util.Chance(15)) || (mob.CurrentZone.IsRvR && Util.Chance(40)))
                    {
                        var item = CommonPatterns[Util.Random(0, CommonPatterns.Count)];
                        loot.AddFixed(item, 1);
                    }
                }
                else if (mobLevel >= 70)
                {
                    if (mob.CurrentZone.IsRvR)
                    {
                        var item2 = RarePatterns[Util.Random(0, RarePatterns.Count)];
                        loot.AddFixed(item2, 1);
                
                        if (Util.Chance(35))
                        {
                            var item3 = RarePatterns[Util.Random(0, RarePatterns.Count)];
                            loot.AddFixed(item3, 1);
                        }
                        if (Util.Chance(10))
                        {
                            var item4 = RarePatterns[Util.Random(0, RarePatterns.Count)];
                            loot.AddFixed(item4, 1);
                        }

                        if (Util.Chance(2))
                        {
                            var glow = CommonPatterns.Where(x => x.Name.Contains("glow", StringComparison.CurrentCultureIgnoreCase)).ToList();
                            loot.AddFixed(glow[Util.Random(0, glow.Count)], 1);    
                        }    
                    }
                    else
                    {
                        if (Util.Chance(25))
                        {
                            var item = CommonPatterns[Util.Random(0, CommonPatterns.Count)];
                            loot.AddFixed(item, 1);    
                        }

                        if (Util.Chance(5))
                        {
                            var item2 = RarePatterns[Util.Random(0, RarePatterns.Count)];
                            loot.AddFixed(item2, 1);
                        }
                    }
                }
            } catch (Exception e)
            {
                log.Error("Error generating pattern loot", e);
            }

            return loot;
        }
    }
}