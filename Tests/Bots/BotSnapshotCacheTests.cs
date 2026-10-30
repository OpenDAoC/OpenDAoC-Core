using System.Numerics;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotSnapshotCacheTests
{
    private static Task<T> Worker<T>(Func<T> work) => Task.Factory.StartNew(work,
        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    [Fact]
    public async Task SimultaneousRequestsForOneKeyShareOneSnapshot()
    {
        BotSnapshotCache<string, object> cache = new(15_000);
        using ManualResetEventSlim entered = new(), release = new();
        int computations = 0;
        Task<object>[] workers = Enumerable.Range(0, 8).Select(_ => Worker(() =>
            cache.GetOrCreate("same", 100, new object(), state =>
            {
                Interlocked.Increment(ref computations);
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                return state;
            }))).ToArray();
        try { Assert.True(entered.Wait(TimeSpan.FromSeconds(5))); }
        finally { release.Set(); }
        object[] values = await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, computations);
        Assert.All(values, value => Assert.Same(values[0], value));
    }

    [Fact]
    public async Task IndependentKeysProgressWhileAnotherSnapshotIsBeingBuilt()
    {
        BotSnapshotCache<string, int> cache = new(15_000);
        using ManualResetEventSlim entered = new(), release = new();
        Task<int> blocked = Worker(() => cache.GetOrCreate("blocked", 100, 1, state =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return state;
        }));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            Task<int> independent = Worker(() => cache.GetOrCreate("independent", 100, 2, static state => state));
            Assert.Equal(2, await independent.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(blocked.IsCompleted);
        }
        finally { release.Set(); }
        Assert.Equal(1, await blocked.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void LifetimeAndClockReversalInvalidateSnapshotsAtTheOriginalBoundary()
    {
        BotSnapshotCache<int, int> cache = new(15_000);
        int computations = 0;
        int Read(long now) => cache.GetOrCreate(1, now, 0, _ => ++computations);
        Assert.Equal(1, Read(100));
        Assert.Equal(1, Read(15_099));
        Assert.Equal(2, Read(15_100));
        Assert.Equal(3, Read(100));
    }

    [Fact]
    public void AFailedBuildCanBeRetriedImmediately()
    {
        BotSnapshotCache<int, int> cache = new(15_000);
        Assert.Throws<InvalidOperationException>(() => cache.GetOrCreate(1, 100, 0,
            static _ => throw new InvalidOperationException("failed snapshot")));
        Assert.Equal(42, cache.GetOrCreate(1, 100, 42, static state => state));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearingAnInFlightBuildCannotOverwriteOrRemoveItsReplacement(bool fails)
    {
        BotSnapshotCache<int, int> cache = new(15_000);
        using ManualResetEventSlim entered = new(), release = new();
        Task<int> old = Worker(() => cache.GetOrCreate(1, 100, 1, state =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            if (fails) throw new InvalidOperationException("old snapshot failed");
            return state;
        }));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            cache.Clear();
            Assert.Equal(2, cache.GetOrCreate(1, 100, 2, static state => state));
        }
        finally { release.Set(); }
        if (fails) await Assert.ThrowsAsync<InvalidOperationException>(() => old);
        else Assert.Equal(1, await old.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(2, cache.GetOrCreate(1, 100, 3, static state => state));
    }

    [Fact]
    public void SharedRankingsKeepRegionsSeparateAndPartyScoresIndependent()
    {
        int blue = 1;
        while (HuntingSpots.ConOf(10, blue) != HuntingSpots.Blue) blue++;
        List<SpotMob> mobs = new();
        for (int i = 0; i < 6; i++) mobs.Add(new(new(10_000 + i * 40, 10_000, 0), blue, false, false));
        List<HuntingSpot> first = HuntingSpots.RankShared(1, mobs, 10, 1, Vector3.Zero, () => 0, 0, 1);
        Assert.NotEmpty(first);
        double score = first[0].Score;
        first[0].Score = -9999;
        List<HuntingSpot> other = HuntingSpots.RankShared(2, mobs, 10, 1, Vector3.Zero, () => 0, 0, 1);
        Assert.All(other, spot => Assert.Equal(2, spot.Region));
        List<HuntingSpot> again = HuntingSpots.RankShared(1, mobs, 10, 1, Vector3.Zero, () => 0, 0, 1);
        Assert.Equal(score, again[0].Score);
        Assert.NotSame(first[0], again[0]);
    }

    [Theory]
    [InlineData(1.0, 0.5)]
    [InlineData(0.5, 1.0)]
    public void SharedGeometryPreservesEachTiersMinimumWhenRequestedInEitherOrder(double first, double second)
    {
        int orange = 1;
        while (HuntingSpots.ConOf(40, orange) != HuntingSpots.Orange) orange++;
        List<SpotMob> mobs = new();
        void Camp(int x, int count)
        {
            for (int i = 0; i < count; i++) mobs.Add(new(new(x + i * 10, 10_000, 0), orange, false, false));
        }
        Camp(10_000, 24); Camp(30_000, 12); Camp(50_000, 6);
        foreach (double scale in new[] { first, second, first, 0.0 })
        {
            List<HuntingSpot> ranked = HuntingSpots.RankShared(1, mobs, 40, 8, Vector3.Zero, () => 0, 0, scale);
            int[] expected = scale == 1 ? new[] { 24 } : scale == 0.5 ? new[] { 12, 24 } : new[] { 6, 12, 24 };
            Assert.Equal(expected, ranked.Select(spot => spot.Prey).OrderBy(count => count));
        }
    }
}
