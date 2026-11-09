using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed class ActivityPlannerTests
{
    [Fact]
    public void TownTravelTimeoutDoesNotPretendThePartyArrived()
    {
        ActivityPlanner planner = new();
        planner.Set(BotActivity.TravellingToTown, "test");
        PartySnapshot snapshot = Healthy(15);
        snapshot.LevelAtLastTown = 10;
        snapshot.MillisecondsInActivity = ActivityPlanner.TravelTimeoutMilliseconds + 1;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(snapshot));
    }

    [Theory]
    [InlineData(BotActivity.Idle)]
    [InlineData(BotActivity.Wandering)]
    [InlineData(BotActivity.Hunting)]
    public void FailedTownTripDefersTrainingAndEconomyRetries(BotActivity activity)
    {
        ActivityPlanner planner = new();
        PartySnapshot snapshot = Healthy(15);
        snapshot.LevelAtLastTown = 10;
        snapshot.EconomyVisitWanted = true;
        snapshot.TownVisitDeferred = true;
        snapshot.PreyAtSpot = 20;
        planner.Set(activity, "test");
        Assert.NotEqual(BotActivity.TravellingToTown, planner.Update(snapshot));
        snapshot.TownVisitDeferred = false;
        planner.Set(activity, "retry after cooldown");
        Assert.Equal(BotActivity.TravellingToTown, planner.Update(snapshot));
    }

    private static PartySnapshot Healthy(int level = 10) => new()
    {
        Size = 1,
        Level = level,
        LevelAtLastTown = level,
        LowestHealthPercent = 100,
        LowestManaPercent = 100
    };

    private static ActivityPlanner HuntingAt(int spotLevel, int level = 10)
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Healthy(level);
        planner.Update(s); // Idle -> ChoosingSpot
        s.HasSpot = true;
        s.SpotLevel = spotLevel;
        planner.Update(s); // -> TravellingToSpot
        s.ArrivedAtSpot = true;
        planner.Update(s); // -> Hunting
        Assert.Equal(BotActivity.Hunting, planner.Activity);
        return planner;
    }

    [Fact]
    public void NewPartyLooksForACampTravelsAndHunts()
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Healthy();

        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s)); // Still looking.
        s.HasSpot = true;
        Assert.Equal(BotActivity.TravellingToSpot, planner.Update(s));
        Assert.True(planner.Changed);
        s.ArrivedAtSpot = true;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
    }

    [Fact]
    public void TimeLogAddsUpEachTickUnderWhatThePartyIsDoing()
    {
        TimeLog log = new();
        log.Add("travelling to camp", 0);      // The first call only starts the clock.
        log.Add("fighting", 500);              // The half second since goes to fighting.
        log.Add("fighting", 1000);
        log.Add("waiting for power", 1250);
        log.Add("waiting for power", 60_000);  // A long gap counts as at most a second.

        Dictionary<string, long> times = log.Snapshot();
        Assert.Equal(1000, times["fighting"]);
        Assert.Equal(1250, times["waiting for power"]);
        Assert.Equal("waiting for power 56%, fighting 44%", TimeLog.Describe(times));
    }

    [Fact]
    public void KillRateCountsEachMonsterOnceOverTheLastHalfHour()
    {
        KillRate kills = new(0);
        object rat = new(), wolf = new();

        // The whole group hears of the rat; it is one kill.
        for (int member = 0; member < 8; member++)
            kills.Note(rat, 60_000);
        kills.Note(wolf, 120_000);
        Assert.Equal(2, kills.Total);
        // Two kills in the first ten minutes: 0.2 a minute.
        Assert.Equal(0.2, kills.PerMinute(10 * 60_000), 3);

        // An hour on, those two are out of the window, which is now the full half hour.
        kills.Note(new object(), 60 * 60_000);
        Assert.Equal(1, kills.Recent(60 * 60_000));
        Assert.Equal(1 / 30.0, kills.PerMinute(60 * 60_000), 3);
        Assert.Equal(3, kills.Total);
    }

    [Fact]
    public void SolosUnderLevelFiveHuntOnlyBlues()
    {
        static SpotMob Mob(int level) => new(Vector3.Zero, level, false, false);

        for (int mobLevel = 1; mobLevel <= 10; mobLevel++)
        {
            int con = HuntingSpots.ConOf(3, mobLevel);
            // Alone at level 3: blue and nothing else, even with slack for a thin area.
            Assert.Equal(con == HuntingSpots.Blue, HuntingSpots.IsPrey(Mob(mobLevel), 3, 1));
            Assert.Equal(con == HuntingSpots.Blue, HuntingSpots.IsPrey(Mob(mobLevel), 3, 1, conSlack: 1));
        }

        // From level 5, and in a duo at any level, the usual band (yellow at a push) applies.
        int yellowAtFive = Enumerable.Range(1, 15).First(level => HuntingSpots.ConOf(5, level) == HuntingSpots.Yellow);
        Assert.True(HuntingSpots.IsPrey(Mob(yellowAtFive), 5, 1));
        int yellowAtThree = Enumerable.Range(1, 15).First(level => HuntingSpots.ConOf(3, level) == HuntingSpots.Yellow);
        Assert.True(HuntingSpots.IsPrey(Mob(yellowAtThree), 3, 2));
    }

    [Fact]
    public void NoCampFoundRetriesFromIdle()
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Healthy();
        planner.Update(s);
        s.MillisecondsInActivity = ActivityPlanner.NoSpotRetryMilliseconds + 1;
        Assert.Equal(BotActivity.Idle, planner.Update(s));
    }

    [Fact]
    public void RestsWhenLowAndGoesBackToHunting()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy();
        s.HasSpot = true;
        s.SpotLevel = 10;
        s.PreyAtSpot = 5;

        s.LowestHealthPercent = 40;
        Assert.Equal(BotActivity.Resting, planner.Update(s));

        s.LowestHealthPercent = 70; // Not yet.
        Assert.Equal(BotActivity.Resting, planner.Update(s));

        s.LowestHealthPercent = 95;
        s.LowestManaPercent = 20; // Power too.
        Assert.Equal(BotActivity.Resting, planner.Update(s));

        s.LowestManaPercent = 90;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
    }

    [Fact]
    public void WaitsForTheFallenBeforeCarryingOn()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy();
        s.AnyDead = true;
        Assert.Equal(BotActivity.Resting, planner.Update(s));
        Assert.Equal(BotActivity.Resting, planner.Update(s));
        s.AnyDead = false;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
    }

    [Fact]
    public void FightsHoldEveryPlan()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy(15); // Would go to town and leave the camp...
        s.InCombat = true;
        s.LowestHealthPercent = 10; // ...or rest.
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
        Assert.False(planner.Changed);
    }

    [Fact]
    public void GoesToTownEveryFewLevelsThenBackOut()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy(10 + ActivityPlanner.LevelsBetweenTownVisits);
        s.LevelAtLastTown = 10;
        s.SpotLevel = 10;
        s.PreyAtSpot = 3;

        Assert.Equal(BotActivity.TravellingToTown, planner.Update(s));
        Assert.Equal(BotActivity.TravellingToTown, planner.Update(s));
        s.ArrivedInTown = true;
        Assert.Equal(BotActivity.InTown, planner.Update(s));
        Assert.Equal(BotActivity.InTown, planner.Update(s));
        s.TownErrandsDone = true;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
    }

    [Fact]
    public void FewerLevelsThanAVisitKeepsHunting()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy(10 + ActivityPlanner.LevelsBetweenTownVisits - 1);
        s.LevelAtLastTown = 10;
        s.SpotLevel = 12;
        s.PreyAtSpot = 3;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
    }

    [Fact]
    public void CampWithNothingPullableIsLeftDespitePreyCount()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy();
        s.HasSpot = true;
        s.SpotLevel = 10;
        s.PreyAtSpot = 20;
        s.PreyToStay = 6;

        s.MillisecondsNothingPullable = ActivityPlanner.NothingPullableMilliseconds - 1;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));

        s.MillisecondsNothingPullable = ActivityPlanner.NothingPullableMilliseconds;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
    }

    [Fact]
    public void OutlevelledCampIsLeft()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy(13);
        s.LevelAtLastTown = 12;
        s.SpotLevel = 10;
        s.SpotOutlevelled = true;
        s.PreyAtSpot = 8;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
    }

    [Fact]
    public void EmptyCampIsLeftOnlyAfterAWhile()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy();
        s.SpotLevel = 10;
        s.PreyAtSpot = 0;
        s.MillisecondsInActivity = 1000;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));

        s.MillisecondsInActivity = 1000 + ActivityPlanner.EmptySpotMilliseconds - 1;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));

        // Something respawned: the clock starts again.
        s.PreyAtSpot = 1;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
        s.PreyAtSpot = 0;
        s.MillisecondsInActivity += 1000;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
        s.MillisecondsInActivity += ActivityPlanner.EmptySpotMilliseconds;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
    }

    [Fact]
    public void ThinCampIsLeftAfterHalfAMinute()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy();
        s.SpotLevel = 10;
        s.PreyToStay = 5;
        s.PreyAtSpot = 2; // A couple of stragglers: not worth staying for.
        s.MillisecondsInActivity = 1000;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
        s.MillisecondsInActivity += ActivityPlanner.EmptySpotMilliseconds;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
    }

    [Fact]
    public void GroupsDontTakeYellowsWhenOrangeIsAbout()
    {
        const int level = 30;
        Assert.True(HuntingSpots.PreyWeight(HuntingSpots.Yellow, 5) < HuntingSpots.PreyWeight(HuntingSpots.Orange, 5) / 4);
        // Yellows are only a fallback, picked with con slack and marked as such.
        List<SpotMob> yellows = Enumerable.Range(0, 30).Select(i => new SpotMob(new Vector3(10_000 + i * 50, 10_000, 0), 30, false, false)).ToList();
        Assert.Empty(HuntingSpots.Rank(1, yellows, level, 5, Vector3.Zero));
        Assert.Equal(1, HuntingSpots.Rank(1, yellows, level, 5, Vector3.Zero, conSlack: 1).Single().ConSlack);
    }

    [Fact]
    public void WipeReleasesAndStartsOver()
    {
        ActivityPlanner planner = HuntingAt(10);
        PartySnapshot s = Healthy();
        s.AllDead = true;
        s.AnyDead = true;
        Assert.Equal(BotActivity.Dead, planner.Update(s));
        Assert.Equal(BotActivity.Dead, planner.Update(s));

        s = Healthy();
        Assert.Equal(BotActivity.Idle, planner.Update(s));
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
    }

    [Fact]
    public void TimeTrialRunsFromStartToFinish()
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Healthy(30);
        s.Size = 5;
        s.TrialWanted = true;

        Assert.Equal(BotActivity.StartingTrial, planner.Update(s));
        s.TrialWanted = false;
        Assert.Equal(BotActivity.StartingTrial, planner.Update(s));
        s.InTrialRegion = true;
        Assert.Equal(BotActivity.InTrial, planner.Update(s));
        s.LowestHealthPercent = 10; // The trial is the brains' business.
        Assert.Equal(BotActivity.InTrial, planner.Update(s));
        s.InTrialRegion = false;
        Assert.Equal(BotActivity.Idle, planner.Update(s));
    }

    [Fact]
    public void TrialThatNeverOpensIsGivenUp()
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Healthy(30);
        s.TrialWanted = true;
        planner.Update(s);
        s.MillisecondsInActivity = ActivityPlanner.TrialStartTimeoutMilliseconds + 1;
        Assert.Equal(BotActivity.Idle, planner.Update(s));
    }
}

public sealed class HuntingSpotTests
{
    private static IEnumerable<SpotMob> Cluster(float x, float y, int count, int level, bool aggressive = false, bool named = false)
    {
        for (int i = 0; i < count; i++)
            yield return new SpotMob(new Vector3(x + i * 100, y + (i % 2) * 100, 0), level, aggressive, named);
    }

    /// <summary>A monster level that cons <paramref name="con"/> to a party of <paramref name="partyLevel"/>.</summary>
    private static int LevelOfCon(int partyLevel, int con)
    {
        for (int level = 1; level < 80; level++)
        {
            if (HuntingSpots.ConOf(partyLevel, level) == con)
                return level;
        }
        throw new InvalidOperationException($"no level cons {con} at {partyLevel}");
    }

    [Theory]
    [InlineData(1, HuntingSpots.Blue)]
    [InlineData(2, HuntingSpots.Yellow)]
    [InlineData(3, HuntingSpots.Orange)]
    [InlineData(8, HuntingSpots.Red)]
    public void EachPartySizeHuntsItsOwnColours(int size, int best)
    {
        Assert.Equal(10, HuntingSpots.PreyWeight(best, size));
        // Grey and purple are never prey.
        Assert.Equal(0, HuntingSpots.PreyWeight(-3, size));
        Assert.Equal(0, HuntingSpots.PreyWeight(3, size));
    }

    [Fact]
    public void SolosLikeBlueDuosYellowGroupsOrangeAndRed()
    {
        const int level = 30;
        List<SpotMob> Two() => Cluster(10_000, 10_000, 30, LevelOfCon(level, HuntingSpots.Blue))
            .Concat(Cluster(10_000, 40_000, 30, LevelOfCon(level, HuntingSpots.Yellow)))
            .Concat(Cluster(40_000, 10_000, 30, LevelOfCon(level, HuntingSpots.Orange)))
            .Concat(Cluster(40_000, 40_000, 30, LevelOfCon(level, HuntingSpots.Red))).ToList();

        int Picked(int size) => HuntingSpots.ConOf(level, HuntingSpots.Rank(1, Two(), level, size, new Vector3(25_000, 25_000, 0))[0].AverageLevel);

        Assert.Equal(HuntingSpots.Blue, Picked(1));
        Assert.Equal(HuntingSpots.Yellow, Picked(2));
        Assert.InRange(Picked(5), HuntingSpots.Orange, HuntingSpots.Red);
    }

    [Fact]
    public void PrefersANearCampToABitBiggerOneFarAway()
    {
        int blue = LevelOfCon(10, HuntingSpots.Blue);
        List<SpotMob> mobs = new();
        mobs.AddRange(Cluster(10_000, 10_000, 6, blue));
        mobs.AddRange(Cluster(30_000, 10_000, 8, blue));

        // Standing at the six: walking 20,000 for two more isn't worth it.
        List<HuntingSpot> spots = HuntingSpots.Rank(1, mobs, 10, 1, new Vector3(10_000, 10_000, 0));
        Assert.Equal(6, spots[0].Prey);
    }

    [Fact]
    public void PicksTheCampWithTheMostPreyInBand()
    {
        List<SpotMob> mobs = new();
        int blue = LevelOfCon(10, HuntingSpots.Blue);
        mobs.AddRange(Cluster(10_000, 10_000, 6, blue));
        mobs.AddRange(Cluster(30_000, 10_000, 8, blue));
        mobs.AddRange(Cluster(50_000, 10_000, 10, 30)); // Purple.
        mobs.AddRange(Cluster(70_000, 10_000, 10, 2));  // Grey.

        // From halfway between the two blue camps: the bigger one wins.
        List<HuntingSpot> spots = HuntingSpots.Rank(1, mobs, 10, 1, new Vector3(20_000, 10_000, 0));

        Assert.Equal(2, spots.Count);
        Assert.Equal(8, spots[0].Prey);
        Assert.Equal(blue, spots[0].AverageLevel);
        Assert.InRange(spots[0].Center.X, 30_000, 31_000);
    }

    [Fact]
    public void AvoidsCampsWithDangerousMonsters()
    {
        List<SpotMob> mobs = new();
        mobs.AddRange(Cluster(10_000, 10_000, 8, 10));
        mobs.Add(new SpotMob(new Vector3(10_500, 10_500, 0), 18, Aggressive: true, Named: false));
        mobs.AddRange(Cluster(30_000, 10_000, 6, 10));
        // A high non-aggressive monster is no danger.
        mobs.Add(new SpotMob(new Vector3(30_200, 10_000, 0), 18, Aggressive: false, Named: false));

        List<HuntingSpot> spots = HuntingSpots.Rank(1, mobs, 10, 1, Vector3.Zero);

        HuntingSpot spot = Assert.Single(spots);
        Assert.InRange(spot.Center.X, 30_000, 31_000);
    }

    [Fact]
    public void TooFewMonstersIsNoCampAndNamedAreNotPrey()
    {
        List<SpotMob> mobs = Cluster(10_000, 10_000, HuntingSpots.MinimumPrey(1) - 1, 10).ToList();
        mobs.AddRange(Cluster(10_000, 10_500, 3, 10, named: true));
        Assert.Empty(HuntingSpots.Rank(1, mobs, 10, 1, Vector3.Zero));
    }

    [Fact]
    public void GroupCampNeedsEnoughMonstersInTheArea()
    {
        int level = LevelOfCon(20, HuntingSpots.Red);
        List<SpotMob> mobs = Cluster(10_000, 10_000, HuntingSpots.MinimumPrey(8), level).ToList();
        Assert.Empty(HuntingSpots.Rank(1, mobs, 20, 8, Vector3.Zero));

        mobs = mobs.Concat(Cluster(14_000, 10_000, HuntingSpots.MinimumPrey(8), level)).ToList();
        Assert.NotEmpty(HuntingSpots.Rank(1, mobs, 20, 8, Vector3.Zero));
    }

    [Fact]
    public void NearerOfTwoEqualCampsWins()
    {
        List<SpotMob> mobs = new();
        mobs.AddRange(Cluster(10_000, 10_000, 6, 10));
        mobs.AddRange(Cluster(60_000, 10_000, 6, 10));
        List<HuntingSpot> spots = HuntingSpots.Rank(1, mobs, 10, 1, new Vector3(60_000, 10_000, 0));
        Assert.InRange(spots[0].Center.X, 60_000, 61_000);
    }

    [Fact]
    public void CampsSomeoneIsAtAreTaken()
    {
        List<SpotMob> mobs = new();
        mobs.AddRange(Cluster(10_000, 10_000, 6, 10));
        mobs.AddRange(Cluster(40_000, 10_000, 6, 10));
        List<HuntingSpot> spots = HuntingSpots.Rank(1, mobs, 10, 1, Vector3.Zero);
        Assert.Equal(2, spots.Count);

        // A player hunting at the first camp, and someone in another region at the same coordinates.
        List<HuntingSpot> free = HuntingSpots.Untaken(spots, new[] { ((ushort) 1, new Vector3(10_500, 10_500, 0)), ((ushort) 2, new Vector3(40_000, 10_000, 0)) });

        HuntingSpot spot = Assert.Single(free);
        Assert.InRange(spot.Center.X, 40_000, 41_000);
    }

    [Fact]
    public void WhenEveryCampIsTakenGoToTheLeastCrowded()
    {
        List<HuntingSpot> spots = new()
        {
            new HuntingSpot { Region = 1, Center = new Vector3(10_000, 10_000, 0), Score = 100 },
            new HuntingSpot { Region = 1, Center = new Vector3(40_000, 10_000, 0), Score = 90 }
        };
        // Two parties at the better camp, one at the other.
        var occupied = new[] { ((ushort) 1, new Vector3(10_000, 10_000, 0)), ((ushort) 1, new Vector3(10_100, 10_000, 0)), ((ushort) 1, new Vector3(40_000, 10_000, 0)) };

        Assert.Equal(40_000, HuntingSpots.Choose(spots, occupied).Center.X);
        Assert.Null(HuntingSpots.Choose(new List<HuntingSpot>(), occupied));
    }

    [Fact]
    public void BiggerPartiesTakeOnBiggerPacks()
    {
        Assert.Equal(1, HuntingSpots.MaxNeighbours(1));
        Assert.True(HuntingSpots.MaxNeighbours(2) > HuntingSpots.MaxNeighbours(1));
        Assert.True(HuntingSpots.MaxNeighbours(8) > HuntingSpots.MaxNeighbours(3));
    }

    [Fact]
    public void BiggerPartiesNeedBiggerCamps()
    {
        // Ten oranges: plenty for a duo, a few pulls for a full group.
        List<SpotMob> mobs = Cluster(10_000, 10_000, 10, LevelOfCon(20, HuntingSpots.Orange)).ToList();
        Assert.Single(HuntingSpots.Rank(1, mobs, 20, 2, Vector3.Zero));
        Assert.Empty(HuntingSpots.Rank(1, mobs, 20, 8, Vector3.Zero));
        // With nothing bigger about, a smaller camp will do.
        Assert.Single(HuntingSpots.Rank(1, mobs, 20, 8, Vector3.Zero, minimumScale: 0.5));
    }

    [Fact]
    public void CampsCountMonstersAcrossCellEdges()
    {
        // A camp straddling a cell edge: three on each side, six in pulling range.
        float edge = HuntingSpots.CellSize * 5;
        List<SpotMob> mobs = Cluster(edge - 350, 10_000, 3, 10).Concat(Cluster(edge + 50, 10_000, 3, 10)).ToList();
        HuntingSpot spot = Assert.Single(HuntingSpots.Rank(1, mobs, 10, 1, Vector3.Zero).Take(1));
        Assert.Equal(6, spot.Prey);
    }

    [Fact]
    public void GroupsHuntHigherThanSoloers()
    {
        List<SpotMob> mobs = Cluster(10_000, 10_000, HuntingSpots.MinimumPrey(8), LevelOfCon(20, HuntingSpots.Red)).ToList();
        Assert.Empty(HuntingSpots.Rank(1, mobs, 20, 1, Vector3.Zero));
        Assert.NotEmpty(HuntingSpots.Rank(1, mobs.Concat(mobs).ToList(), 20, 8, Vector3.Zero));
    }
}

public sealed class TravelRouteTests
{
    private static WorldPoint P(ushort region, float x, float y, string name = null) => new(region, new Vector3(x, y, 0), name);

    [Fact]
    public void ShortTripsAreWalked()
    {
        TravelPlan plan = TravelRoute.Plan(P(1, 0, 0), P(1, 5000, 0), new[] { P(1, 100, 0) }, new[] { P(1, 4900, 0) });
        Assert.Equal(TravelKind.Walk, plan.Kind);
    }

    [Fact]
    public void LongTripsUseANearbyTeleporter()
    {
        TravelPlan plan = TravelRoute.Plan(P(1, 0, 0), P(1, 200_000, 0),
            new[] { P(1, 500, 0, "porter") },
            new[] { P(1, 100_000, 0, "far"), P(1, 195_000, 0, "near goal") });

        Assert.Equal(TravelKind.Teleporter, plan.Kind);
        Assert.Equal("porter", plan.Teleporter.Name);
        Assert.Equal("near goal", plan.PortDestination.Name);
    }

    [Fact]
    public void FarAwayTeleportersAreIgnored()
    {
        TravelPlan plan = TravelRoute.Plan(P(1, 0, 0), P(1, 200_000, 0),
            new[] { P(1, TravelRoute.MaxWalkToTeleporter + 1, 0) }, new[] { P(1, 199_000, 0) });
        Assert.Equal(TravelKind.Walk, plan.Kind);
    }

    [Fact]
    public void OtherRegionsNeedAPortOrADirectMove()
    {
        Assert.Equal(TravelKind.Direct, TravelRoute.Plan(P(1, 0, 0), P(100, 0, 0), Array.Empty<WorldPoint>(), Array.Empty<WorldPoint>()).Kind);

        TravelPlan plan = TravelRoute.Plan(P(1, 0, 0), P(100, 1000, 0), new[] { P(1, 200, 0) }, new[] { P(100, 900, 0) });
        Assert.Equal(TravelKind.Teleporter, plan.Kind);
    }

    [Fact]
    public void LegsAreAtMostTheLegLength()
    {
        Vector3 leg = TravelRoute.NextLeg(Vector3.Zero, new Vector3(3000, 4000, 0), 1000);
        Assert.Equal(1000, new Vector2(leg.X, leg.Y).Length(), 1);
        Assert.Equal(new Vector3(30, 40, 0), TravelRoute.NextLeg(Vector3.Zero, new Vector3(30, 40, 0), 1000));
    }
}

public sealed class BotCompositionTests
{
    private static readonly eCharacterClass[] Classes =
    {
        eCharacterClass.Armsman, eCharacterClass.Paladin, eCharacterClass.Cleric, eCharacterClass.Friar,
        eCharacterClass.Wizard, eCharacterClass.Mercenary, eCharacterClass.Scout
    };

    private static List<eCharacterClass> Compose(int size, int seed)
    {
        Random random = new(seed);
        return BotComposition.Compose(size, Classes, BotRoles.DefaultRole, n => random.Next(n));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    public void GroupsHaveATankLeaderAndAHealer(int size)
    {
        for (int seed = 0; seed < 20; seed++)
        {
            List<eCharacterClass> party = Compose(size, seed);
            Assert.Equal(size, party.Count);
            Assert.Equal(BotRole.Tank, BotRoles.DefaultRole(party[0]));
            int healers = party.Count(c => BotRoles.DefaultRole(c) == BotRole.Healer);
            Assert.Equal(size >= 6 ? 2 : 1, healers);
        }
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(5, 2)]
    [InlineData(8, 3)]
    public void AtLeastHalfTheDamageSlotsAreCasters(int size, int minimumCasters)
    {
        int casters = 0;
        for (int seed = 0; seed < 50; seed++)
        {
            List<eCharacterClass> party = Compose(size, seed);
            int count = party.Count(c => BotRoles.DefaultRole(c) == BotRole.Caster);
            Assert.True(count >= minimumCasters, $"seed {seed}: {count} casters");
            casters += count;
        }
        // The other damage slots lean caster too: an eight-man group averages well over three.
        if (size == 8)
            Assert.True(casters / 50.0 > 3.5, $"{casters / 50.0} casters per group");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SolosAndDuosAreFightersOnly(int size)
    {
        for (int seed = 0; seed < 20; seed++)
        {
            List<eCharacterClass> party = Compose(size, seed);
            Assert.Equal(size, party.Count);
            Assert.DoesNotContain(party, c => BotRoles.DefaultRole(c) == BotRole.Healer);
        }
    }

    [Theory]
    [InlineData(0, "0m")]
    [InlineData(12 * 60 + 59, "12m")]
    [InlineData(91 * 60, "1h 31m")]
    [InlineData((3 * 24 + 12) * 3600 + 12 * 60, "3d 12h 12m")]
    [InlineData(-5, "0m")]
    public void PlayedTimeReadsLikeSlashPlayed(long seconds, string expected)
    {
        Assert.Equal(expected, GamePlayer.FormatPlayedTime(seconds));
    }

    [Theory]
    [InlineData(eRealm.Albion)]
    [InlineData(eRealm.Midgard)]
    [InlineData(eRealm.Hibernia)]
    public void EachRealmHasThousandsOfNames(eRealm realm)
    {
        Assert.True(BotNames.Combinations(realm) >= 15_000, $"{BotNames.Combinations(realm)} names");

        Random random = new(7);
        List<string> names = Enumerable.Range(0, 2000).Select(_ => BotNames.Generate(realm, n => random.Next(n))).ToList();
        Assert.All(names, name =>
        {
            Assert.InRange(name.Length, 3, BotNames.MaxLength);
            Assert.True(name.All(char.IsLetter) && char.IsUpper(name[0]), name);
        });
        // Plenty of variety: 2000 draws give well over 1500 different names.
        Assert.True(names.Distinct().Count() > 1500, $"{names.Distinct().Count()} distinct");
    }

    [Fact]
    public void KindFollowsSize()
    {
        Assert.Equal(BotPartyKind.Solo, BotComposition.KindFor(1));
        Assert.Equal(BotPartyKind.Duo, BotComposition.KindFor(2));
        Assert.Equal(BotPartyKind.Group, BotComposition.KindFor(5));
    }

}

public sealed class WandererTests
{
    private static PartySnapshot Wanderer(int level = 10) => new()
    {
        Size = 1,
        Level = level,
        LevelAtLastTown = level,
        LowestHealthPercent = 100,
        LowestManaPercent = 100,
        Wanders = true
    };

    [Fact]
    public void JoinsAPartyOfItsLevelWithRoom()
    {
        Assert.True(BotParty.CanJoin(10, new[] { 10, 10, 10 }, 8));
        Assert.True(BotParty.CanJoin(10, new[] { 11, 9 }, 8));
        // A party its level but full: no room.
        Assert.False(BotParty.CanJoin(10, Enumerable.Repeat(10, 8).ToList(), 8));
        Assert.False(BotParty.CanJoin(10, Enumerable.Repeat(10, 5).ToList(), 5));
        Assert.False(BotParty.CanJoin(10, Array.Empty<int>(), 8));
    }

    [Fact]
    public void LeavesPartiesTooFarFromItsLevelAlone()
    {
        Assert.False(BotParty.CanJoin(30, new[] { 34, 34, 34 }, 8));
        Assert.False(BotParty.CanJoin(30, new[] { 26, 26, 26 }, 8));
        Assert.False(BotParty.CanJoin(10, new[] { 20, 20 }, 8));

        // Three levels up is already purple at the lowest levels: what that party hunts would kill it.
        Assert.True(HuntingSpots.ConOf(2, 5) > HuntingSpots.Orange);
        Assert.False(BotParty.CanJoin(2, new[] { 5, 5, 5 }, 8));
        // Higher up the same gap is a colour or two, and fine.
        Assert.InRange(HuntingSpots.ConOf(40, 42), HuntingSpots.Blue, HuntingSpots.Orange);
        Assert.True(BotParty.CanJoin(40, new[] { 42, 42, 42 }, 8));
    }

    [Fact]
    public void LeavesAgainOnlyOnceLevelsDriftWellApart()
    {
        Assert.False(BotParty.ShouldLeave(10, new[] { 10, 10 }));
        Assert.False(BotParty.ShouldLeave(10 + BotParty.LeaveLevelRange, new[] { 10, 10 }));
        Assert.True(BotParty.ShouldLeave(11 + BotParty.LeaveLevelRange, new[] { 10, 10 }));
        Assert.True(BotParty.ShouldLeave(10, new[] { 17, 17, 17 }));
        Assert.False(BotParty.ShouldLeave(10, Array.Empty<int>()));
    }

    [Fact]
    public void WandersThenHuntsAWhileThenMovesOn()
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Wanderer();

        Assert.Equal(BotActivity.Wandering, planner.Update(s));
        Assert.Equal(BotActivity.Wandering, planner.Update(s)); // Still on the way.
        s.ArrivedAtRoamPoint = true;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
        s.ArrivedAtRoamPoint = false;
        s.HasSpot = true;
        Assert.Equal(BotActivity.TravellingToSpot, planner.Update(s));
        s.ArrivedAtSpot = true;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));
        s.PreyAtSpot = 10;
        s.PreyToStay = 2;
        Assert.Equal(BotActivity.Hunting, planner.Update(s));

        s.MillisecondsInActivity = ActivityPlanner.WandererCampMilliseconds + 1;
        Assert.Equal(BotActivity.Wandering, planner.Update(s));
        Assert.Equal("moving on", planner.Reason);
    }

    [Fact]
    public void WanderersRestOnTheWayAndCarryOnWandering()
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Wanderer();
        planner.Update(s);
        s.LowestHealthPercent = 20;
        Assert.Equal(BotActivity.Resting, planner.Update(s));
        s.LowestHealthPercent = 100;
        Assert.Equal(BotActivity.Wandering, planner.Update(s));
    }

    [Fact]
    public void PartiesThatDontWanderNeverDo()
    {
        ActivityPlanner planner = new();
        PartySnapshot s = Wanderer();
        s.Wanders = false;
        Assert.Equal(BotActivity.ChoosingSpot, planner.Update(s));
    }
}

// Every test that installs the SQLite test server runs in this one collection, one at a time:
// installing deletes and recreates the database file.
[CollectionDefinition("bot-server", DisableParallelization = true)]
public sealed class BotServerCollection
{
}

[Collection("bot-server")]
public sealed class AutoBotPersistenceTests
{
    [Fact]
    public void BotAndPartyRowsRoundTrip()
    {
        DOL.Logging.LoggerManager.InitializeWithExplicitLibrary(string.Empty, DOL.Logging.LogLibrary.None);
        TestGameServer.Install();
        GameServer.Database.RegisterDataObject(typeof(DBAutoBot));
        GameServer.Database.RegisterDataObject(typeof(DBAutoBotParty));

        DBAutoBotParty party = new()
        {
            Kind = BotPartyKind.Group.ToString(),
            Realm = (int) eRealm.Midgard,
            TownRegion = 100,
            TownX = 1, TownY = 2, TownZ = 3,
            LevelAtLastTown = 15,
            LastTrialAt = new DateTime(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc)
        };
        DBAutoBot bot = new()
        {
            PartyId = party.PartyId,
            PartySlot = 2,
            Name = "Roundtrip" + Guid.NewGuid().ToString("N")[..6],
            ClassId = (int) eCharacterClass.Healer,
            Realm = (int) eRealm.Midgard,
            Race = 3,
            Model = 155,
            Role = BotRole.Healer.ToString(),
            Level = 17,
            Experience = 123_456_789,
            Money = 98_765,
            GearLevel = 15,
            Region = 100,
            X = 700_000, Y = 800_000, Z = 4000, Heading = 1024,
            Kills = 321,
            Deaths = 4
        };

        try
        {
            Assert.True(GameServer.Database.AddObject(party));
            Assert.True(GameServer.Database.AddObject(bot));

            DBAutoBotParty loadedParty = GameServer.Database.FindObjectByKey<DBAutoBotParty>(party.PartyId);
            DBAutoBot loaded = GameServer.Database.SelectObjects<DBAutoBot>(DB.Column(nameof(DBAutoBot.PartyId)).IsEqualTo(party.PartyId)).Single();

            Assert.Equal(party.Kind, loadedParty.Kind);
            Assert.Equal(15, loadedParty.LevelAtLastTown);
            Assert.True(loadedParty.Active);
            Assert.Equal(bot.Name, loaded.Name);
            Assert.Equal(17, loaded.Level);
            Assert.Equal(123_456_789, loaded.Experience);
            Assert.Equal(98_765, loaded.Money);
            Assert.Equal((700_000, 800_000, 4000, 1024), (loaded.X, loaded.Y, loaded.Z, loaded.Heading));
            Assert.Equal((3, 155, 2), (loaded.Race, loaded.Model, loaded.PartySlot));
            Assert.Equal((321, 4), (loaded.Kills, loaded.Deaths));

            loaded.Level = 18;
            Assert.True(AutoBotManager.Persist(loaded));
            Assert.Equal(18, GameServer.Database.FindObjectByKey<DBAutoBot>(bot.AutoBotId).Level);
        }
        finally
        {
            // Bulk restore tests share this database and must not queue these fixture rows.
            GameServer.Database.DeleteObject(bot);
            GameServer.Database.DeleteObject(party);
        }
    }
}
