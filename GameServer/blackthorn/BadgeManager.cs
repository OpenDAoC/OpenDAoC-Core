using DOL.GS;
using System;
using System.Collections.Generic;
using System.Text;
using DOL.Database;
using DOL.GS.PacketHandler;
using System.Linq;

namespace Blackthorn.GS
{
    public class BadgeManager
    {
        /*
        public static List<object> BadgeRewards
        {

        };
        */


        public static bool HasBadge(GamePlayer player, string badgeKey)
        {
            if (player == null || player.Client == null || player.Client.Account == null)
                return false;

         /*   var existing = GameServer.Database.SelectObject<DbBadgeXAccount>(
                DB.Column(nameof(DbBadgeXAccount.AccountName)).IsEqualTo(player.Client.Account.Name) &
                DB.Column(nameof(DbBadgeXAccount.BadgeKey)).IsEqualTo(badgeKey)
            );*/
            var existing = player.Client.Account.Badges.FirstOrDefault(a => a.BadgeKey ==  badgeKey);

            return existing != null;
        }

        public static void AwardBadge(GamePlayer player, string badgeKey)
        {
            if (HasBadge(player, badgeKey))
                return;

            var badge = new DbBadgeXAccount
            {
                AccountName = player.Client.Account.Name,
                BadgeKey = badgeKey,
                DateAwarded = DateTime.UtcNow
            };


            GameServer.Database.AddObject(badge);
            player.Out.SendMessage($"You have earned the badge: {badgeKey}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        public static void SyncBadges()
        {
            foreach (var reward in Rewards)
            {
                var existing = GameServer.Database.SelectObject<DbBadge>(DB.Column(nameof(DbBadge.Key)).IsEqualTo(reward.BadgeRewardKey));
                if (existing == null)
                {
                    var newBadge = new DbBadge
                    {
                        Key = reward.BadgeRewardKey,
                        Name = reward.BadgeRewardKey, // Default name to key
                        Description = "Badge earned by completing tasks."
                    };
                    GameServer.Database.AddObject(newBadge);
                }
            }
        }

        public static List<BadgeReward> Rewards = new List<BadgeReward>()
        {/*
            new BadgeReward()
            {
                BadgeRewardKey = $"King Kong",
                AchievementsToComplete = new Dictionary<string, int>()
                {
                    {  AchievementUtils.AchievementNames.Alb_Deathblows, 1 },
                    {  AchievementUtils.AchievementNames.Mid_Deathblows, 1 },
                    {  AchievementUtils.AchievementNames.Mid_Players_Killed, 1 },
                    {  AchievementUtils.AchievementNames.Legion_Kills, 1 },
                }
            }*/
        };

    }
    public class BadgeReward
    {
        //achievmenet x count
        public Dictionary<string, int> AchievementsToComplete
        {
            get;
            set;
        }
        public string BadgeRewardKey
        {
            get;
            set;
        }
        public long StartsAt
        {
            get;
            set;
        }
        public long EndsAt
        {
            get;
            set;
        }
    }
}
