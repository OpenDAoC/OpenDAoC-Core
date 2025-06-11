using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Blackthorn.GS;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/player/influence", "Get player's entity influence values", runOnGameLoop: true)]
    public class GetEntityInfluence : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public class EntityInfluenceDto
        {
            public string EntityName { get; set; }
            public int Value { get; set; }
            public string Tier { get; set; }
            public int TierValue { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "No authentication token provided"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Player not found"
                });
                return;
            }

            // Get the player's entity influences
            var entityInfluences = player.EntityInfluences;
            
            // Map to DTO for API response
            var influenceDtos = entityInfluences.Select(influence => 
            {
                var tier = TownInfluenceInteractions.GetPlayerReputationTier(player, influence.EntityName);
                return new EntityInfluenceDto
                {
                    EntityName = influence.EntityName,
                    Value = influence.Value,
                    Tier = tier.ToString(),
                    TierValue = (int)tier
                };
            }).ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                influences = influenceDtos
            });
        }
    }
}
