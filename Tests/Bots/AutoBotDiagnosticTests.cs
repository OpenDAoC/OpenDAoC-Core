using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Commands;
using DOL.GS.Tests.Integration;
using OpenDAoC.Pathing;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void DiagnosticsExposePartialRouteAndWrongFloorStopping()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        IPathfindingMgr previous = PathfindingProvider.Instance;
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            PathfindingProvider.SetPathfindingMgr(new ShortPartialPath());
            bot.Brain.WalkTo(new(bot.X + 1000, bot.Y, bot.Z), 50, 250);
            List<string> lines = new();
            bot.Brain.AppendDiagnostics(lines, TestWorld.GameLoopTime);
            Assert.Contains(lines, line => line.StartsWith("WARNING: partial path"));
            Assert.Contains(lines, line => line.Contains("Next waypoint"));

            // A destination on another floor is not reached by standing over it: the bot keeps
            // asking for a path there instead of stopping on the XY check.
            bot.Brain.WalkTo(new(bot.X, bot.Y, bot.Z + 500), 50, 250);
            lines.Clear();
            bot.Brain.AppendDiagnostics(lines, TestWorld.GameLoopTime);
            Assert.Contains(lines, line => line.Contains("Z difference 500"));
            Assert.DoesNotContain(lines, line => line.Contains("within requested stopping distance"));
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(previous);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
        }
    }

    /// <summary>A navmesh with no route anywhere: goals other than the bot's own spot are unreachable.</summary>
    internal sealed class NoRoutePathing : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes) => new(PathfindingStatus.NoPathFound, 0);
    }

    private sealed class ShortPartialPath : PathfindingMgrBase
    {
        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;
        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            nodes[0] = new(start, EDtPolyFlags.All);
            nodes[1] = new(start + new Vector3(1, 0, 0), EDtPolyFlags.All);
            return new(PathfindingStatus.PartialPathFound, 2);
        }
    }
}

public sealed class AutoBotDiagnosticPageTests
{
    [Fact]
    public void FullPartyDiagnosticsFitPacketsWithoutLosingLaterMembers()
    {
        List<string> lines = new();
        for (int member = 0; member < 8; member++)
            lines.Add($"Member {member}: " + new string('\u00e9', 1200));
        List<List<string>> pages = AutoBotCommandHandler.DiagnosticPages(lines);
        Assert.True(pages.Count > 1);
        Assert.Equal(string.Concat(lines), string.Concat(pages.SelectMany(page => page)));
        foreach (List<string> page in pages)
        {
            Assert.True(page.Sum(line => Encoding.UTF8.GetByteCount(line) + 2) <= 1700);
            Assert.True(page.Count < 200);
        }
    }
}
