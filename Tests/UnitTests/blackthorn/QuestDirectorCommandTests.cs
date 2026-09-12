using DOL.GS.Commands;
using System.Linq;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorCommandTests
{
    [Fact]
    public void ReloadResultUsesSeparatePacketSafeMessages()
    {
        string result = $"Loaded 84 definitions. | Skipped first file. | {new string('x', 3405)}";

        string[] messages = QuestDirectorCommandHandler.SplitResult(result).ToArray();

        Assert.Equal("Loaded 84 definitions.", messages[0]);
        Assert.Equal("Skipped first file.", messages[1]);
        Assert.Equal(5, messages.Length);
        Assert.All(messages, message => Assert.InRange(message.Length, 1, 1500));
        Assert.Equal(new string('x', 3405), string.Concat(messages.Skip(2)));
    }
}
