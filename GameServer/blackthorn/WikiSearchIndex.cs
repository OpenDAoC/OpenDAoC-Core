using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS
{
    // Immutable substring index, built only when a complete wiki snapshot changes.
    // Packed UTF-16 grams avoid a string allocation per index key. Each posting is
    // a page bitmap: intersecting grams narrows substring searches before we verify
    // the original text. Short searches use one/two-character postings as well.
    internal sealed class WikiSearchIndex
    {
        private readonly WikiService.WikiPage[] _pages;
        private readonly Dictionary<ulong, ulong[]> _postings = new();
        private readonly int _bitmapWords;
        internal readonly WikiCache.SearchResult[] AllResults;

        internal WikiSearchIndex(ICollection<WikiService.WikiPage> pages)
        {
            _pages = new WikiService.WikiPage[pages.Count];
            pages.CopyTo(_pages, 0);
            Array.Sort(_pages, static (a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
            _bitmapWords = (_pages.Length + 63) / 64;
            AllResults = new WikiCache.SearchResult[_pages.Length];
            for (int page = 0; page < _pages.Length; page++)
            {
                AddText(_pages[page].Title, page);
                AddText(_pages[page].Text, page);
                AllResults[page] = Result(_pages[page], "", false);
            }
        }

        private void AddText(string text, int page)
        {
            string upper = text.ToUpperInvariant();
            for (int start = 0; start < upper.Length; start++)
                for (int length = 1; length <= 3 && start + length <= upper.Length; length++)
                {
                    ulong key = Gram(upper, start, length);
                    if (!_postings.TryGetValue(key, out var bits)) _postings[key] = bits = new ulong[_bitmapWords];
                    bits[page >> 6] |= 1UL << (page & 63);
                }
        }

        private static ulong Gram(string text, int start, int length)
        {
            ulong value = (ulong)length << 48;
            for (int i = 0; i < length; i++) value |= (ulong)text[start + i] << (16 * i);
            return value;
        }

        internal WikiCache.SearchResult[] Find(string query, out int examinedPages)
        {
            examinedPages = 0;
            if (query.Length == 0) return AllResults;
            if (_pages.Length == 0) return Array.Empty<WikiCache.SearchResult>();
            Span<ulong> candidates = _bitmapWords <= 64 ? stackalloc ulong[_bitmapWords] : new ulong[_bitmapWords];
            candidates.Fill(ulong.MaxValue);
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (string word in words)
            {
                string upper = word.ToUpperInvariant();
                int length = Math.Min(3, upper.Length);
                for (int start = 0; start <= upper.Length - length; start++)
                {
                    if (!_postings.TryGetValue(Gram(upper, start, length), out var bits)) return Array.Empty<WikiCache.SearchResult>();
                    ulong any = 0;
                    for (int i = 0; i < candidates.Length; i++) any |= candidates[i] &= bits[i];
                    if (any == 0) return Array.Empty<WikiCache.SearchResult>();
                }
            }
            List<WikiCache.SearchResult> exact = null, titles = null, bodies = null;
            for (int word = 0; word < candidates.Length; word++)
            {
                ulong bits = candidates[word];
                while (bits != 0)
                {
                    int pageIndex = (word << 6) + BitOperations.TrailingZeroCount(bits);
                    bits &= bits - 1;
                    if (pageIndex >= _pages.Length) continue;
                    var page = _pages[pageIndex];
                    examinedPages++;
                    int rank = WikiService.MatchRank(page, query, words);
                    if (rank == 3) (exact ??= new()).Add(Result(page, query, true));
                    else if (rank == 2) (titles ??= new()).Add(Result(page, query, true));
                    else if (rank == 1) (bodies ??= new()).Add(Result(page, query, false));
                }
            }
            // Documents were sorted at index build time; rank buckets retain title
            // order without sorting each search's results or allocating comparer work.
            var results = new WikiCache.SearchResult[(exact?.Count ?? 0) + (titles?.Count ?? 0) + (bodies?.Count ?? 0)];
            int offset = 0;
            Copy(exact);
            Copy(titles);
            Copy(bodies);
            return results;

            void Copy(List<WikiCache.SearchResult> bucket)
            {
                if (bucket == null) return;
                bucket.CopyTo(results, offset);
                offset += bucket.Count;
            }
        }

        private static WikiCache.SearchResult Result(WikiService.WikiPage page, string query, bool titleMatch)
        {
            int start = query.Length == 0 ? 0 : Math.Max(0, page.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) - 60);
            return new WikiCache.SearchResult(page.Id, page.Title, page.Slug, page.Text.Substring(start, Math.Min(200, page.Text.Length - start)), titleMatch);
        }
    }
}
