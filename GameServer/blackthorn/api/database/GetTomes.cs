using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/db/tomes", "Lists obtainable zone tomes and account unlock progress")]
    public class GetDatabaseTomes : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            await base.HandleRequest(c, completion);
            if (string.IsNullOrWhiteSpace(AccountName))
                return;

            using var reader = new StreamReader(c.Request.Body);
            TomeRequest request;
            try
            {
                request = JsonConvert.DeserializeObject<TomeRequest>(await reader.ReadToEndAsync());
            }
            catch (JsonException)
            {
                c.Response.StatusCode = StatusCodes.Status400BadRequest;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid tome request." });
                return;
            }
            // Progress always belongs to the authenticated account, even at character select.
            int realmValue = Player != null ? (int)Player.Realm : request?.realm ?? 0;
            if (realmValue < (int)eRealm._FirstPlayerRealm || realmValue > (int)eRealm._LastPlayerRealm)
            {
                c.Response.StatusCode = StatusCodes.Status400BadRequest;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Select a realm to view tomes." });
                return;
            }
            eRealm realm = (eRealm)realmValue;

            HashSet<ushort> unlocked = Player != null
                ? ExplorationProgressService.GetUnlockedZoneTomeIds(Player)
                : ExplorationProgressService.GetUnlockedZoneTomeIds(ExplorationStorageService.LoadForAccount(AccountName));
            var tomes = new List<object>();
            foreach (Zone zone in ZoneTomeCatalog.GetZones(realm))
            {
                tomes.Add(new
                {
                    id = zone.ID,
                    name = zone.Description,
                    unlocked = unlocked.Contains(zone.ID),
                    kind = zone.IsDungeon ? "Dungeon" : zone.IsRvR ? "Frontier" : "Overland"
                });
            }

            await c.Response.WriteAsJsonAsync(new { success = true, realm = (byte)realm, tomes });
        }

        private sealed class TomeRequest
        {
            public int realm { get; set; }
        }
    }
}
