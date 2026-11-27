using System;
using System.Collections.Generic;
using System.Globalization;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS
{
    /// <summary>
    /// The additive kill XP bonuses (configured zone + enemy realm + keep) that apply to one
    /// player in their current zone, for both monster and player kills. The keep bonus is the
    /// highest one any member of their XP group in the same zone qualifies for.
    /// </summary>
    public readonly record struct ZoneXpBonusBreakdown(
        int ConfiguredZonePercent,
        int EnemyRealmPercent,
        int KeepPercent,
        string KeepTier,
        string KeepNames,
        string KeepQualifiedPlayer,
        bool KeepBonusSharedWithGroup)
    {
        public int TotalPercent => ConfiguredZonePercent + EnemyRealmPercent + KeepPercent;

        public string GetSourceSummary()
        {
            var sources = new List<string>();
            if (ConfiguredZonePercent > 0)
                sources.Add($"configured zone +{ConfiguredZonePercent}%");
            if (EnemyRealmPercent > 0)
                sources.Add($"enemy realm +{EnemyRealmPercent}%");
            if (KeepPercent > 0)
            {
                string groupText = KeepBonusSharedWithGroup
                    ? $"shared with your XP group; qualified by {KeepQualifiedPlayer}"
                    : "qualified by you";
                sources.Add($"{KeepTier.ToLowerInvariant()} +{KeepPercent}%: {KeepNames} ({groupText})");
            }
            return string.Join(", ", sources);
        }

        public static ZoneXpBonusBreakdown None => new(0, 0, 0, "None", "", "", false);
    }

    public class ZoneBonus
    {
        private const int ENEMY_REALM_XP_BONUS_PERCENT = 10;
        private const int GUILD_KEEP_XP_BONUS_PERCENT = 15;
        private const int ALLIANCE_KEEP_XP_BONUS_PERCENT = 10;
        private const int REALM_KEEP_XP_BONUS_PERCENT = 5;

        /// <summary>
        /// Gets the configured zone XP value without applying the retired active-zone multiplier.
        /// </summary>
        public static int GetXPBonus(Zone zone) => zone?.BonusExperience ?? 0;

        /// <summary>
        /// Gets the zone, enemy-realm and keep XP bonuses for the player's current zone.
        /// </summary>
        public static ZoneXpBonusBreakdown GetPlayerXPBreakdown(GamePlayer player)
        {
            Zone zone = player?.CurrentZone;
            if (player == null || zone == null)
                return ZoneXpBonusBreakdown.None;

            bool isFrontier = player.CurrentRegion?.IsFrontier == true && !zone.IsBG;
            int configuredZonePercent = Properties.ENABLE_ZONE_BONUSES ? Math.Max(0, zone.BonusExperience) : 0;
            int enemyRealmPercent = isFrontier && zone.Realm != eRealm.None && zone.Realm != player.Realm
                ? ENEMY_REALM_XP_BONUS_PERCENT
                : 0;

            ushort regionId = player.CurrentRegionID;
            bool allowRealmKeep = GameServer.Instance.Configuration.ServerType is EGameServerType.GST_Normal;

            List<GamePlayer> groupPlayers = player.Group?.GetPlayersInTheGroup();
            int candidateCount = groupPlayers?.Count ?? 1;

            int keepPercent = 0;
            AbstractGameKeep bestKeep = null;
            GamePlayer bestCandidate = null;

            // Zone-wide: one pass over the keeps; for each keep in this zone, check the (at most
            // eight) XP-group members who are also in this zone. Only the highest tier applies.
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetAllKeeps())
            {
                if (keep == null || keep.CurrentRegion?.ID != regionId || keep.CurrentZone?.ID != zone.ID)
                    continue;

                for (int i = 0; i < candidateCount; i++)
                {
                    GamePlayer candidate = groupPlayers != null ? groupPlayers[i] : player;
                    if (candidate == null
                        || candidate.CurrentRegionID != regionId
                        || candidate.CurrentZone?.ID != zone.ID)
                        continue;

                    int percent = GetKeepPercent(keep, candidate, allowRealmKeep);
                    if (percent <= keepPercent)
                        continue;

                    keepPercent = percent;
                    bestKeep = keep;
                    bestCandidate = candidate;
                }

                if (keepPercent == GUILD_KEEP_XP_BONUS_PERCENT)
                    break;
            }

            string keepTier = keepPercent switch
            {
                GUILD_KEEP_XP_BONUS_PERCENT => "Guild-owned keep",
                ALLIANCE_KEEP_XP_BONUS_PERCENT => "Alliance-owned keep",
                REALM_KEEP_XP_BONUS_PERCENT => "Realm-owned keep",
                _ => "None",
            };

            return new ZoneXpBonusBreakdown(
                configuredZonePercent,
                enemyRealmPercent,
                keepPercent,
                keepTier,
                bestKeep?.Name ?? "",
                bestCandidate?.Name ?? "",
                player.Group != null && keepPercent > 0);
        }

        private static int GetKeepPercent(AbstractGameKeep keep, GamePlayer candidate, bool allowRealmKeep)
        {
            Guild guild = candidate.Guild;
            if (guild != null && keep.Guild == guild)
                return GUILD_KEEP_XP_BONUS_PERCENT;

            if (guild?.alliance != null
                && keep.Guild?.alliance == guild.alliance
                && guild.alliance.Guilds.Contains(guild))
                return ALLIANCE_KEEP_XP_BONUS_PERCENT;

            if (allowRealmKeep && keep.Realm == candidate.Realm)
                return REALM_KEEP_XP_BONUS_PERCENT;

            return 0;
        }

        /// <summary>
        /// Gets the additive zone/enemy-realm/keep XP for a monster or player kill. This is the only
        /// place kill XP gets the configured zone bonus (GamePlayer.GainExperience skips it for kills).
        /// </summary>
        public static long GetPlayerXPBonusAmount(GamePlayer player, long baseXpReward, out ZoneXpBonusBreakdown breakdown)
        {
            breakdown = GetPlayerXPBreakdown(player);
            return (long)(baseXpReward * breakdown.TotalPercent / 100.0);
        }

        public static int GetRPBonus(Zone zone) => zone?.BonusRealmpoints ?? 0;

        public static int GetBPBonus(Zone zone) => zone?.BonusBountypoints ?? 0;

        public static int GetCoinBonus(Zone zone) => zone?.BonusCoin ?? 0;

        public static string GetBonusMessage(GamePlayer player, long bonusAmount, ZoneBonusType type)
        {
            NumberFormatInfo format = NumberFormatInfo.InvariantInfo;
            string bonusText = bonusAmount.ToString("N0", format);

            return type switch
            {
                ZoneBonusType.Xp => "You earned extra XP for adventuring in this zone!",
                ZoneBonusType.Rp => LanguageMgr.GetTranslation(player.Client.Account.Language, "ZoneBonus.AdditionalRP", bonusText),
                ZoneBonusType.Bp => LanguageMgr.GetTranslation(player.Client.Account.Language, "ZoneBonus.AdditionalBP", bonusText),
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
