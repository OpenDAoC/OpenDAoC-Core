using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.GameEvents;

namespace Blackthorn.UnitTests;

public sealed class StartupLocationsTests
{
    [Theory]
    [InlineData(eRace.Sylvan, eCharacterClass.Naturalist, eRealm.Hibernia, ERegion.HiberniaMainland, 294773, 641657, 4848, 2071)]
    [InlineData(eRace.HalfOgre, eCharacterClass.Mage, eRealm.Albion, ERegion.AlbionMainland, 497587, 587632, 2308, 2405)]
    public void StarterSpawnsAndBindsOnTheFloor(eRace race, eCharacterClass characterClass, eRealm realm,
        ERegion region, int x, int y, int z, int heading)
    {
        Assert.True(StartupLocations.InitLocationTables());
        DbCoreCharacter character = new()
        {
            Race = (int)race,
            Class = (int)characterClass,
            Realm = (int)realm,
            Region = (int)region,
        };

        StartupLocations.CharacterCreation(DatabaseEvent.CharacterCreated, null!, new CharacterEventArgs(character, null!));

        Assert.Equal(((int)region, x, y, z, heading), (character.Region, character.Xpos, character.Ypos, character.Zpos, character.Direction));
        Assert.Equal((character.Region, character.Xpos, character.Ypos, character.Zpos, character.Direction),
            (character.BindRegion, character.BindXpos, character.BindYpos, character.BindZpos, character.BindHeading));
    }
}
