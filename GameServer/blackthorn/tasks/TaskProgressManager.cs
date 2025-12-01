using DOL.Database;
using DOL.GS;
using Google.Api;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Blackthorn.GS.Tasks
{
    public class TaskProgressItem
    {
        [JsonProperty("type")]
        public string Type { get; set; }
        [JsonProperty("current")]
        public int Current { get; set; }
        [JsonProperty("max")]
        public int Max { get; set; }
        [JsonProperty("tier")]
        public int Tier { get; set; }
    }

    public class TaskProgressManager 
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static List<TaskProgressItem> GetProgress(GamePlayer player, string taskName)
        {
            return player.MobTypeTaskProgressItems;
        } 

    }
}
