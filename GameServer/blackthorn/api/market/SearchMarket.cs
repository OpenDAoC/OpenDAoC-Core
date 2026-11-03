using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/searchmarket", "Search the market")]
    public class SearchMarket : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSourc)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            // As well as a bound model
            MarketSearchDto request = JsonConvert.DeserializeObject<MarketSearchDto>(body);
            string searchTerm = request.searchTerm;
            string searchTypeStr = request.searchType;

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
                    error = "no player"
                });
                return;
            }

            if (!CharacterModeRules.CanUseSharedEconomy(player, true))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    items = new List<AppInventoryItem>(),
                    error = "Race to 50 characters cannot use the market"
                });
                return;
            }

            log.Info($"API search Attempt");
            try
            {
                var dbItems = BlackthornMarketSearch.SearchMarket(player, request);
                var items = dbItems.Select(A => new AppInventoryItem(A)).ToList();

                if (player != null)
                {
                    player.TempProperties.SetProperty("MARKET_SEARCH_RESULTS", dbItems);
                }
                
                log.Info($"Got {items.Count} items for market");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    items
                });
            }
            catch (Exception ex)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    items = new List<AppInventoryItem>()
                });
            }
        }
    }
}
