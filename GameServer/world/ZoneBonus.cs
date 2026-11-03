using System.Globalization;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS
{
    public class ZoneBonus
    {
        public static int GetXPBonus( Zone zone )
        {
            if (FrontierPortalService.IsPrimaryZone( zone ) || FrontierPortalService.IsSecondaryZone( zone ))
                return (int)(zone.BonusExperience * Properties.FRONTIER_DYNAMIC_ZONE_XPMODIFIER);
            
            return zone.BonusExperience;
        }

        public static int GetRPBonus( Zone zone )
        {
            return zone.BonusRealmpoints;
        }

        public static int GetBPBonus( Zone zone )
        {
            if (FrontierPortalService.IsPrimaryZone( zone ) || FrontierPortalService.IsSecondaryZone( zone ))
                return zone.BonusBountypoints + Properties.FRONTIER_DYNAMIC_ZONE_BPBONUS;
            
            return zone.BonusBountypoints;
        }

        public static int GetCoinBonus( Zone zone )
        {
            return zone.BonusCoin;
        }

        public static string GetBonusMessage(GamePlayer player, long bonusAmount, ZoneBonusType type)
        {
            NumberFormatInfo format = NumberFormatInfo.InvariantInfo;
            string bonusXP = bonusAmount.ToString("N0", format);

            return type switch
            {
                ZoneBonusType.Xp => "You earned extra XP for adventuring in this zone!",
                ZoneBonusType.Rp => LanguageMgr.GetTranslation(player.Client.Account.Language, "ZoneBonus.AdditionalRP", bonusXP),
                ZoneBonusType.Bp => LanguageMgr.GetTranslation(player.Client.Account.Language, "ZoneBonus.AdditionalBP", bonusXP),
                ZoneBonusType.Money => LanguageMgr.GetTranslation(player.Client.Account.Language, "ZoneBonus.AdditionalCoin"),
                _ => "No Bonus Type Found",
            };
        }
    }

    public enum ZoneBonusType
    {
        Xp = 0,
        Rp = 1,
        Bp = 2,
        Money = 3,
    }
}
