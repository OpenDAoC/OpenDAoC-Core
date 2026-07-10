using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class FrontierPortalServiceTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void IsPrimaryZone_IncludesBothFrontierZoneIdVariants()
    {
        WithPortalState(
            albPrimary: true,
            albSecondary: true,
            midPrimary: true,
            midSecondary: true,
            hibPrimary: true,
            hibSecondary: true,
            () =>
            {
                Assert.True(FrontierPortalService.IsPrimaryZone(CreateZone(15)));
                Assert.True(FrontierPortalService.IsPrimaryZone(CreateZone(178)));
                Assert.True(FrontierPortalService.IsPrimaryZone(CreateZone(115)));
                Assert.True(FrontierPortalService.IsPrimaryZone(CreateZone(167)));
                Assert.True(FrontierPortalService.IsPrimaryZone(CreateZone(171)));
                Assert.True(FrontierPortalService.IsPrimaryZone(CreateZone(214)));
            });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void IsSecondaryZone_IncludesPrimaryAndSecondaryVariantsWhenSecondaryPortalIsActive()
    {
        WithPortalState(
            albPrimary: false,
            albSecondary: true,
            midPrimary: false,
            midSecondary: true,
            hibPrimary: false,
            hibSecondary: true,
            () =>
            {
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(15)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(178)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(14)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(177)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(115)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(167)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(113)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(168)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(171)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(214)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(172)));
                Assert.True(FrontierPortalService.IsSecondaryZone(CreateZone(212)));
            });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void IsPortalGuardActiveZone_UsesSharedZoneMappings()
    {
        WithPortalState(
            albPrimary: true,
            albSecondary: true,
            midPrimary: true,
            midSecondary: true,
            hibPrimary: true,
            hibSecondary: true,
            () =>
            {
                Assert.True(FrontierPortalService.IsPortalGuardActiveZone(178, eRealm.Albion));
                Assert.True(FrontierPortalService.IsPortalGuardActiveZone(167, eRealm.Midgard));
                Assert.True(FrontierPortalService.IsPortalGuardActiveZone(214, eRealm.Hibernia));
            });

        WithPortalState(
            albPrimary: false,
            albSecondary: true,
            midPrimary: false,
            midSecondary: true,
            hibPrimary: false,
            hibSecondary: true,
            () =>
            {
                Assert.True(FrontierPortalService.IsPortalGuardActiveZone(177, eRealm.Albion));
                Assert.True(FrontierPortalService.IsPortalGuardActiveZone(168, eRealm.Midgard));
                Assert.True(FrontierPortalService.IsPortalGuardActiveZone(212, eRealm.Hibernia));
            });
    }

    private static Zone CreateZone(ushort id)
    {
        return new Zone(
            region: null,
            id,
            desc: $"zone {id}",
            xoff: 0,
            yoff: 0,
            width: 1,
            height: 1,
            zoneskinID: id,
            isDivingEnabled: false,
            waterlevel: 0,
            islava: false,
            xpBonus: 0,
            rpBonus: 0,
            bpBonus: 0,
            coinBonus: 0,
            realm: 0,
            inGame: true);
    }

    private static void WithPortalState(
        bool albPrimary,
        bool albSecondary,
        bool midPrimary,
        bool midSecondary,
        bool hibPrimary,
        bool hibSecondary,
        Action action)
    {
        bool originalAlbPrimary = FrontierPortalService.AlbPrimaryActive;
        bool originalAlbSecondary = FrontierPortalService.AlbSecondaryActive;
        bool originalMidPrimary = FrontierPortalService.MidPrimaryActive;
        bool originalMidSecondary = FrontierPortalService.MidSecondaryActive;
        bool originalHibPrimary = FrontierPortalService.HibPrimaryActive;
        bool originalHibSecondary = FrontierPortalService.HibSecondaryActive;

        try
        {
            FrontierPortalService.AlbPrimaryActive = albPrimary;
            FrontierPortalService.AlbSecondaryActive = albSecondary;
            FrontierPortalService.MidPrimaryActive = midPrimary;
            FrontierPortalService.MidSecondaryActive = midSecondary;
            FrontierPortalService.HibPrimaryActive = hibPrimary;
            FrontierPortalService.HibSecondaryActive = hibSecondary;

            action();
        }
        finally
        {
            FrontierPortalService.AlbPrimaryActive = originalAlbPrimary;
            FrontierPortalService.AlbSecondaryActive = originalAlbSecondary;
            FrontierPortalService.MidPrimaryActive = originalMidPrimary;
            FrontierPortalService.MidSecondaryActive = originalMidSecondary;
            FrontierPortalService.HibPrimaryActive = originalHibPrimary;
            FrontierPortalService.HibSecondaryActive = originalHibSecondary;
        }
    }
}
