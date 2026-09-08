using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    /// <summary>The account's realm standing, in the shape the launcher window renders.</summary>
    [APIRoute(APIMethod.GET, "/realm/standing", "Get realm standing state")]
    public class GetRealmStanding : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
            {
                taskCompletionSource.SetResult();
                return;
            }

            bool allowed = RealmStandingService.IsAllowedForPrivLevel(AccountPrivLevel);

            await c.Response.WriteAsJsonAsync(new
            {
                success = allowed,
                error = allowed ? null : "Realm standing is currently disabled.",
                standing = allowed ? RealmStandingStatusBuilder.Build(AccountName, Player) : null
            });

            taskCompletionSource.SetResult();
        }
    }

    /// <summary>The static rank and bonus table, so the launcher can render unearned ranks too.</summary>
    [APIRoute(APIMethod.GET, "/realm/standing/catalog", "Get the realm standing rank and bonus catalog")]
    public class GetRealmStandingCatalog : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
            {
                taskCompletionSource.SetResult();
                return;
            }

            if (!RealmStandingService.IsAllowedForPrivLevel(AccountPrivLevel))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Realm standing is currently disabled."
                });

                taskCompletionSource.SetResult();
                return;
            }

            List<object> ranks = new();

            for (int rank = 1; rank <= RealmStandingCatalog.MaxRank; rank++)
            {
                ranks.Add(new
                {
                    rank,
                    name = RealmStandingCatalog.GetRankName(rank),
                    cumulativePoints = RealmStandingCatalog.GetThreshold(rank),
                    changeCost = RealmStandingCatalog.GetChoiceChangeCost(rank),
                    automatic = Describe(RealmStandingCatalog.GetAutomatic(rank), rank),
                    choices = Describe(RealmStandingCatalog.GetChoices(rank), rank)
                });
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                maxRank = RealmStandingCatalog.MaxRank,
                unswornMaxRank = Properties.REALM_STANDING_UNSWORN_MAX_RANK,
                dailyCap = Properties.REALM_STANDING_DAILY_CAP,
                qualifyDays = Properties.REALM_STANDING_QUALIFY_DAYS,
                ranks
            });

            taskCompletionSource.SetResult();
        }

        private static List<RealmStandingBonusDto> Describe(IReadOnlyList<StandingBonusGrant> grants, int grantRank)
        {
            List<RealmStandingBonusDto> bonuses = new();

            for (int index = 0; index < grants.Count; index++)
            {
                StandingBonusGrant grant = grants[index];
                bonuses.Add(new RealmStandingBonusDto
                {
                    bonusId = (int)grant.Bonus,
                    bonus = grant.Bonus.ToString(),
                    name = RealmStandingCatalog.GetBonusName(grant.Bonus),
                    value = grant.BaseValue,
                    perRankStep = grant.PerRankStep,
                    maxValue = grant.MaxValue,
                    tierRanks = grant.TierRanks,
                    isSwitch = RealmStandingCatalog.IsSwitchBonus(grant.Bonus),
                    isScaling = grant.IsScaling,
                    isTiered = grant.IsTiered,
                    currentValue = grant.BaseValue,
                    currentTier = grant.GetTierAtRank(grantRank),
                    shortLabel = RealmStandingCatalog.GetShortLabel(grant),
                    implemented = RealmStandingCatalog.IsImplemented(grant.Bonus),
                    description = RealmStandingCatalog.DescribeGrant(grant)
                });
            }

            return bonuses;
        }
    }
}
