using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>The BTUI Bestiary window's data (see BestiaryBook): species found, tome zones, per-zone progress.</summary>
    /// <remarks>
    /// Built on the request thread, not the game loop: everything it reads is safe there (the account's bit set
    /// is replaced, never edited, the explore list is locked, ZoneBestiary is an immutable snapshot), and hundreds
    /// of players opening it at once must not stall the loop.
    /// </remarks>
    [APIRoute(APIMethod.GET, "/bestiary", "The character's bestiary: discovered species, zones unlocked by a Tome, per-zone progress")]
    public class GetBestiary : InGameRouteHandler
    {
        /// <summary>
        /// Books built and written at once. A crowd opening it together queues here instead of building and
        /// serialising every book in parallel, which takes the game loop's CPU and floods the collector.
        /// </summary>
        private static readonly SemaphoreSlim Building = new(Math.Max(2, Environment.ProcessorCount / 4));

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
                return;

            await Building.WaitAsync();
            try
            {
                await Respond(c, Player);
            }
            finally
            {
                Building.Release();
            }
            taskCompletionSource.SetResult();
        }

        private static async Task Respond(HttpContext c, BTPlayer player)
        {
            object result;
            if (!Bestiary.CanDiscover(player))
                result = new { success = false, error = "This character has no bestiary." };
            else
            {
                Dictionary<string, DateTime> dates = Bestiary.GetDiscoveryDates(player.DBCharacter.AccountName);
                result = new
                {
                    success = true,
                    data = BestiaryBook.Build(new BestiaryBook.Input
                    {
                        Discovered = Bestiary.GetDiscoveries(player),
                        DiscoveredAt = dates,
                        TomeZones = ExplorationProgressService.GetUnlockedZoneTomeIds(player),
                        CurrentZoneId = player.CurrentZone?.ID,
                    }),
                };
            }

            await c.Response.WriteAsJsonAsync(result);
        }
    }

    /// <summary>Where one species lives, for the Bestiary window's habitat preview: only once it was dug up.</summary>
    [APIRoute(APIMethod.GET, "/bestiary/habitats", "Where a species the account dug up lives, zone by zone (?name=)")]
    public class GetBestiaryHabitats : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
                return;

            string name = c.Request.Query["name"].ToString();
            List<BestiaryBook.HabitatsDto> habitats = BestiaryBook.Habitats(name, Bestiary.HasDiscovered(Player, name));
            object result = habitats == null
                ? new { success = false, error = "Dig one up to see where it lives." }
                : new { success = true, data = habitats };

            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }
    }
}
