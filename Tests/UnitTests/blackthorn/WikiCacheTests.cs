using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS;
using Newtonsoft.Json.Linq;

namespace Blackthorn.UnitTests;

public class WikiCacheTests
{
    [Fact]
    public async Task ArticlesReusePreparedBlocksAndSharedLinksWithoutFetchingAgain()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        var first = source.Cache.GetPage("a", "reader");
        Assert.Same(first, source.Cache.GetPage("a", "reader"));
        Assert.Same(first.Links, source.Cache.GetPage("b", "reader").Links);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(first, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal("page", json.RootElement.GetProperty("blocks").GetProperty("a").GetProperty("type").GetString());
        Assert.Equal(2, json.RootElement.GetProperty("links").GetArrayLength());
        Assert.Equal(1, source.Count("a"));
        Assert.Equal(1, source.CatalogCalls);
    }

    [Fact]
    public async Task SearchResultsAreCachedCaseInsensitivelyWithExpiryAndBoundedSize()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        var results = source.Cache.Search("mana").Results;
        Assert.Same(results, source.Cache.Search(" MANA ").Results);
        source.Advance(TimeSpan.FromSeconds(31));
        Assert.NotSame(results, source.Cache.Search("mana").Results);
        for (int i = 0; i < 2 * WikiCache.SearchCacheLimit; i++) source.Cache.Search("query" + i);
        Assert.Equal(WikiCache.SearchCacheLimit, source.Cache.CachedSearchCount);
        Assert.Equal(1, source.Count("a"));
    }

    [Fact]
    public async Task RefreshInvalidatesSearchAndPreparedArticles()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        var oldResults = source.Cache.Search("mana").Results;
        var oldArticle = source.Cache.GetPage("a", "reader");
        source.Bodies["a"] = "Updated instructions about endurance";
        source.Advance(TimeSpan.FromMinutes(30));
        await source.Cache.RefreshIfDueAsync();
        var results = source.Cache.Search("mana").Results;
        Assert.NotSame(oldResults, results);
        Assert.DoesNotContain(results, result => result.Id == "a");
        Assert.NotSame(oldArticle, source.Cache.GetPage("a", "reader"));
        Assert.Contains("Updated instructions", source.Cache.GetPage("a", "reader").Blocks.GetRawText());
    }

    [Fact]
    public async Task FailedPageRetriesIndependentlyWithBackoffAndRetainsItsOldContent()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        var old = source.Cache.GetPage("b", "reader");
        source.Fail.Add("b");
        source.Advance(TimeSpan.FromMinutes(30));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(old.Blocks.GetRawText(), source.Cache.GetPage("b", "reader").Blocks.GetRawText());
        Assert.NotNull(source.Cache.Search("").Error);
        source.Advance(TimeSpan.FromMinutes(1));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(3, source.Count("b"));
        Assert.Equal(2, source.Count("a"));
        Assert.Equal(2, source.CatalogCalls);
        source.Advance(TimeSpan.FromMinutes(1));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(3, source.Count("b")); // Second failure waits two minutes.
        source.Fail.Clear();
        source.Advance(TimeSpan.FromMinutes(1));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(4, source.Count("b"));
        Assert.Equal(2, source.Count("a"));
        Assert.Null(source.Cache.Search("").Error);
    }

    [Fact]
    public async Task CatalogFailuresBackOffWhileCachedArticlesRemainReadable()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        source.Fail.Add("catalog");
        source.Advance(TimeSpan.FromMinutes(30));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(2, source.CatalogCalls);
        source.Advance(TimeSpan.FromMinutes(1));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(3, source.CatalogCalls);
        Assert.Equal(2, source.Count("a"));
        Assert.NotNull(source.Cache.GetPage("a", "reader"));
        source.Advance(TimeSpan.FromMinutes(1));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(3, source.CatalogCalls);
        source.Advance(TimeSpan.FromMinutes(1));
        await source.Cache.RefreshIfDueAsync();
        Assert.Equal(4, source.CatalogCalls);
    }

    [Fact]
    public async Task TrendingIsSharedAcrossQueriesAndCountsUniqueReadersWithExpiry()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        var empty = source.Cache.Search("").Trending;
        source.Cache.GetPage("b", "reader");
        source.Cache.GetPage("b", "READER");
        source.Cache.GetPage("b", "another-reader");
        Assert.Same(empty, source.Cache.Search("mana").Trending);
        source.Advance(TimeSpan.FromSeconds(31));
        var trending = source.Cache.Search("").Trending;
        Assert.Equal("b", trending[0].Id);
        Assert.Equal(2, trending[0].Views);
        Assert.Same(trending, source.Cache.Search("buff").Trending);
        source.Advance(TimeSpan.FromHours(25));
        await source.Cache.RefreshIfDueAsync();
        Assert.All(source.Cache.Search("").Trending, item => Assert.Equal(0, item.Views));
    }

    [Fact]
    public async Task ConcurrentRequestsShareRefreshAndServeOldSnapshotWhileUpstreamIsBlocked()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        var old = source.Cache.GetPage("a", "reader");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BeforeFetch = async _ => { entered.TrySetResult(); await release.Task; };
        source.Advance(TimeSpan.FromMinutes(30));
        var refresh = source.Cache.RefreshIfDueAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            Assert.Same(refresh, source.Cache.RefreshIfDueAsync());
            Assert.Same(old, source.Cache.GetPage("a", "reader"));
            Assert.Equal(2, source.Cache.Search("").Results.Length);
            Assert.True(source.Cache.Search("").Indexing);
        }
        finally { release.SetResult(); }
        await refresh;
        Assert.Equal(2, source.CatalogCalls);
        Assert.Equal(2, source.Count("a"));
    }

    [Fact]
    public async Task CatalogRemovalInvalidatesCachedLinksAndSearchResults()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        source.Cache.Search("mana");
        source.Ids = new[] { "a" };
        source.Advance(TimeSpan.FromMinutes(30));
        await source.Cache.RefreshIfDueAsync();
        Assert.Null(source.Cache.GetPage("b", "reader"));
        Assert.Single(source.Cache.GetPage("a", "reader").Links);
        Assert.DoesNotContain(source.Cache.Search("mana").Results, result => result.Id == "b");
    }

    [Fact]
    public async Task ParallelReadersReuseCachedResultsWithoutAdditionalNetworkRequests()
    {
        var source = new FakeWiki();
        await source.Cache.RefreshIfDueAsync();
        var expected = source.Cache.Search("mana");
        var article = source.Cache.GetPage("a", "reader");
        var readers = new Task[64];
        for (int i = 0; i < readers.Length; i++)
            readers[i] = Task.Run(() =>
            {
                Assert.Same(expected.Results, source.Cache.Search("mana").Results);
                Assert.Same(expected.Trending, source.Cache.Search("buff").Trending);
                Assert.Same(article, source.Cache.GetPage("a", "reader"));
            });
        await Task.WhenAll(readers);
        Assert.Equal(1, source.CatalogCalls);
        Assert.Equal(1, source.Count("a"));
    }

    [Fact]
    public async Task BackgroundFetchConcurrencyIsLimitedToFourPages()
    {
        var source = new FakeWiki { Ids = new[] { "a", "b", "c", "d", "e", "f" } };
        foreach (string id in source.Ids) source.Bodies[id] = "Wiki page contents";
        int active = 0;
        int maximum = 0;
        var fourStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BeforeFetch = async id =>
        {
            if (id == "catalog") return;
            int count = Interlocked.Increment(ref active);
            int observed;
            do { observed = Volatile.Read(ref maximum); }
            while (count > observed && Interlocked.CompareExchange(ref maximum, count, observed) != observed);
            if (count == 4) fourStarted.TrySetResult();
            try { await release.Task; }
            finally { Interlocked.Decrement(ref active); }
        };
        var refresh = source.Cache.RefreshIfDueAsync();
        try
        {
            await fourStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(4, Volatile.Read(ref active));
        }
        finally { release.TrySetResult(); }
        await refresh;
        Assert.Equal(4, maximum);
        Assert.Equal(6, source.Cache.Search("").Results.Length);
    }

    [Fact]
    public async Task RepeatedPageFailuresUseExponentialBackoffCappedAtThirtyMinutes()
    {
        var source = new FakeWiki();
        source.Fail.Add("b");
        await source.Cache.RefreshIfDueAsync();
        int expectedRequests = 1;
        foreach (int minutes in new[] { 1, 2, 4, 8, 16, 30, 30 })
        {
            source.Advance(TimeSpan.FromMinutes(minutes).Subtract(TimeSpan.FromSeconds(1)));
            await source.Cache.RefreshIfDueAsync();
            Assert.Equal(expectedRequests, source.Count("b"));
            source.Advance(TimeSpan.FromSeconds(1));
            await source.Cache.RefreshIfDueAsync();
            Assert.Equal(++expectedRequests, source.Count("b"));
        }
    }

    [Fact]
    public async Task ReadsNeverStartNetworkWorkEvenWhenDataIsMissingOrRefreshIsDue()
    {
        var source = new FakeWiki();
        Assert.Empty(source.Cache.Search("mana").Results);
        Assert.Null(source.Cache.GetPage("a", "reader"));
        Assert.Equal(0, source.CatalogCalls);
        await source.Cache.RefreshIfDueAsync();
        source.Advance(TimeSpan.FromHours(1));
        Assert.NotEmpty(source.Cache.Search("mana").Results);
        Assert.NotNull(source.Cache.GetPage("a", "reader"));
        Assert.Equal(1, source.CatalogCalls);
        Assert.Equal(1, source.Count("a"));
    }

    [Fact]
    public async Task StartupWorkerLoadsAndRefreshesWithoutAnyPlayerRequests()
    {
        var source = new FakeWiki();
        using var stop = new CancellationTokenSource();
        var firstSleep = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSleep = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int sleeps = 0;
        var cache = new WikiCache((path, _) => source.Fetch(path), () => source.Now, async (duration, token) =>
        {
            if (Interlocked.Increment(ref sleeps) == 1)
            {
                firstSleep.SetResult(duration);
                await wake.Task.WaitAsync(token);
            }
            else
            {
                secondSleep.TrySetResult(duration);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
        });
        var worker = cache.RunAsync(stop.Token);
        try
        {
            Assert.Equal(TimeSpan.FromMinutes(30), await firstSleep.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal(1, source.CatalogCalls);
            Assert.Equal(1, source.Count("a"));
            source.Bodies["a"] = "Refreshed by the startup worker";
            source.Advance(TimeSpan.FromMinutes(30));
            wake.SetResult();
            await secondSleep.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, source.CatalogCalls);
            Assert.Equal(2, source.Count("a"));
            Assert.Contains("Refreshed by the startup worker", cache.GetPage("a", "reader").Blocks.GetRawText());
        }
        finally { stop.Cancel(); await worker.WaitAsync(TimeSpan.FromSeconds(10)); }
    }

    [Fact]
    public async Task ShutdownCancelsActiveFetchesAndDrainsWorkerWaitingForConcurrencySlots()
    {
        var source = new FakeWiki { Ids = new[] { "a", "b", "c", "d", "e", "f" } };
        using var stop = new CancellationTokenSource();
        var fourStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        var cache = new WikiCache(async (path, token) =>
        {
            if (path == "/wiki") return await source.Fetch(path);
            if (Interlocked.Increment(ref started) == 4) fourStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("Fetch should have been canceled");
        }, () => source.Now);
        var worker = cache.RunAsync(stop.Token);
        try { await fourStarted.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        finally { stop.Cancel(); await worker.WaitAsync(TimeSpan.FromSeconds(10)); }
        Assert.Equal(4, started);
        Assert.False(cache.Search("").Indexing);
        Assert.Null(cache.Search("").Error);
    }

    private sealed class FakeWiki
    {
        private long _ticks = new DateTime(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc).Ticks;
        private readonly ConcurrentDictionary<string, int> _calls = new();
        internal readonly HashSet<string> Fail = new();
        internal readonly ConcurrentDictionary<string, string> Bodies = new();
        internal string[] Ids = { "a", "b" };
        internal Func<string, Task>? BeforeFetch;
        internal WikiCache Cache { get; }
        internal int CatalogCalls => Count("catalog");
        internal DateTime Now => new(Interlocked.Read(ref _ticks), DateTimeKind.Utc);
        internal int Count(string key) => _calls.TryGetValue(key, out int count) ? count : 0;
        internal void Advance(TimeSpan elapsed) => Interlocked.Add(ref _ticks, elapsed.Ticks);

        internal FakeWiki()
        {
            Bodies["a"] = "Restores health and mana";
            Bodies["b"] = "Alchemy recipes restore mana";
            Cache = new WikiCache(Fetch, () => new DateTime(Interlocked.Read(ref _ticks), DateTimeKind.Utc));
        }

        internal async Task<string> Fetch(string path)
        {
            string id = path == "/wiki" ? "catalog" : path.Substring(path.IndexOf('=') + 1);
            _calls.AddOrUpdate(id, 1, (_, count) => count + 1);
            if (BeforeFetch != null) await BeforeFetch(id);
            if (Fail.Contains(id)) throw new InvalidOperationException("Simulated upstream outage");
            if (id == "catalog")
            {
                var items = new JArray();
                foreach (string page in Ids) items.Add(new JObject { ["id"] = page, ["title"] = page == "a" ? "Buff Potions" : "Alchemy", ["slug"] = page });
                var data = new JObject { ["props"] = new JObject { ["pageProps"] = new JObject { ["allNavigationItems"] = items } } };
                return "<script id=\"__NEXT_DATA__\" type=\"application/json\">" + data.ToString(Newtonsoft.Json.Formatting.None) + "</script>";
            }
            return new JObject
            {
                ["block"] = new JObject
                {
                    [id] = new JObject { ["value"] = new JObject { ["type"] = "page", ["content"] = new JArray("body") } },
                    ["body"] = new JObject { ["value"] = new JObject { ["type"] = "text", ["properties"] = new JObject { ["title"] = new JArray { new JArray(Bodies[id]) } } } }
                }
            }.ToString();
        }
    }
}
