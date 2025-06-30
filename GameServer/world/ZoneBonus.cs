using System.Globalization;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS
{
    public class ZoneBonus
    {
        public static int GetXPBonus(GamePlayer player)
        {
            if (FrontierPortalService.IsPrimaryZone(player.CurrentZone) || FrontierPortalService.IsSecondaryZone(player.CurrentZone))
                return (int)(player.CurrentZone.BonusExperience * Properties.FRONTIER_DYNAMIC_ZONE_XPMODIFIER);
            
            return player.CurrentZone.BonusExperience;
        }

        public static int GetRPBonus(GamePlayer player)
        {
            return player.CurrentZone.BonusRealmpoints;
        }

        public static int GetBPBonus(GamePlayer player)
        {
            if (FrontierPortalService.IsPrimaryZone(player.CurrentZone) || FrontierPortalService.IsSecondaryZone(player.CurrentZone))
                return player.CurrentZone.BonusBountypoints + Properties.FRONTIER_DYNAMIC_ZONE_BPBONUS;
            
            return player.CurrentZone.BonusBountypoints;
        }

        public static int GetCoinBonus(GamePlayer player)
        {
            return player.CurrentZone.BonusCoin;
        }

        public static string GetBonusMessage(GamePlayer player, long bonusAmount, ZoneBonusType type)
        {
            NumberFormatInfo format = NumberFormatInfo.InvariantInfo;
            string bonusXP = bonusAmount.ToString("N0", format);

            return type switch
            {
                ZoneBonusType.Xp => LanguageMgr.GetTranslation(player.Client.Account.Language, "ZoneBonus.AdditionalXP", bonusXP),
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
