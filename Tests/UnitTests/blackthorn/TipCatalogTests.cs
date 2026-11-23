using System.Text.Json;
using DOL.GS.Tips;

namespace Blackthorn.UnitTests;

public sealed class TipCatalogTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ServerCatalog_MatchesLauncherTipData()
    {
        string path = Path.Combine(FindRepoRoot(), "apps", "launcher", "src", "data", "tip_data.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));

        HashSet<int> launcherIds = new();
        foreach (JsonElement tip in doc.RootElement.EnumerateArray())
        {
            int id = tip.GetProperty("TipID").GetInt32();
            launcherIds.Add(id);

            Assert.True(TipCatalog.TryGet(id, out TipCatalog.Entry entry), $"Tip {id} is missing from TipCatalog.cs");
            Assert.Equal(tip.GetProperty("PlayerMinLevel").GetInt32(), entry.MinLevel);
            Assert.Equal(tip.GetProperty("PlayerMaxLevel").GetInt32(), entry.MaxLevel);
            Assert.Equal(tip.GetProperty("PlayerMinRealmRank").GetInt32(), entry.MinRealmRank);
            Assert.Equal(tip.GetProperty("PlayerMaxRealmRank").GetInt32(), entry.MaxRealmRank);
            Assert.Equal(tip.GetProperty("IsNewbieTip").GetBoolean(), entry.IsNewbieTip);

            int[] classIds = tip.GetProperty("ClassID").EnumerateArray().Select(c => c.GetInt32()).Where(c => c != 0).ToArray();
            Assert.Equal(classIds, entry.ClassIds ?? []);
        }

        Assert.Equal(launcherIds.OrderBy(id => id), TipCatalog.Tips.Keys.OrderBy(id => id));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EveryTriggeredTip_IsInTheCatalog()
    {
        foreach (var field in typeof(TipIds).GetFields())
        {
            int id = (int) field.GetValue(null)!;
            Assert.True(TipCatalog.TryGet(id, out _), $"TipIds.{field.Name} ({id}) has no tip");
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ClassTips_EachNameTheirOwnClass()
    {
        HashSet<int> classes = new();
        for (int id = TipIds.FirstClassTip; id <= TipIds.LastClassTip; id++)
        {
            Assert.True(TipCatalog.TryGet(id, out TipCatalog.Entry entry));
            Assert.NotNull(entry.ClassIds);
            Assert.Single(entry.ClassIds!);
            Assert.True(classes.Add(entry.ClassIds![0]), $"Class tip {id} repeats class {entry.ClassIds[0]}");
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SeenTips_RoundTripThroughTheAccountParam()
    {
        HashSet<int> seen = TipService.ParseSeen(" 3, 1,junk,,119 ");
        Assert.Equal(new[] { 1, 3, 119 }, seen.OrderBy(id => id));
        Assert.Equal("1,3,119", TipService.FormatSeen(seen));
        Assert.Empty(TipService.ParseSeen(null));
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "apps", "launcher", "src", "data", "tip_data.json")) &&
                File.Exists(Path.Combine(directory.FullName, "Tests", "UnitTests", "blackthorn", "Blackthorn.UnitTests.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root from test output directory.");
    }
}
