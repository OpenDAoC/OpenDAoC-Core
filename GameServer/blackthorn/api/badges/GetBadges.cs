using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/badges/get", "Get player badges", runOnGameLoop: true)]
    public class GetBadges : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
           
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null || player.Client == null || player.Client.Account == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            // Get all earned badges for this account
            //  var accountBadges = GameServer.Database.SelectObjects<DbBadgeXAccount>(
            //    DB.Column(nameof(DbBadgeXAccount.AccountName)).IsEqualTo(player.Client.Account.Name)
            // ).ToDictionary(b => b.BadgeKey, b => b);

            // Handle potential duplicate BadgeKey entries by taking the most recent
            var accountBadges = player.Client.Account.Badges
                .GroupBy(b => b.BadgeKey)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.DateAwarded).First());

            // Get all player achievements for progress calculation
            var accountAchievements = player.Client.Account.Achievements.ToList() ?? new List<DbAchievement>();
            var achievementLookup = accountAchievements
                .GroupBy(a => a.AchievementName)
                .ToDictionary(g => g.Key, g => g.First().Count);

            var result = new List<object>();

            // Iterate over ALL defined badge rewards (the source of truth for what badges exist)
            foreach (var reward in BadgeManager.Rewards)
            {
                // Check if earned
                bool earned = accountBadges.ContainsKey(reward.BadgeRewardKey);
                DateTime? dateAwarded = earned ? accountBadges[reward.BadgeRewardKey].DateAwarded : (DateTime?)null;

                // Build requirements progress
                var requirements = new List<object>();
                bool visible = true; // Could use this to hide secret badges if not earned

                if (reward.AchievementsToComplete != null)
                {
                    foreach (var kvp in reward.AchievementsToComplete)
                    {
                        string achName = kvp.Key;
                        int required = kvp.Value;
                        int current = achievementLookup.ContainsKey(achName) ? achievementLookup[achName] : 0;

                        requirements.Add(new
                        {
                            Name = achName,
                            Required = required,
                            Current = current,
                            Completed = current >= required
                        });
                    }
                }

                // Try to find DbBadge definition for nice name/description, or fallback to key
                var badgeDef = GameServer.Database.FindObjectByKey<DbBadge>(reward.BadgeRewardKey);
                
                result.Add(new
                {
                    Key = reward.BadgeRewardKey,
                    Name = badgeDef != null ? badgeDef.Name : reward.BadgeRewardKey,
                    Description = badgeDef != null ? badgeDef.Description : "No description available.",
                    Earned = earned,
                    DateAwarded = dateAwarded,
                    Requirements = requirements
                });
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                badges = result
            });
        }
    }
}
