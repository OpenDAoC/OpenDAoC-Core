using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    internal static class VoronoiComputer
    {
        internal readonly record struct Pt(double X, double Y);

        /// <summary>
        /// Computes the Voronoi cell for site[index], clipped to the zone bounding box
        /// [0, boundsW] x [0, boundsH], then further clipped to a circle of radius aggroRange.
        /// Uses Sutherland–Hodgman half-plane clipping.
        /// </summary>
        public static List<Pt> ComputeCell(int index, IReadOnlyList<Pt> sites, double aggroRange, double boundsW, double boundsH)
        {
            // Start with the bounding box as the initial polygon (CCW in screen  coords)
            var cell = new List<Pt>
            {
                new(0, 0), new(boundsW, 0), new(boundsW, boundsH), new(0, boundsH)
            };

            var si = sites[index];

            // Clip against each perpendicular bisector (keep the half closer to si)
            for (int j = 0; j < sites.Count; j++)
            {
                if (j == index) continue;
                cell = ClipByBisector(cell, si, sites[j]);
                if (cell.Count < 3) return cell;
            }

            // Clip to circle of radius aggroRange centred on si
            if (aggroRange > 5)
                cell = ClipByCircle(cell, si, aggroRange);

            return cell;
        }

        private static List<Pt> ClipByBisector(List<Pt> poly, Pt si, Pt sj)
        {
            // Perpendicular bisector midpoint and outward normal (pointing from si toward sj)
            double mx = (si.X + sj.X) * 0.5;
            double my = (si.Y + sj.Y) * 0.5;
            double nx = sj.X - si.X;
            double ny = sj.Y - si.Y;
            // Keep the side closer to si: dist(p) = n·(p - mid) <= 0
            return SutherlandHodgman(poly, p => nx * (p.X - mx) + ny * (p.Y - my));
        }

        private static List<Pt> ClipByCircle(List<Pt> poly, Pt center, double radius, int segments = 32)
        {
            // Approximate the circle as an N-gon and clip against each of its edges
            for (int i = 0; i < segments; i++)
            {
                double a0 = 2 * Math.PI * i / segments;
                double a1 = 2 * Math.PI * (i + 1) / segments;
                var pa = new Pt(center.X + radius * Math.Cos(a0), center.Y + radius * Math.Sin(a0));
                var pb = new Pt(center.X + radius * Math.Cos(a1), center.Y + radius * Math.Sin(a1));

                double ex = pb.X - pa.X, ey = pb.Y - pa.Y;
                // Determine which side the center is on for this edge
                double dCenter = ex * (center.Y - pa.Y) - ey * (center.X - pa.X);

                // SutherlandHodgman keeps points where dist <= 0;
                // negate so that "same side as center" gives a negative value
                poly = SutherlandHodgman(poly, p =>
                {
                    double d = ex * (p.Y - pa.Y) - ey * (p.X - pa.X);
                    return dCenter >= 0 ? -d : d;
                });

                if (poly.Count < 3) return poly;
            }
            return poly;
        }

        private static List<Pt> SutherlandHodgman(List<Pt> poly, Func<Pt, double> dist)
        {
            var output = new List<Pt>(poly.Count + 1);
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % n];
                double da = dist(a), db = dist(b);
                bool aIn = da <= 0, bIn = db <= 0;
                if (aIn) output.Add(a);
                if (aIn != bIn)
                {
                    double t = da / (da - db);
                    output.Add(new Pt(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y)));
                }
            }
            return output;
        }
    }


//TODO, THIS THING NEEDS TO GENERATE POLYGONS ON SERVER LOAD. THIS IS PROBABLY GONNA CAUSE PERFORMANCE ISSUES ATM
    [APIRoute(APIMethod.POST, "/map/exploration-polygons", "Voronoi exploration polygons for a zone", runOnGameLoop: true)]
    public class GetExplorationPolygons : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player" });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            var dto = JsonConvert.DeserializeObject<ExplorationPolygonsDto>(body);

            var zone = WorldMgr.GetZone((ushort)dto.zoneId);
            if (zone == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "zone not found" });
                return;
            }

            var zoneSites = ExplorationAreaControllerNPC.Areas
                .Where(npc => npc.CurrentZone?.ID == (ushort)dto.zoneId && npc.Brain is NPCAreaBrain nb && nb.AggroRange >= 1000)
                .ToList();

            if (zoneSites.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, polygons = Array.Empty<object>() });
                return;
            }

            const double ZoneBounds = 65536.0;

            var sites = zoneSites
                .Select(npc => new VoronoiComputer.Pt(npc.X - zone.XOffset, npc.Y - zone.YOffset))
                .ToList();

            var polygons = new List<object>();
            for (int i = 0; i < sites.Count; i++)
            {
                var npc = zoneSites[i];
                double aggroRange = npc.Brain is NPCAreaBrain br ? br.AggroRange : 0;
             //   if (aggroRange < 1000) continue;

                // No circle clip — full Voronoi tessellation covers the entire zone
                var cell = VoronoiComputer.ComputeCell(i, sites, 0, ZoneBounds, ZoneBounds);
                if (cell.Count < 3) continue;

                bool discovered = player.ExploreList?.Contains(npc.InternalID) ?? false;

                polygons.Add(new
                {
                    npcId = npc.InternalID,
                    name = npc.Name,
                    discovered,
                    aggroRange = (int)aggroRange,
                    cx = (int)Math.Round(sites[i].X),
                    cy = (int)Math.Round(sites[i].Y),
                    points = cell.Select(p => new { x = (int)Math.Round(p.X), y = (int)Math.Round(p.Y) }).ToList()
                });
            }

            await c.Response.WriteAsJsonAsync(new { success = true, polygons });
        }
    }

    internal class ExplorationPolygonsDto
    {
        public int zoneId { get; set; }
    }
}
