using DOL.GS;
using Newtonsoft.Json.Linq;

namespace Blackthorn.UnitTests;

public class WikiServiceTests
{
    [Fact]
    public void IndexTraversesPageBodyTablesAndNestedBlocksButExcludesUnrelatedPages()
    {
        var record = JObject.Parse("""
        {"block":{
          "root":{"value":{"value":{"type":"page","properties":{"title":[["Alchemy"]]},"content":["body","table","child","missing"]},"role":"reader"}},
          "body":{"value":{"type":"text","properties":{"title":[["Mix buff potions",[["b"]]]]},"content":["nested"]}},
          "nested":{"value":{"type":"text","properties":{"title":[["Requires herbs"]]},"content":["body"]}},
          "table":{"value":{"type":"table_row","properties":{"column-a":[["Duration"]],"column-b":[["20 minutes"]]}}},
          "child":{"value":{"type":"page","properties":{"title":[["Child page"]]},"content":["childbody"]}},
          "childbody":{"value":{"type":"text","properties":{"title":[["Not part of parent"]]}}},
          "unrelated":{"value":{"type":"text","properties":{"title":[["Unrelated ancestor"]]}}}
        }}
        """);
        var page = WikiService.ParsePage("root", "Alchemy", "alchemy", record);
        Assert.Contains("Mix buff potions", page.Text);
        Assert.Contains("Requires herbs", page.Text);
        Assert.Contains("Duration", page.Text);
        Assert.Contains("20 minutes", page.Text);
        Assert.DoesNotContain("Not part of parent", page.Text);
        Assert.DoesNotContain("Unrelated ancestor", page.Text);
    }

    [Fact]
    public void TitleMatchesOutrankBodyMatchesRegardlessOfBodyFrequency()
    {
        var title = Page("Buff Potions", "Alchemy");
        var body = Page("Alchemy", string.Concat(System.Linq.Enumerable.Repeat("buff potions ", 100)));
        Assert.True(WikiService.MatchRank(title, "buff potions") > WikiService.MatchRank(body, "buff potions"));
        Assert.Equal(3, WikiService.MatchRank(title, "BUFF POTIONS"));
        Assert.Equal(0, WikiService.MatchRank(body, "missing"));
        Assert.Equal(1, WikiService.MatchRank(Page("Alchemy", "Restores health and mana"), "mana health"));
    }

    [Fact]
    public void MissingRootIsNotSilentlyIndexedAsAnEmptyPage()
    {
        Assert.Throws<System.InvalidOperationException>(() => WikiService.ParsePage("missing", "Title", "title", JObject.Parse("{\"block\":{}}")));
    }

    private static WikiService.WikiPage Page(string title, string text) => new() { Title = title, Text = text };
}
