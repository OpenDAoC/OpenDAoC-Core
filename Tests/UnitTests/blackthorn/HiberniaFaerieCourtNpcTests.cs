using System;
using System.IO;
using Blackthorn.GS.NpcDirector;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class HiberniaFaerieCourtNpcTests
{
    private static string NpcPath(string fileName)
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "GameServer", "blackthorn", "director")))
            root = root.Parent;

        return Path.Combine(root?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."),
            "GameServer", "blackthorn", "director", "npc", "epic", "encounters", fileName);
    }

    [Theory]
    [InlineData("epic-hibernia-faerie-court-adviser.npc.xml", "epic-hibernia-faerie-court-adviser", "Adviser", "387", "Crush", "503360")]
    [InlineData("epic-hibernia-faerie-court-jester.npc.xml", "epic-hibernia-faerie-court-jester", "Jester", "387", "Slash", "503560")]
    [InlineData("epic-hibernia-faerie-court-maiden.npc.xml", "epic-hibernia-faerie-court-maiden", "Faerie Maiden", "389", "Thrust", "503760")]
    public void LoadsEachCursedForestCourtMember(string fileName, string id, string name, string model, string damageType, string x)
    {
        NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(NpcPath(fileName));

        Assert.Equal(id, definition.Id);
        Assert.Equal(name, definition.Name);
        Assert.Equal(55, definition.Level);
        Assert.Equal(ushort.Parse(model), definition.Model);
        Assert.Equal(Enum.Parse<eDamageType>(damageType), definition.MeleeDamageType);
        Assert.Equal(81, definition.FactionId);
        Assert.True(definition.FactionSpecified);
        Assert.Equal((ushort)6, definition.BodyType);
        Assert.True(definition.BodyTypeSpecified);
        Assert.True(definition.Social);
        Assert.False(definition.Passive);
        Assert.Equal((ushort)241, definition.Spawn!.RegionId);
        Assert.Equal(int.Parse(x), definition.Spawn.X);
        Assert.Equal(508922, definition.Spawn.Y);
        Assert.Equal(4759, definition.Spawn.Z);
    }
}
