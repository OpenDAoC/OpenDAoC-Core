using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Google.Cloud.Logging.V2;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/player/echo-mobs-in-zone", "Get echo mobs in zone")]
    public class GetEchoMobsInZone : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
 
        
        public GetEchoMobsInZone()
        { 
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            Console.WriteLine($"GetEchos 0");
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

            Console.WriteLine($"GetEchos 1");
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


            GetEchoMobsInZoneDto dto = JsonConvert.DeserializeObject<GetEchoMobsInZoneDto>(body);
            var response = BTCache.Get<GetEchoMobsInZoneResponse>($"get_echo_mobs_{dto.zoneId}");
            if (response != null)
            {
                await c.Response.WriteAsJsonAsync(response);
                return;
            }

            TaskCompletionSource<GetEchoMobsInZoneResponse> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (zoneId, player, completionSource) = state;

                try
                {
                    var rareMobsList = MobDeathTrackingService.GetRareMobsInZone(zoneId);
                    Dictionary<string, List<(int x, int y)>> dict = new Dictionary<string, List<(int x, int y)>>();
                    foreach (GameNPC npc in player.GetNPCsInRadius(60000))
                    {
                        if (npc.CurrentZone == null) continue;
                        if (npc.CurrentZone?.ID != zoneId) continue;
                        if (!rareMobsList.Contains(npc.Name)) continue;
                        if (!dict.ContainsKey(npc.Name)) dict.Add(npc.Name, new List<(int x, int y)>());

                        //dict[npc.Name].Add((npc.X - npc.CurrentZone.XOffset, npc.Y - npc.CurrentZone.YOffset));
                        dict[npc.Name].Add((0, 0));
                    }
                    List<GetEchoMobsInZoneResponseItem> items = new List<GetEchoMobsInZoneResponseItem>();
                    foreach (var kvp in dict)
                    {
                        items.Add(new GetEchoMobsInZoneResponseItem()
                        {
                            mobName = kvp.Key,
                            coords = kvp.Value,
                        });
                    }
                    GetEchoMobsInZoneResponse response = new GetEchoMobsInZoneResponse()
                    {
                        items = items
                    };
                    BTCache.Set($"get_echo_mobs_{zoneId}", () => response, 600);

                    completionSource.SetResult(response);
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (dto.zoneId, player, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();

        }
    }
    public class GetEchoMobsInZoneDto
    {
        public ushort zoneId
        {
            get;
            set;
        }

    }
    class GetEchoMobsInZoneResponse
    {
        public List<GetEchoMobsInZoneResponseItem> items
        {
            get;
            set;
        }
    }
    class GetEchoMobsInZoneResponseItem
    {
        public string mobName
        {
            get;
            set;
        }
        public List<(int x, int y)> coords = new List<(int x, int y)>(); 
    }
}
