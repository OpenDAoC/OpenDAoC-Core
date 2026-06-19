using Blackthorn.GS;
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
    [APIRoute(APIMethod.POST, "/player/loot-recommendations", "Get loot recommendations in zone")]
    public class GetLootRecommendationsInZone : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
 
        
        public GetLootRecommendationsInZone()
        { 
        }
        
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

            string cacheKey = $"lootrecs2_{player.InternalID}_{player.Level}_{player.CurrentZone?.ID}";
            GetEchoMobsInZoneDto dto = JsonConvert.DeserializeObject<GetEchoMobsInZoneDto>(body);
            var response = BTCache.Get<GetLootRecommendationsResponse>(cacheKey);
            if (response != null)
            {
                await c.Response.WriteAsJsonAsync(response);
                return;
            } 

            TaskCompletionSource<GetLootRecommendationsResponse> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, cacheKey, completionSource) = state;

                try
                {
                    var upgrades = RoamingScoutNPC.AnalyzePlayerEquipmentInternal(player);
                    var items = new List<GetLootRecommendationsResponseItem>();
                    foreach (var upgrade in upgrades)
                    {
                        if (upgrade.Item != null && upgrade.Monster?.CurrentZone != null)
                        {
                            items.Add(new GetLootRecommendationsResponseItem()
                            {
                                item = new AppInventoryItem(upgrade.Item),
                                mobName = upgrade.Monster.Name,
                                x = upgrade.Monster.X - upgrade.Monster.CurrentZone.XOffset,
                                y = upgrade.Monster.Y - upgrade.Monster.CurrentZone.YOffset
                            });
                        }
                    }
                    GetLootRecommendationsResponse response = new GetLootRecommendationsResponse()
                    {
                        items = items
                    };
                    BTCache.Set(cacheKey, () => response, 600);

                    completionSource.SetResult(response);
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (player, cacheKey, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();

        }
    } 
    class GetLootRecommendationsResponse
    {
        public List<GetLootRecommendationsResponseItem> items
        {
            get;
            set;
        }
    }
    class GetLootRecommendationsResponseItem
    {
        public string mobName
        {
            get;
            set;
        }
        public  AppInventoryItem item
        {
            get;
            set;
        }
        public List<(int x, int y)> coords = new List<(int x, int y)>(); 
        public int x
        {
            get;
            set;
        }
        public int y
        {
            get;
            set;
        }
    }
}
