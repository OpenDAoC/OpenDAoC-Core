using DOL.Database;
using DOL.GS;
using Google.Api;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS.Tasks
{
    public class TaskCurrentTypeProgressItem
    {
        [JsonProperty("type")]
        public string Type { get; set; }
        [JsonProperty("category")]
        public EBlackthornDailyTaskCategory Category { get; set; }
        [JsonProperty("current")]
        public int Current { get; set; }
        [JsonProperty("max")]
        public int Max { get; set; }
        [JsonProperty("tier")]
        public int Tier { get; set; }
    }
    public enum EBlackthornDailyTaskCategory
    {
        guards = 1,
        mobtype = 2,
        playerkills = 3,
        nameds = 4,
        dungeon = 5,
        group = 6,
        tutorial = 7,
        rvrzone = 8,
    }
    public class TaskProgressManager 
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static TaskCurrentTypeProgressItem GetTaskCurrentTypeProgressItem(GamePlayer player, string type)
        {
            if (player?.MobTypeTaskProgressItems == null || string.IsNullOrWhiteSpace(type))
            {
                return null;
            }

            lock (player.MobTypeTaskProgressSyncRoot)
            {
                foreach (var item in player.MobTypeTaskProgressItems)
                {
                    if (item != null && item.Type == type)
                    {
                        return item;
                    }
                }
            }
            return null;
        } 

    }
}
