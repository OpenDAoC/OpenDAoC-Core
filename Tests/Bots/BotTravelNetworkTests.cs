using System.Collections.Generic;
using System.Numerics;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotTravelNetworkTests
{
    private static WorldPoint At(float x, float y, ushort region = 240, string name = null) => new(region, new Vector3(x, y, 0), name);

    [Fact]
    public void ShortTripsStayOnFoot()
    {
        List<TravelLink> links = new() { new(TravelLegKind.Teleport, At(100, 0), At(50_000, 0), "Far", BotTravelNetwork.TeleportOverhead) };

        List<TravelLeg> legs = BotTravelNetwork.Plan(At(0, 0), At(3000, 0), links);

        Assert.Single(legs);
        Assert.Equal(TravelLegKind.Walk, legs[0].Kind);
    }

    [Fact]
    public void LongTripTakesTheTeleporterThatLandsNearest()
    {
        List<TravelLink> links = new()
        {
            new(TravelLegKind.Teleport, At(500, 0), At(40_000, 0, name: "Mid"), "Mid", BotTravelNetwork.TeleportOverhead),
            new(TravelLegKind.Teleport, At(500, 0), At(79_000, 0, name: "Near"), "Near", BotTravelNetwork.TeleportOverhead)
        };

        List<TravelLeg> legs = BotTravelNetwork.Plan(At(0, 0), At(80_000, 0), links);

        Assert.Equal(2, legs.Count);
        Assert.Equal(TravelLegKind.Teleport, legs[0].Kind);
        Assert.Equal("Near", legs[0].Option);
        Assert.Equal(TravelLegKind.Walk, legs[1].Kind);
    }

    [Fact]
    public void ChainsTeleporterAndHorseRoute()
    {
        // Port lands at a stable; the horse then runs most of the way.
        List<TravelLink> links = new()
        {
            new(TravelLegKind.Teleport, At(200, 0), At(50_000, 0), "Town", BotTravelNetwork.TeleportOverhead),
            new(TravelLegKind.Horse, At(50_300, 0), At(50_000, 60_000), "HS_Town_Camp", 12_000)
        };

        List<TravelLeg> legs = BotTravelNetwork.Plan(At(0, 0), At(50_000, 61_000), links);

        Assert.Equal(new[] { TravelLegKind.Teleport, TravelLegKind.Horse, TravelLegKind.Walk }, legs.ConvertAll(leg => leg.Kind));
    }

    [Fact]
    public void WalksIntoADungeonThroughItsDoorAndOutAgain()
    {
        // Teleport near the entrance, walk in, hunt; back out through the exit door.
        List<TravelLink> links = new()
        {
            new(TravelLegKind.Teleport, At(200, 0), At(60_000, 0, name: "Village"), "Village", BotTravelNetwork.TeleportOverhead),
            new(TravelLegKind.ZonePoint, At(62_000, 0, name: "CaveEntrance"), At(30_000, 30_000, region: 23, name: "Cave"), "CaveEntrance", 500),
            new(TravelLegKind.ZonePoint, At(29_800, 30_000, region: 23, name: "CaveExit"), At(61_800, 0, name: "Field"), "CaveExit", 500)
        };

        List<TravelLeg> inward = BotTravelNetwork.Plan(At(0, 0), At(34_000, 30_000, region: 23), links);
        List<TravelLeg> outward = BotTravelNetwork.Plan(At(34_000, 30_000, region: 23), At(61_000, 0), links);

        Assert.Equal(new[] { TravelLegKind.Teleport, TravelLegKind.ZonePoint, TravelLegKind.Walk }, inward.ConvertAll(leg => leg.Kind));
        Assert.Equal("CaveEntrance", inward[1].Option);
        Assert.Equal(new[] { TravelLegKind.ZonePoint, TravelLegKind.Walk }, outward.ConvertAll(leg => leg.Kind));
    }

    [Fact]
    public void ReachesAnotherRegionOnlyThroughALink()
    {
        Assert.Null(BotTravelNetwork.Plan(At(0, 0), At(1000, 0, region: 101), new List<TravelLink>()));

        List<TravelLink> links = new() { new(TravelLegKind.Teleport, At(300, 0), At(900, 0, region: 101), "Jordheim", BotTravelNetwork.TeleportOverhead) };
        List<TravelLeg> legs = BotTravelNetwork.Plan(At(0, 0), At(1000, 0, region: 101), links);

        Assert.Equal(TravelLegKind.Teleport, legs[0].Kind);
        Assert.Equal(TravelLegKind.Walk, legs[^1].Kind);
    }

    [Fact]
    public void RecallsWhenBoundNearTheGoal()
    {
        TravelLink recall = new(TravelLegKind.Recall, At(0, 0), At(70_000, 70_000), "stone", BotTravelNetwork.RecallOverhead);

        List<TravelLeg> legs = BotTravelNetwork.Plan(At(0, 0), At(70_500, 70_000), new List<TravelLink>(), recall);

        Assert.Equal(TravelLegKind.Recall, legs[0].Kind);
    }

    [Fact]
    public void RecallIsOnlyTakenWhereThePartyStands()
    {
        // Bound far from the goal: walking back to the start just to recall is pointless.
        TravelLink recall = new(TravelLegKind.Recall, At(0, 0), At(0, 90_000), "stone", BotTravelNetwork.RecallOverhead);

        List<TravelLeg> legs = BotTravelNetwork.Plan(At(0, 0), At(5000, 0), new List<TravelLink>(), recall);

        Assert.Single(legs);
        Assert.Equal(TravelLegKind.Walk, legs[0].Kind);
    }
    [Fact]
    public void StepsSpellOutEachWalkToABoardAndAddUpToTheTotal()
    {
        List<TravelLink> links = new()
        {
            new(TravelLegKind.Teleport, At(500, 0, name: "Porter"), At(79_000, 0, name: "Near"), "Near", BotTravelNetwork.TeleportOverhead)
        };
        WorldPoint start = At(0, 0);

        List<TravelLeg> legs = BotTravelNetwork.Plan(start, At(80_000, 0), links);
        List<TravelStep> steps = BotTravelNetwork.Steps(legs, start);

        Assert.Equal(new[] { TravelLegKind.Walk, TravelLegKind.Teleport, TravelLegKind.Walk }, steps.ConvertAll(step => step.Kind));
        Assert.Equal(500, steps[0].Distance, 3);                    // to the porter
        Assert.Equal(0, steps[1].Distance);                         // the port itself walks nowhere
        Assert.Equal(BotTravelNetwork.TeleportOverhead, steps[1].Cost);
        Assert.Equal(1000, steps[2].Distance, 3);                   // from the landing to the goal
        Assert.Equal(500 * BotTravelNetwork.WalkDetour, steps[0].Cost, 3);
        float total = 0;
        foreach (TravelStep step in steps) total += step.Cost;
        Assert.Equal(BotTravelNetwork.Total(legs, start), total, 3);
        Assert.Equal(steps[1].Cost / BotTravelNetwork.WalkSpeed, steps[1].Seconds, 5);
    }
}
