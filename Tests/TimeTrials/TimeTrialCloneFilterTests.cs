using DOL.GS;

namespace Blackthorn.UnitTests;

public class TimeTrialCloneFilterTests
{
    [Theory]
    [InlineData("Blackthorn.GS.NPCArea_ZonePoint", true)]
    [InlineData("Blackthorn.GS.NPCArea_ZonePoint_DF", true)]
    [InlineData("Blackthorn.GS.NPCArea_ZonePoint_ThidCK", true)]
    [InlineData("Blackthorn.GS.ZonePointTarget", true)]
    [InlineData("DOL.GS.GameNPC", false)]
    [InlineData("Blackthorn.GS.NPCArea", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ZonePointAreasAndTargetsAreNotCloned(string classType, bool isZonePoint) =>
        Assert.Equal(isZonePoint, TimeTrialInstance.IsZonePointObject(classType));
}
