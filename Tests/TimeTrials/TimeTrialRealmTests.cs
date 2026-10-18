using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class TimeTrialRealmTests
{
    [Fact]
    public void ExistingMidgardNisseRowIsOpenToEveryRealm()
    {
        TimeTrialDefinition nisse = TimeTrialDefinition.FromDatabase(new DbTimeTrialDefinition
        {
            DefinitionId = "midgard_nisses_lair_clear",
            Realm = (int)eRealm.Midgard,
            ObjectiveType = "kill_all_mobs",
            RulesetJson = "{}",
            Enabled = true
        });

        Assert.Equal(eRealm.None, nisse.Realm);
        Assert.True(nisse.IsOpenTo(eRealm.Albion));
        Assert.True(nisse.IsOpenTo(eRealm.Midgard));
        Assert.True(nisse.IsOpenTo(eRealm.Hibernia));
    }

    [Fact]
    public void RealmTrialsStayWithTheirRealm()
    {
        TimeTrialDefinition camp = TimeTrialDefinition.FromDatabase(new DbTimeTrialDefinition
        {
            DefinitionId = "albion_hold_the_camp",
            Realm = (int)eRealm.Albion,
            ObjectiveType = "wave_survival",
            RulesetJson = "{}",
            Enabled = true
        });

        Assert.True(camp.IsOpenTo(eRealm.Albion));
        Assert.False(camp.IsOpenTo(eRealm.Midgard));
        Assert.False(camp.IsOpenTo(eRealm.Hibernia));
    }
}
