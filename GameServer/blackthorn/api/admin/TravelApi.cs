using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Bots;
using DOL.GS.Commands;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

/// <summary>
/// The quickest way between two places, as /travel plans it, with every teleport unlocked:
/// walking, teleporters, horse routes and dungeon doors. Each end is an NPC name (found as /travel
/// finds it) or a region and x, y. The same planner prices quest journeys for auto quest rewards.
///
///   GET /admin/travel?from=Mag Mell&amp;to=Tric
///   GET /admin/travel?fromRegion=200&amp;fromX=345000&amp;fromY=490000&amp;to=Olane&amp;realm=hib
/// </summary>
[APIRoute(APIMethod.GET, "/admin/travel", "Plan the quickest route between two places (NPCs or coordinates) with every teleport unlocked")]
public sealed class GetTravelRoute : AdminRouteHandler
{
    private sealed record End(WorldPoint Point, string Name, string Zone, eRealm Realm, bool Guessed);

    public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        await base.HandleRequest(c, taskCompletionSource);
        if (c.Response.StatusCode != StatusCodes.Status200OK) return;

        IQueryCollection query = c.Request.Query;
        if (!TryParseRealm(query["realm"].ToString(), out eRealm realm))
        {
            await Fail(c, 400, "realm must be 1-3 or alb, mid, hib.");
            return;
        }

        var completion = new TaskCompletionSource<(int Status, object Body)>(TaskCreationOptions.RunContinuationsAsynchronously);
        // NPC lookups and the travel network read the world: run on the game loop.
        GameLoopService.Instance.Post(_ =>
        {
            try { completion.SetResult(Plan(query, realm)); }
            catch (Exception exception) { completion.SetException(exception); }
        }, 0);
        (int status, object body) = await completion.Task;
        c.Response.StatusCode = status;
        await c.Response.WriteAsJsonAsync(body);
    }

    private static (int, object) Plan(IQueryCollection query, eRealm realm)
    {
        if (!TryReadEnd(query, "from", realm, null, out End from, out string error)) return (400, new { success = false, error });
        if (!TryReadEnd(query, "to", realm == eRealm.None ? from.Realm : realm, from.Point, out End to, out error)) return (400, new { success = false, error });
        if (realm == eRealm.None) realm = from.Realm != eRealm.None ? from.Realm : to.Realm;

        List<TravelLink> links = realm != eRealm.None
            ? BotTravelOptions.ForRealm(realm)
            : new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia }.SelectMany(BotTravelOptions.ForRealm).ToList();
        List<TravelLeg> legs = BotTravelNetwork.Plan(from.Point, to.Point, links);
        List<TravelStep> steps = legs == null ? null : BotTravelNetwork.Steps(legs, from.Point);
        float straight = from.Point.DistanceTo(to.Point);
        bool sameRegion = !float.IsPositiveInfinity(straight);

        return (200, new
        {
            success = true,
            realm = realm == eRealm.None ? "any" : realm.ToString(),
            allTeleportsUnlocked = true,
            from = Describe(from),
            to = Describe(to),
            // Straight line between the ends, only within one region.
            straightLineDistance = sameRegion ? Math.Round(straight) : (double?) null,
            route = steps == null ? null : new
            {
                // Units walked (straight line per walk), and the whole journey's time.
                walkDistance = Math.Round(steps.Sum(step => step.Distance)),
                seconds = Math.Round(steps.Sum(step => step.Seconds)),
                minutes = Math.Round(steps.Sum(step => step.Seconds) / 60, 1),
                steps = steps.Select(step => new
                {
                    kind = step.Kind.ToString(),
                    from = Point(step.From),
                    to = Point(step.To),
                    option = step.Option,
                    distance = Math.Round(step.Distance),
                    seconds = Math.Round(step.Seconds),
                }),
            },
            // Walking the whole way, when both ends are in one region.
            walkOnly = sameRegion
                ? new { distance = Math.Round(straight), seconds = Math.Round(BotTravelNetwork.WalkCost(from.Point, to.Point) / BotTravelNetwork.WalkSpeed) }
                : null,
            error = steps == null ? "No way there: no walk, teleporter, horse route or dungeon door leads to that region." : null,
        });
    }

    private static bool TryReadEnd(IQueryCollection query, string prefix, eRealm realm, WorldPoint? near, out End end, out string error)
    {
        end = null;
        error = null;
        string name = query[prefix].ToString().Trim();
        string region = query[prefix + "Region"].ToString(), x = query[prefix + "X"].ToString(), y = query[prefix + "Y"].ToString();
        if (!string.IsNullOrEmpty(region) || !string.IsNullOrEmpty(x) || !string.IsNullOrEmpty(y))
        {
            if (!ushort.TryParse(region, out ushort regionId) || !int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out int px)
                || !int.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out int py))
            {
                error = $"{prefix}Region, {prefix}X and {prefix}Y must all be whole numbers.";
                return false;
            }
            Region where = WorldMgr.GetRegion(regionId);
            if (where == null)
            {
                error = $"No region {regionId}.";
                return false;
            }
            end = new End(new WorldPoint(regionId, new Vector3(px, py, 0)), null, where.GetZone(px, py)?.Description ?? where.Description, eRealm.None, false);
            return true;
        }

        if (string.IsNullOrEmpty(name))
        {
            error = $"Give {prefix} (an NPC name) or {prefix}Region, {prefix}X and {prefix}Y.";
            return false;
        }
        GameNPC npc = TravelCommandHandler.FindNpc(name, realm, near, out bool guessed);
        if (npc == null)
        {
            error = $"No NPC called \"{name}\" in the world.";
            return false;
        }
        end = new End(new WorldPoint(npc.CurrentRegionID, new Vector3(npc.X, npc.Y, npc.Z), npc.Name),
            npc.Name, npc.CurrentZone?.Description ?? npc.CurrentRegion?.Description, npc.Realm, guessed);
        return true;
    }

    private static object Describe(End end) => new
    {
        name = end.Name,
        closestMatch = end.Guessed,
        realm = end.Realm == eRealm.None ? null : end.Realm.ToString(),
        region = end.Point.Region,
        zone = end.Zone,
        x = (int) end.Point.Position.X,
        y = (int) end.Point.Position.Y,
    };

    private static object Point(WorldPoint point) => new
    {
        name = point.Name,
        region = point.Region,
        x = (int) point.Position.X,
        y = (int) point.Position.Y,
    };

    internal static bool TryParseRealm(string text, out eRealm realm)
    {
        realm = eRealm.None;
        if (string.IsNullOrWhiteSpace(text)) return true;
        switch (text.Trim().ToLowerInvariant())
        {
            case "1": case "alb": case "albion": realm = eRealm.Albion; return true;
            case "2": case "mid": case "midgard": realm = eRealm.Midgard; return true;
            case "3": case "hib": case "hibernia": realm = eRealm.Hibernia; return true;
            default: return false;
        }
    }

    private static async Task Fail(HttpContext c, int status, string error)
    {
        c.Response.StatusCode = status;
        await c.Response.WriteAsJsonAsync(new { success = false, error });
    }
}
