using System;
using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class WikiSearchIndexTests
{
    [Fact]
    public void IndexedSearchMatchesFullScanIncludingPartialWordsUnicodeAndRanking()
    {
        var pages = new List<WikiService.WikiPage>
        {
            Page("a", "Buff Potions", "Restores health and mana; recipe details."),
            Page("b", "Alchemy", "Buff potions restore endurance. Rúnar’s temple — relic rewards."),
            Page("c", "Long Buff Potions Guide", "High-level crafting instructions."),
            Page("d", "Runes", "RÚNAR relic-temple; Σίσυφος; \U00010428; İstanbul; ı ſ K ß"),
        };
        var index = new WikiSearchIndex(pages);
        foreach (string query in new[] { "", "a", "ma", "buff", "BUFF POTIONS", "poti", "mana health", "relic templ", "relic-temple", "rúnar", "σίσυφος", "\U00010400", "İstanbul", "I", "S", "K", "ß", "missing", "craft instructions" })
        {
            var expected = new List<(WikiService.WikiPage Page, int Rank)>();
            foreach (var page in pages)
            {
                int rank = query.Length == 0 ? 1 : WikiService.MatchRank(page, query);
                if (rank > 0) expected.Add((page, rank));
            }
            expected.Sort((a, b) => { int rank = b.Rank.CompareTo(a.Rank); return rank != 0 ? rank : string.Compare(a.Page.Title, b.Page.Title, StringComparison.OrdinalIgnoreCase); });
            var actual = index.Find(query, out _);
            Assert.Equal(expected.Count, actual.Length);
            for (int i = 0; i < actual.Length; i++)
            {
                Assert.Equal(expected[i].Page.Id, actual[i].Id);
                Assert.Equal(query.Length > 0 && expected[i].Rank >= 2, actual[i].TitleMatch);
            }
        }
    }

    [Fact]
    public void RareSubstringsOnlyInspectCandidatePagesAndRespectBitmapBoundaries()
    {
        var pages = new List<WikiService.WikiPage>();
        for (int i = 0; i < 257; i++) pages.Add(Page(i.ToString(), "Page " + i.ToString("D3"), "Common wiki instructions"));
        foreach (int i in new[] { 0, 63, 64, 127, 128, 256 })
            pages[i] = Page(i.ToString(), "Page " + i.ToString("D3"), "Unique needle" + i);
        var index = new WikiSearchIndex(pages);
        var matches = index.Find("needle", out int examined);
        Assert.Equal(6, matches.Length);
        Assert.Equal(6, examined);
        Assert.Single(index.Find("needle128", out examined));
        Assert.Equal(1, examined);
        Assert.Empty(index.Find("nonexistent", out examined));
        Assert.Equal(0, examined);
    }

    [Fact]
    public void IndexVerifiesGramOrderInsteadOfReturningFalseSubstringMatches()
    {
        var index = new WikiSearchIndex(new[] { Page("a", "Guide", "abc bcd cde"), Page("b", "Guide two", "abcde") });
        var matches = index.Find("abcde", out int examined);
        Assert.Equal(2, examined);
        Assert.Equal("b", Assert.Single(matches).Id);
    }

    private static WikiService.WikiPage Page(string id, string title, string text) => new() { Id = id, Title = title, Text = text, Slug = id };
}
