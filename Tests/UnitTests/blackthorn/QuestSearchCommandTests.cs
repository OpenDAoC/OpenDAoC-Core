using System;
using System.IO;

namespace Blackthorn.UnitTests;

public sealed class QuestSearchCommandTests
{
    [Fact]
    public void SearchCommandForwardsQuestDirectorObjective()
    {
        string source = File.ReadAllText(Path.Combine(
            FindRepoRoot(), "GameServer", "commands", "playercommands", "QuestCommands.cs")).ReplaceLineEndings("\n");

        Assert.Contains(
            "if (QuestDirectorNpcBehaviorService.Progress(player, new QuestDirectorObjectiveSignal(\"use-command\", \"search\")))\n" +
            "\t\t\t\tsearched = true;",
            source,
            StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "GameServer.csproj")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
