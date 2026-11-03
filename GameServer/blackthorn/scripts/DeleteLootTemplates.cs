
using DOL.Database;
using System.Collections.Generic;
using static DOL.Database.DbArtifactBonus;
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
            return;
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

            //
            /*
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
                    //    log.Info($"{item.Item.Id_nb} has no mobs that drop it ({lootListId})!");
                    }

                }

            }*/

            List<string> lootListIdsWithNPCs = new()
            {
                "Beliathan",
                "loken_108"
            };

            foreach (GameNPC npc in NpcMgr.GetNPCs())
            {
                if (npc == null) continue;
                string tol = npc.LootListID.ToLower();
                if (!lootListIdsWithNPCs.Contains(tol))
                {
                    lootListIdsWithNPCs.Add(tol);
                } 
            }

            GameServer.Database.ExecuteNonQuery("update itemtemplate set DropsInGame = true where Object_Type != 9999");

            foreach (var item in LootGeneratorTemplateSets.GetAllItems())
            {
          //      if (item.Name.Contains("Astral") == false) continue;
              //  if (item.Id_nb != "BT_Astral_Amulet505") continue;
                //  var sets = LootGeneratorTemplateSets.GetSetFor
                var lootListIds = LootGeneratorTemplateSets.GetLootListIDsForItem(item.Id_nb.ToLower());
                bool doesDropFromMonsters = false;
                foreach (var listId in lootListIds)
                {
                   // var npcs = GetNPCsWithLootListID(listId);
                    if (lootListIdsWithNPCs.Contains(listId))
                    {
                        doesDropFromMonsters = true;
                    }
                }
                if (doesDropFromMonsters == false)
                {
                    log.Info($"[v2] {item.Id_nb} has no mobs that drop it! lootListIds: {lootListIds.Count}");
                  //  item.DropsInGame = false;
                    GameServer.Database.ExecuteNonQuery($"update itemtemplate set DropsInGame = false where Id_nb = '{GameServer.Database.Escape(item.Id_nb)}'");
                  //  GameServer.Database.SaveObject(item);

                }
            }
            log.Info($"DONEEEEE");
            log.Info($"DONEEEEE");
            log.Info($"DONEEEEE");
            log.Info($"DONEEEEE");
            log.Info($"DONEEEEE");

        }
    }


}