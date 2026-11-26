using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>The BTUI Bestiary window's data (see BestiaryBook): species found, tome zones, per-zone progress.</summary>
    [APIRoute(APIMethod.GET, "/bestiary", "The character's bestiary: discovered species, zones unlocked by a Tome, per-zone progress")]
    public class GetBestiary : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
                return;

            object result;
            if (!Bestiary.CanDiscover(Player))
                result = new { success = false, error = "This character has no bestiary." };
            else
            {
                // The dates are a database read: keep it off the game loop.
                Dictionary<string, DateTime> dates = Bestiary.GetDiscoveryDates(Player.DBCharacter.ObjectId);
                result = await RunOnGameLoop(Player, player => new
                {
                    success = true,
                    data = BestiaryBook.Build(new BestiaryBook.Input
                    {
                        Discovered = Bestiary.GetDiscoveries(player.DBCharacter),
                        DiscoveredAt = dates,
                        TomeZones = ExplorationProgressService.GetUnlockedZoneTomeIds(player),
                        CurrentZoneId = player.CurrentZone?.ID,
                    }),
                });
            }

            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }

        private static async Task<object> RunOnGameLoop(BTPlayer player, Func<BTPlayer, object> work)
        {
            TaskCompletionSource<object> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, work, done) = state;
                try
                {
                    done.SetResult(work(player));
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            }, (player, work, done));
            return await done.Task;
        }
    }
}
