using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorClassIdTests
{
    [Fact]
    public void EveryQuestXmlUsesNumericClassIds()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest")))
            root = root.Parent;

        Assert.NotNull(root);
        string questDirectory = Path.Combine(root!.FullName, "GameServer", "blackthorn", "director", "quest");
        string[] files = Directory.GetFiles(questDirectory, "*.quest.xml", SearchOption.AllDirectories);

        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            XDocument document = XDocument.Load(file);
            Assert.All(
                document.Descendants().Attributes("class"),
                attribute => Assert.True(int.TryParse(attribute.Value, out _), $"{file} uses non-numeric class '{attribute.Value}'."));
            Assert.All(
                document.Descendants("class").Select(element => (string?)element.Attribute("value") ?? string.Empty),
                value => Assert.True(int.TryParse(value, out _), $"{file} uses non-numeric class '{value}'."));
            Assert.All(
                document.Descendants("class-any").SelectMany(element =>
                    ((string?)element.Attribute("value") ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)),
                value => Assert.True(int.TryParse(value, out _), $"{file} uses non-numeric class '{value}'."));
        }
    }
}
