using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using log4net;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{

    class MobSlayingGroup
    {
        public string bodyType
        {
            get; set;
        }
        public int minLevel
        {
            get;
            set;
        }
        public int maxLevel
        {
            get;
            set;
        }
        public int count
        {
            get;
            set;
        }
        public List<string> conColors
        {
            get;
            set;
        }
    }
    class MobSlayingItem
    {
        public string bodyType
        {
            get;set;
        }
        public int level
        {
            get;
            set;
        }
        public ConColor conColor
        {
            get;
            set;
        }
    }
    [APIRoute(APIMethod.POST, "/map/map-markers", "Request dynamic map positions", runOnGameLoop: true)]
    public class GetMapMarkers : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            GetMapMarkersDto dto = JsonConvert.DeserializeObject<GetMapMarkersDto>(body);
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }
            //THIS NEEDS CACHINGGGGGG

            int startRegion = player.CurrentRegionID;
            List<ushort>  validRegionIds = new List<ushort>() { 239, 240, 241 };
            switch (dto.type)
            {
                case "mobslaying":
                    {
                        List<MobSlayingItem> objs = new List<MobSlayingItem>();
                        foreach (GameNPC npc in NpcMgr.GetNPCs())
                        {
                            if (npc.Realm != eRealm.None) continue;
                            if (npc.LevelToUse < player.LevelToUse - 5) continue;
                            if (npc.LevelToUse > player.LevelToUse + 10) continue;
                            if (!validRegionIds.Contains(npc.CurrentRegionID)) continue;
                            if (npc.CurrentZone == null) continue;
                            if (!npc.CurrentZone.IsRvR || npc.CurrentRegionID == 238 || npc.CurrentRegionID == 249) continue;
                            ConColor color = (ConColor)GameObject.GetCharacterConLevel(player.LevelToUse, npc.LevelToUse);
                            if (color < ConColor.GREY) continue;
                            foreach (var bodytype in npc.BTBodyTypes)
                            {

                                objs.Add(new MobSlayingItem()
                                {
                                    level = npc.LevelToUse,
                                    bodyType = bodytype,
                                    conColor = color
                                });
                            }

                        }
                        List<MobSlayingGroup> groups = new List<MobSlayingGroup>();
                        foreach (var grp in objs.GroupBy(a => a.bodyType))
                        {
                            groups.Add(new MobSlayingGroup()
                            {
                                bodyType = grp.Key,
                                minLevel = grp.Min(a => a.level),
                                maxLevel = grp.Max(a => a.level),
                                count = grp.ToList().Count,
                                conColors = grp.ToList().Select(a => a.conColor).Distinct().OrderBy(a => a).Select(a => a.ToString()).ToList()
                                //conColors = grp.ToList().Select(a => a.conColor.ToString()).Distinct().ToList()
                            });
                        }

                        await c.Response.WriteAsJsonAsync(new
                        {
                            success = true,
                            groups = groups
                        });
                        return;
                        break;
                    }
                case "quest":
                    {
                        DQRewardQ quest = player.QuestList.Keys.FirstOrDefault(A => A is DQRewardQ dqr && dqr.ID == dto.questId) as DQRewardQ;
                        if (quest == null)
                        {
                            await c.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = "no quest found"
                            });
                            return;
                        }
                        if (quest is MobTypeQuest mobquest)
                        {
                            List<BTUIMapMarker> markers = new List<BTUIMapMarker>();
                            foreach (GameNPC npc in NpcMgr.GetNPCs())
                            {
                                if (!npc.BTBodyTypes.Contains(mobquest.MobType)) continue;
                                if (npc.Realm != eRealm.None) continue;
                                if (npc.LevelToUse < player.LevelToUse - 5) continue;
                                if (npc.LevelToUse > player.LevelToUse + 10) continue;
                                if (!validRegionIds.Contains(npc.CurrentRegionID)) continue;    
                                if (npc.CurrentZone == null) continue;
                                if (!npc.CurrentZone.IsRvR || npc.CurrentRegionID == 238 || npc.CurrentRegionID == 249) continue;


                                ConColor color = (ConColor)GameObject.GetCharacterConLevel(player.LevelToUse, npc.LevelToUse);
                                if (color < ConColor.GREY) continue;
                                markers.Add(new BTUIMapMarker()
                                {
                                    id = $"quest_step_goal_{mobquest?.CurrentGoal.ID}",
                                    name = $"{npc.Name}",
                                    type = EMapMarkerType.QuestStepGoal.GetStringValue(),
                                    x = npc.X - (npc.CurrentZone.XOffset),
                                    y = npc.Y - (npc.CurrentZone.YOffset),
                                    z = npc.Z,
                                    zoneId = npc.CurrentZone.ID,
                                    objectId = npc.InternalID,
                                    metadata = new
                                    {
                                        color = color.ToString()
                                    }
                                });
                            }
                            await c.Response.WriteAsJsonAsync(new
                            {
                                success = true,
                                markers = markers
                            });
                            return;
                        }
                        break;
                    }
                case "exploreareas":
                    {
                        var areas = new List<object>();

                        foreach (var npc in ExplorationAreaControllerNPC.Areas)
                        {
                            if (npc.CurrentRegionID != player.CurrentRegionID) continue;
                            if (npc.Brain is NPCAreaBrain br)
                            {
                                if (br.AggroRange < 300) continue;
                                var x = npc.X - (npc.CurrentZone.XOffset);
                                var y = npc.Y - (npc.CurrentZone.YOffset);
                                var z = npc.Z;
                                var zoneId = npc.CurrentZone.ID;
                                areas.Add(new
                                {
                                    name = npc.Name,
                                    x,
                                    y,
                                    z,
                                    zoneId
                                });
                            }
                        }
                        await c.Response.WriteAsJsonAsync(new
                        {
                            success = true,
                            areas
                        });
                        return;
                    }
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
    class GetMapMarkersDto
    {
        public string type
        {
            get;
            set;
        }
        public int questId
        {
            get;
            set;
        }
    }
}
