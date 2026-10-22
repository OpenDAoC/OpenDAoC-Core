using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    // Uses the website's public, cached Notion data. No credentials or Notion calls
    // on the game loop. The /wiki Next.js bootstrap is the existing public catalog;
    // keep this adapter in one place if the website changes its catalog contract.
    internal static class WikiService
    {
        private static readonly HttpClient Http = new() { BaseAddress = new Uri("https://blackthorn-daoc.com"), Timeout = TimeSpan.FromSeconds(25) };
        private static readonly WikiCache Cache = new((path, token) => Http.GetStringAsync(path, token), () => DateTime.UtcNow);

        internal static Task RunAsync(CancellationToken token, Action<int, string> report) => Cache.RunAsync(token, report);

        internal static WikiCache.SearchResponse Search(string query) => Cache.Search(query);
        internal static WikiCache.ArticleResponse GetPage(string id, string account) => Cache.GetPage(id, account);

        internal sealed class WikiPage
        {
            public string Id { get; init; }
            public string Title { get; init; }
            public string Slug { get; init; }
            public System.Text.Json.JsonElement Blocks { get; init; }
            public string Text { get; init; }
        }

        internal static string NormalizeId(string id) => (id ?? "").Replace("-", "").ToLowerInvariant();

        internal static WikiPage ParsePage(string id, string title, string slug, JObject record)
        {
            var blocks = new Dictionary<string, JToken>(StringComparer.OrdinalIgnoreCase);
            if (record["block"] is JObject raw)
            {
                foreach (var property in raw.Properties())
                {
                    JToken block = property.Value;
                    // Both legacy {value:block} and current {value:{value:block,role}} records.
                    while (block?["value"] is JObject value) block = value;
                    if (block?["type"] == null || (bool?)block["alive"] == false) continue;
                    blocks[NormalizeId(property.Name)] = new JObject
                    {
                        ["type"] = block["type"], ["properties"] = block["properties"],
                        ["content"] = block["content"], ["format"] = block["format"]
                    };
                }
            }
            if (!blocks.ContainsKey(id)) throw new InvalidOperationException("Missing wiki page root.");
            var text = new StringBuilder();
            var visited = new HashSet<string>();
            Append(id);
            // Convert once during the background refresh, never on article reads.
            var json = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(JObject.FromObject(blocks).ToString(Newtonsoft.Json.Formatting.None));
            return new WikiPage { Id = id, Title = title, Slug = slug, Blocks = json, Text = text.ToString() };

            void Append(string blockId)
            {
                if (!visited.Add(blockId) || !blocks.TryGetValue(blockId, out var block)) return;
                if (blockId != id && (string)block["type"] == "page") return;
                if (block["properties"] is JObject properties)
                    foreach (var property in properties.Properties())
                        if (property.Value is JArray richText)
                            foreach (var segment in richText)
                                if (segment is JArray && segment[0]?.Type == JTokenType.String)
                                    text.Append((string)segment[0]).Append(' ');
                if (block["content"] is JArray children)
                    foreach (var child in children) Append(NormalizeId((string)child));
            }
        }

        // A title match always wins over a body-only match, even a very frequent one.
        internal static int MatchRank(WikiPage page, string query) => MatchRank(page, query, query.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        internal static int MatchRank(WikiPage page, string query, string[] words)
        {
            if (string.Equals(page.Title, query, StringComparison.OrdinalIgnoreCase)) return 3;
            if (page.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) return 2;

            foreach (string word in words)
                if (!page.Title.Contains(word, StringComparison.OrdinalIgnoreCase) && !page.Text.Contains(word, StringComparison.OrdinalIgnoreCase)) return 0;
            return words.Length > 0 ? 1 : 0;
        }

    }
}
