using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using DOL.GS;
using Newtonsoft.Json.Linq;

// Synthetic, in-process comparison; excludes HTTP and response serialization.
// Run: dotnet run -c Release --project Tests/Benchmarks/WikiSearchBenchmark
const int PageCount = 129;
const int Iterations = 10000;
var pages = new List<WikiService.WikiPage>(PageCount);
var catalog = new JArray();
var records = new Dictionary<string, string>();
int characters = 0;
for (int i = 0; i < PageCount; i++)
{
    string id = i.ToString("D3");
    var text = new StringBuilder();
    for (int line = 0; line < 64; line++) text.Append("General realm information: crafting, equipment, combat, travel, health and mana. ");
    text.Append(" Unique feature needle").Append(id);
    pages.Add(new WikiService.WikiPage { Id = id, Title = "Guide " + id, Slug = id, Text = text.ToString() });
    characters += text.Length;
    catalog.Add(new JObject { ["id"] = id, ["title"] = "Guide " + id, ["slug"] = id });
    records[id] = new JObject { ["block"] = new JObject { [id] = new JObject { ["value"] = new JObject { ["type"] = "page", ["properties"] = new JObject { ["title"] = new JArray { new JArray(text.ToString()) } } } } } }.ToString();
}
string html = "<script id=\"__NEXT_DATA__\" type=\"application/json\">" +
    new JObject { ["props"] = new JObject { ["pageProps"] = new JObject { ["allNavigationItems"] = catalog } } }.ToString(Newtonsoft.Json.Formatting.None) + "</script>";
long before = GC.GetAllocatedBytesForCurrentThread();
var build = Stopwatch.StartNew();
var index = new WikiSearchIndex(pages);
build.Stop();
long buildBytes = GC.GetAllocatedBytesForCurrentThread() - before;
string[] queries = { "needle008", "needle064", "needle128", "doesnotexist" };
int count = 0;
for (int i = 0; i < 1000; i++) { count += FullScan(queries[i % queries.Length]); count += index.Find(queries[i % queries.Length], out _).Length; }
Console.WriteLine($"Synthetic corpus: {PageCount} pages, {characters:N0} text characters. HTTP/JSON response writing excluded.");
Console.WriteLine($"Index build: {build.Elapsed.TotalMilliseconds:F2} ms, {buildBytes:N0} bytes allocated (includes temporary build data).");
int sequence = 0;
Measure("Full scan (count only, conservative baseline)", () => FullScan(queries[sequence++ % queries.Length]));
sequence = 0;
Measure("Indexed substring search (including results)", () => index.Find(queries[sequence++ % queries.Length], out _).Length);
var now = DateTime.UtcNow;
var cache = new WikiCache(path => Task.FromResult(path == "/wiki" ? html : records[path.Substring(path.IndexOf('=') + 1)]), () => now);
await cache.RefreshIfDueAsync();
cache.Search("needle128");
cache.GetPage("128", "benchmark-reader");
Measure("Cached search", () => cache.Search("needle128").Results.Length);
Measure("Cached article lookup", () => cache.GetPage("128", "benchmark-reader").Links.Length);
index.Find("needle128", out int candidates);
Console.WriteLine($"Selective query checks {candidates}/{PageCount} page bodies. Consumer checksum: {count}.");

int FullScan(string query)
{
    int matches = 0;
    var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    foreach (var page in pages) if (WikiService.MatchRank(page, query, words) > 0) matches++;
    return matches;
}

void Measure(string name, Func<int> action)
{
    for (int i = 0; i < 1000; i++) count += action();
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    var clock = Stopwatch.StartNew();
    for (int i = 0; i < Iterations; i++) count += action();
    clock.Stop();
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    Console.WriteLine($"{name}: {clock.Elapsed.TotalMicroseconds / Iterations:F3} us/op, {allocated / (double)Iterations:F1} bytes/op.");
}
