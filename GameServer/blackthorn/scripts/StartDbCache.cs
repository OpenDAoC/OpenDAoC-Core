using DOL.Events;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DOL.GS;
using log4net;
using System.Reflection;
using DOL.Database;
using DOL.GS.GameEvents;
using DOL.GS.Services;

namespace DOL.GS.Scripts
{
    //caches db items at serverload, so multiple scripts can use them
    public class StartDbCache
    {
         

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        //should prob remove this for live? might use a lot of memory
        public static List<DbItemTemplate> Items = null;
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            RedisManager.InitializeConnection();
            //log.Info("Loading db cache");
            if (Items == null)
            {
                Items = GameServer.Database.SelectAllObjects<DbItemTemplate>().ToList();
            }
            CraftRecipeGenerator.StartScript(Items);
            DumpCraftingData.StartScript(Items);
            UpdateItemPrices.StartScript(Items);
            ItemDatabaseSearch.Initialize(Items);
            GenStaticData.Initialize(Items);
            TestSalvaging.StartScript(Items);

            HashSet<string> recipeIds = new HashSet<string>();
            List<DbItemTemplate> materialisedRecipeItems = new List<DbItemTemplate>();
            foreach (var item in Items)
            {
                if (item.ClassType == typeof(CraftRecipe).FullName)
                {
                    recipeIds.Add(item.Id_nb);
                }
            }
            foreach (var item in Items)
            {
                if (recipeIds.Contains(item.Id_nb + "_recipe"))
                {
                    materialisedRecipeItems.Add(item);
                }
            }

            CraftRecipe.SetCache(materialisedRecipeItems);
            //BrokenItemsGen.StartScript(Items);
        }
    }
}
