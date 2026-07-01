using System.Collections.Generic;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class DiscordPatchNotesServiceTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void FormatMessagesForPatchNotes_OrdersMessagesOldestFirst()
    {
        string json = "[{\"content\":\"Second\\nline\",\"embeds\":[],\"attachments\":[]},{\"content\":\"First\",\"embeds\":[],\"attachments\":[]}]";

        List<string> lines = DiscordPatchNotesService.FormatMessagesForPatchNotes(json);

        Assert.Equal(["First", "", "Second", "line"], lines);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FormatMessagesForPatchNotes_IncludesEmbedsAndAttachments()
    {
        string json = "[{\"content\":\"\",\"embeds\":[{\"title\":\"Title\",\"description\":\"Body\",\"fields\":[{\"name\":\"Field\",\"value\":\"Value\"}]}],\"attachments\":[{\"filename\":\"notes.txt\",\"url\":\"https://example.test/notes.txt\"}]}]";

        List<string> lines = DiscordPatchNotesService.FormatMessagesForPatchNotes(json);

        Assert.Equal(["Title", "Body", "Field", "Value", "notes.txt: https://example.test/notes.txt"], lines);
    }
}
