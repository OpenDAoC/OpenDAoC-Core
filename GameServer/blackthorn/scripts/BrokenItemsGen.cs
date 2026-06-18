
using DOL.Database;
using System.Collections.Generic;
using static DOL.Database.DbArtifactBonus;
namespace DOL.GS.GameEvents
{
    public static class BrokenItemsGen
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void Start(HashSet<ItemDatabaseItem> allItems)
        {
            var existing = GameServer.Database.FindObjectByKey<DbItemTemplate>("broken_Blood_Spire_Cloak");
            if (existing != null)
            {
                log.Info($"BrokenItemsGen already ran");
                return;
            }
            log.Info($"BrokenItemsGen with {allItems.Count} items");
            foreach (var item in allItems)
            {
                if (item.MobsThatDrop.Count == 0) continue;

                item.Utility = ItemUtilityCalculator.GetTotalUtility(item);
                if (item.Utility < 60) continue;

                DbItemTemplate newItem = new DbItemTemplate(item)
                {
                    Id_nb = $"broken_{item.Id_nb}",
                    Model = item.Model,
                    Name = $"broken {item.Name}",
                    Realm = item.Realm,
                    AllowAdd = true,
                    Description = $"An unfinished but well-prepared item, created with the intention of refinement rather than immediate use. Its materials have been selected for quality, yet its final form remains unrealized. When delivered to an Artisan within a Keep, it can be carefully worked and transformed into {item.Name}, unlocking its true purpose.",

                };

                newItem.Bonus1Type = 0;
                newItem.Bonus2Type = 0;
                newItem.Bonus3Type = 0;
                newItem.Bonus4Type = 0;
                newItem.Bonus5Type = 0;
                newItem.Bonus6Type = 0;
                newItem.Bonus7Type = 0;
                newItem.Bonus8Type = 0;
                newItem.ProcSpellID = 0;
                newItem.ProcSpellID1 = 0;

                newItem.SpellID = 0;



                bool isRare = item.Utility >= 70;
                if (isRare)
                {
                    newItem.Object_Type = 86;
                } else
                {
                    newItem.Object_Type = 85;
                }

                log.Info($"BrokenItemsGen creating for {item.Name}");
                DbBrokenItemRecipe recipe = new DbBrokenItemRecipe()
                {
                    BrokenItemRecipeId = $"broken_{item.Id_nb}",
                    Input_id_nb = $"broken_{item.Id_nb}",
                    Output_id_nb = item.Id_nb,
                    CraftTime = isRare ? 4 : 1,
                    AllowAdd = true,
                    
                };
                GameServer.Database.AddObject(newItem);
                GameServer.Database.AddObject(recipe);


            }

        }
    }


}