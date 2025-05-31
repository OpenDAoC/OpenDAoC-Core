using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS.API
{
    public class EntityInfluence
    {
        public class EntityInfluenceDto
        {
            public string EntityName { get; set; }
            public int Value { get; set; }
        }

        public static async Task Handle(HttpContext c)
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
            var influenceDtos = entityInfluences.Select(influence => new EntityInfluenceDto
            {
                EntityName = influence.EntityName,
                Value = influence.Value,
            }).ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                influences = influenceDtos
            });
        }
    }
}
