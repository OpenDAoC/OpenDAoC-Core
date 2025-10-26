
using DOL.Database;
using System.Collections.Generic;
namespace DOL.GS.GameEvents
{
    public static class DeleteLootTemplates
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void Start() 
        {
            /*
            int total = NpcMgr.GetNPCs().Count;
            List<string> doneIDs = new List<string>();
            List<string> doneItemIds = new List<string>();
            int done = 0;
            foreach (var npc in NpcMgr.GetNPCs())
            {
                done += 1;
                if (doneIDs.Contains(npc.LootListID)) continue;


                log.Info($"DeleteLootTemplates - finished {done}/{total}");
                doneIDs.Add(npc.LootListID);

                var loot = LootGeneratorTemplateSets.GetLootTemplatesForName(npc.LootListID);
                foreach (var lootTemplate in loot.Values)
                { 
                    DbItemTemplate drop = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                    if (drop == null) continue;

                    if (drop.Utility < 30) continue;
                    doneItemIds.Add(drop.Id_nb);

                }
            }*/

            int total = LootGeneratorTemplateSets.GetAllItems().Count;
            List<string> doneItemIds = new List<string>();

           
            List<GameNPC> GetNPCsWithLootListID(string id)
            {
                List<GameNPC> npcs = new List<GameNPC>();
                foreach (GameNPC npc in NpcMgr.GetNPCs())
                {
                    if (npc.LootListID.ToLower() == id) npcs.Add(npc);
                }
                return npcs;
            }
            foreach (var set in LootGeneratorTemplateSets.GetAllSets())
            {
                string lootListId = set.Key.ToLower();
                foreach (var item in set.Value.Items)
                {
                    if (item.Item.Utility < 30) continue;
                    if (doneItemIds.Contains(item.Item.Id_nb)) continue;

                    var npcs = GetNPCsWithLootListID(lootListId);
                    if (npcs.Count == 0)
                    {
                        log.Info($"{item.Item.Id_nb} has no mobs that drop it!");
                    }

                }

            }
          
        }
    }


}