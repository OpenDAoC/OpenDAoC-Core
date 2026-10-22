using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    // One cache per server. Transport and clock are injected for deterministic
    // expiry, retry and concurrency tests without real HTTP or timer sleeps.
    internal sealed class WikiCache
    {
        internal const int SearchCacheLimit = 128;
        private readonly Func<string, CancellationToken, Task<string>> _fetch;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;
        private readonly Func<DateTime> _utcNow;
        private readonly object _stateGate = new();
        private readonly object _searchGate = new();
        private readonly object _viewsGate = new();
        private readonly Dictionary<string, PageRefresh> _refreshPages = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CachedSearch> _searches = new(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> _searchOrder = new();
        private readonly Dictionary<string, Dictionary<string, DateTime>> _views = new(StringComparer.OrdinalIgnoreCase);
        private Snapshot _snapshot = new(new Dictionary<string, WikiService.WikiPage>());
        private Snapshot _trendingSnapshot;
        private TrendingPage[] _trending = Array.Empty<TrendingPage>();
        private DateTime _trendingExpires;
        private DateTime _catalogDue;
        private int _catalogFailures;
        private DateTime _nextRefresh;
        private Task _refreshTask = Task.CompletedTask;
        private bool _refreshing;
        private int _loaded;
        private int _total;
        private string _error;

        internal WikiCache(Func<string, Task<string>> fetch, Func<DateTime> utcNow)
            : this((path, _) => fetch(path), utcNow) { }

        internal WikiCache(Func<string, CancellationToken, Task<string>> fetch, Func<DateTime> utcNow,
            Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            _fetch = fetch;
            _utcNow = utcNow;
            _delay = delay ?? ((duration, token) => Task.Delay(duration, token));
        }

        internal sealed record PageLink(string Id, string Title, string Slug);
        internal sealed record ArticleResponse(string Id, string Title, JsonElement Blocks, PageLink[] Links);
        internal sealed record SearchResult(string Id, string Title, string Slug, string Snippet, bool TitleMatch);
        internal sealed record TrendingPage(string Id, string Title, int Views);
        internal sealed record SearchResponse(SearchResult[] Results, TrendingPage[] Trending, bool Indexing, int Loaded, int Total, string Error);
        private sealed record CachedSearch(Snapshot Snapshot, DateTime Expires, SearchResult[] Results);

        private sealed class Snapshot
        {
            internal readonly Dictionary<string, WikiService.WikiPage> Pages;
            internal readonly Dictionary<string, ArticleResponse> Articles = new(StringComparer.OrdinalIgnoreCase);
            internal readonly SearchResult[] AllResults;
            internal readonly WikiSearchIndex Index;

            internal Snapshot(Dictionary<string, WikiService.WikiPage> pages)
            {
                // Published dictionaries/arrays are never mutated. Requests search
                // and serialize a captured snapshot without holding a shared lock.
                Pages = pages;
                var links = new PageLink[pages.Count];
                int index = 0;
                foreach (var page in pages.Values) links[index++] = new PageLink(page.Id, page.Title, page.Slug);
                foreach (var page in pages.Values)
                    Articles[page.Id] = new ArticleResponse(page.Id, page.Title, page.Blocks, links);
                Index = new WikiSearchIndex(pages.Values);
                AllResults = Index.AllResults;
            }
        }

        private sealed class PageRefresh
        {
            internal string Id;
            internal string Title;
            internal string Slug;
            internal WikiService.WikiPage Page;
            internal DateTime Due;
            internal int Failures;
        }

        // Coalesce concurrent requests into one background refresh. Catalog and
        // individual pages each have their own refresh and exponential retry clock.
        internal Task RefreshIfDueAsync(CancellationToken cancellationToken = default)
        {
            lock (_stateGate)
            {
                if (_refreshing) return _refreshTask;
                if (_utcNow() < _nextRefresh) return Task.CompletedTask;
                _refreshing = true;
                _loaded = 0;
                return _refreshTask = Task.Run(() => RefreshAsync(cancellationToken));
            }
        }

        // Started once by the server lifecycle, independently of player activity.
        internal async Task RunAsync(CancellationToken cancellationToken, Action<int, string> report = null)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    await RefreshIfDueAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    DateTime due;
                    string error;
                    lock (_stateGate) { due = _nextRefresh; error = _error; }
                    report?.Invoke(Volatile.Read(ref _snapshot).Pages.Count, error);
                    var delay = due - _utcNow();
                    await _delay(delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(1), cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        }

        private async Task RefreshAsync(CancellationToken cancellationToken)
        {
            using var concurrency = new SemaphoreSlim(4);
            var tasks = new List<Task>();
            try
            {
                var now = _utcNow();
                if (now >= _catalogDue)
                {
                    try
                    {
                        // Existing public website catalog, backed by its Notion cache.
                        string html = await _fetch("/wiki", cancellationToken);
                        var match = Regex.Match(html, "<script id=\"__NEXT_DATA__\" type=\"application/json\">(.*?)</script>", RegexOptions.Singleline, TimeSpan.FromSeconds(1));
                        var catalog = JObject.Parse(match.Groups[1].Value)["props"]?["pageProps"]?["allNavigationItems"] as JArray;
                        if (catalog == null || catalog.Count == 0) throw new InvalidOperationException("Wiki catalog unavailable.");
                        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var entry in catalog)
                        {
                            string id = WikiService.NormalizeId((string)entry["id"]);
                            active.Add(id);
                            if (!_refreshPages.TryGetValue(id, out var state))
                                _refreshPages[id] = state = new PageRefresh { Id = id };
                            string title = (string)entry["title"];
                            string slug = (string)entry["slug"];
                            if (state.Title != title || state.Slug != slug) state.Due = DateTime.MinValue;
                            state.Title = title;
                            state.Slug = slug;
                        }
                        var removed = new List<string>();
                        foreach (var id in _refreshPages.Keys) if (!active.Contains(id)) removed.Add(id);
                        foreach (string id in removed) _refreshPages.Remove(id);
                        _catalogFailures = 0;
                        _catalogDue = _utcNow().AddMinutes(30);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch { _catalogDue = _utcNow().Add(RetryDelay(++_catalogFailures)); }
                }

                var due = new List<PageRefresh>();
                foreach (var state in _refreshPages.Values) if (now >= state.Due) due.Add(state);
                lock (_stateGate) _total = due.Count;
                foreach (var state in due)
                {
                    await concurrency.WaitAsync(cancellationToken);
                    tasks.Add(LoadAsync(state));
                }
                await Task.WhenAll(tasks);

                var pages = new Dictionary<string, WikiService.WikiPage>(StringComparer.OrdinalIgnoreCase);
                int failures = 0;
                DateTime next = _catalogDue;
                foreach (var state in _refreshPages.Values)
                {
                    if (state.Page != null) pages[state.Id] = state.Page;
                    if (state.Failures > 0) failures++;
                    if (state.Due < next) next = state.Due;
                }
                var previous = Volatile.Read(ref _snapshot);
                bool changed = previous.Pages.Count != pages.Count;
                if (!changed)
                    foreach (var page in pages)
                        if (!previous.Pages.TryGetValue(page.Key, out var old) || !ReferenceEquals(old, page.Value)) { changed = true; break; }
                if (changed)
                {
                    Volatile.Write(ref _snapshot, new Snapshot(pages));
                    // Drop entries holding old snapshots, including removed pages.
                    lock (_searchGate) { _searches.Clear(); _searchOrder.Clear(); }
                }
                lock (_stateGate)
                {
                    _nextRefresh = next;
                    _error = _catalogFailures > 0 ? "Wiki catalog unavailable. Cached pages remain readable; retrying with backoff."
                        : failures > 0 ? $"{failures} pages could not be refreshed. Cached pages remain readable; retrying those pages with backoff." : null;
                }

                async Task LoadAsync(PageRefresh state)
                {
                    try
                    {
                        var record = JObject.Parse(await _fetch("/api/notion?requestPageId=" + state.Id, cancellationToken));
                        state.Page = WikiService.ParsePage(state.Id, state.Title, state.Slug, record);
                        state.Failures = 0;
                        state.Due = _utcNow().AddMinutes(30);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch { state.Due = _utcNow().Add(RetryDelay(++state.Failures)); }
                    finally
                    {
                        lock (_stateGate) _loaded++;
                        concurrency.Release();
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch
            {
                lock (_stateGate)
                {
                    _error = "Wiki refresh unavailable. Cached pages remain readable; retrying with backoff.";
                    _nextRefresh = _utcNow().Add(RetryDelay(++_catalogFailures));
                }
            }
            finally
            {
                // Drain all in-flight fetches before permitting another worker.
                try { await Task.WhenAll(tasks); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
                lock (_stateGate) _refreshing = false;
            }
        }

        private static TimeSpan RetryDelay(int failures) => TimeSpan.FromMinutes(Math.Min(30, 1 << Math.Min(Math.Max(failures - 1, 0), 5)));

        internal SearchResponse Search(string query)
        {
            query = (query ?? "").Trim();
            if (query.Length > 160) query = query.Substring(0, 160);
            var snapshot = Volatile.Read(ref _snapshot);
            var now = _utcNow();
            SearchResult[] results = snapshot.AllResults;
            if (query.Length > 0)
            {
                CachedSearch cached;
                lock (_searchGate) _searches.TryGetValue(query, out cached);
                if (cached != null && ReferenceEquals(cached.Snapshot, snapshot) && now < cached.Expires) results = cached.Results;
                else
                {
                    // Body scans and sorting never hold a shared lock.
                    results = snapshot.Index.Find(query, out _);
                    lock (_searchGate)
                    {
                        // A refresh may have published while the body scan ran.
                        if (ReferenceEquals(snapshot, Volatile.Read(ref _snapshot)))
                        {
                            if (!_searches.ContainsKey(query))
                            {
                                if (_searches.Count >= SearchCacheLimit) _searches.Remove(_searchOrder.Dequeue());
                                _searchOrder.Enqueue(query);
                            }
                            _searches[query] = new CachedSearch(snapshot, now.AddSeconds(30), results);
                        }
                    }
                }
            }
            var trending = GetTrending(snapshot, now);
            lock (_stateGate) return new SearchResponse(results, trending, _refreshing, _loaded, _total, _error);
        }

        private TrendingPage[] GetTrending(Snapshot snapshot, DateTime now)
        {
            lock (_viewsGate)
            {
                if (ReferenceEquals(_trendingSnapshot, snapshot) && now < _trendingExpires) return _trending;
                var popular = new List<TrendingPage>(snapshot.Pages.Count);
                var expired = new List<string>();
                var removed = new List<string>();
                var cutoff = now.AddHours(-24);
                foreach (var entry in _views)
                {
                    if (!snapshot.Pages.ContainsKey(entry.Key)) { removed.Add(entry.Key); continue; }
                    expired.Clear();
                    foreach (var view in entry.Value) if (view.Value < cutoff) expired.Add(view.Key);
                    foreach (string account in expired) entry.Value.Remove(account);
                    if (entry.Value.Count == 0) removed.Add(entry.Key);
                }
                foreach (string id in removed) _views.Remove(id);
                foreach (var page in snapshot.Pages.Values)
                    popular.Add(new TrendingPage(page.Id, page.Title, _views.TryGetValue(page.Id, out var views) ? views.Count : 0));
                popular.Sort((a, b) => { int rank = b.Views.CompareTo(a.Views); return rank != 0 ? rank : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase); });
                _trending = popular.GetRange(0, Math.Min(5, popular.Count)).ToArray();
                _trendingSnapshot = snapshot;
                _trendingExpires = now.AddSeconds(30);
                return _trending;
            }
        }

        internal ArticleResponse GetPage(string id, string account)
        {
            if (!Volatile.Read(ref _snapshot).Articles.TryGetValue(WikiService.NormalizeId(id), out var article)) return null;
            lock (_viewsGate)
            {
                if (!_views.TryGetValue(article.Id, out var views)) _views[article.Id] = views = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                views[account] = _utcNow();
            }
            return article;
        }

        internal int CachedSearchCount { get { lock (_searchGate) return _searches.Count; } }
    }
}
