using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Turns the cached standing state into the shape the commands and the launcher read. Kept apart
    /// from the service so the mutation surface stays about mutations.
    /// </summary>
    public static class RealmStandingStatusBuilder
    {
        /// <param name="includePointTotals">
        /// Staff only. A player facing build never carries a raw point total; it carries the
        /// progress percentage and the overflow band instead.
        /// </param>
        public static RealmStandingStatusDto Build(string accountName, GamePlayer player = null, bool includePointTotals = false)
        {
            RealmStandingState state = RealmStandingService.GetState(accountName);
            StandingRolloverSettings settings = RealmStandingService.Settings;

            RealmStandingStatusDto status = new()
            {
                enabled = RealmStandingService.IsEnabled,
                accountName = state?.AccountName ?? RealmStandingService.NormalizeAccountName(accountName),
                characterRealm = player == null ? 0 : (int)player.Realm,
                qualifyDays = settings.QualifyDays,
                dailyCap = player == null ? settings.DailyCap : RealmStandingService.GetSettingsForRealm(player.Realm).DailyCap,
                unswornMaxRank = settings.UnswornMaxRank,
                maxRank = settings.MaxRank,

                // Defaults for the standing an account holds before its rows are read, so a state
                // that never loaded still describes a neutral account rather than an unnamed
                // standing with no realm wait and no right to choose its own bonuses.
                mode = (int)EStandingMode.Neutral,
                modeName = RealmStandingPolicy.GetModeName(EStandingMode.Neutral),
                canChooseBonuses = true,
                neutralRvrTimerMinutes = Properties.REALM_SWITCH_RVR_TIMER_MINUTES,
                flexibleRvrTimerMinutes = Properties.REALM_STANDING_FLEXIBLE_RVR_TIMER_MINUTES,
                modeCooldownDays = Properties.REALM_STANDING_MODE_COOLDOWN_DAYS,
                rvrTimerMinutes = Properties.REALM_SWITCH_RVR_TIMER_MINUTES
            };

            if (state == null)
                return status;

            status.swornRealm = state.SwornRealm;
            status.swornRealmName = state.SwornRealm == 0 ? null : GlobalConstants.RealmToName((eRealm)state.SwornRealm);
            status.swornAt = AsNullable(state.Account?.SwornAt);
            status.canSwearAgainAt = AsNullable(state.Account?.CanSwearAgainAt);

            EStandingMode mode = state.Mode;
            status.mode = (int)mode;
            status.modeName = RealmStandingPolicy.GetModeName(mode);
            status.canChangeModeAt = AsNullable(state.Account?.CanChangeModeAt);
            status.canChooseBonuses = mode != EStandingMode.Flexible;
            status.rvrTimerMinutes = mode == EStandingMode.Flexible
                ? status.flexibleRvrTimerMinutes
                : status.neutralRvrTimerMinutes;
            EStandingOverflowTier overflowTier = RealmStandingPolicy.GetOverflowTier(state.OverflowPoints);

            status.overflowPoints = includePointTotals ? state.OverflowPoints : null;
            status.overflowRealm = state.OverflowRealm;
            status.overflowTier = (int)overflowTier;
            status.overflowLabel = RealmStandingPolicy.GetOverflowLabel(overflowTier);
            status.overflowDescription = RealmStandingPolicy.GetOverflowDescription(overflowTier);
            status.pendingPoints = includePointTotals ? state.PendingPoints : null;
            status.earnDayStreak = state.EarnDayStreak;
            status.todayPoints = includePointTotals ? GetTodayPoints(state) : null;

            for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
                status.realms.Add(BuildRealm(state, realm, settings, includePointTotals));

            return status;
        }

        private static RealmStandingRealmDto BuildRealm(RealmStandingState state, int realm, in StandingRolloverSettings settings, bool includePointTotals)
        {
            int rank = state.GetRank(realm);
            int points = state.GetStandingPoints(realm);
            int maxReachableRank = RealmStandingPolicy.GetMaxReachableRank(state.SwornRealm, realm, settings);
            int nextRank = rank < maxReachableRank ? rank + 1 : 0;
            int currentRankPoints = RealmStandingCatalog.GetThreshold(rank);
            int nextRankPoints = nextRank == 0 ? 0 : RealmStandingCatalog.GetThreshold(nextRank);
            double relicFactor = RelicMgr.GetStandingFactor((eRealm)realm);

            RealmStandingRealmDto dto = new()
            {
                realm = realm,
                realmName = GlobalConstants.RealmToName((eRealm)realm),
                rank = rank,
                rankName = RealmStandingCatalog.GetRankName(rank),
                standingPoints = includePointTotals ? points : null,
                maxReachableRank = maxReachableRank,
                nextRank = nextRank,
                nextRankPoints = includePointTotals ? nextRankPoints : null,
                pointsToNextRank = includePointTotals ? Math.Max(0, nextRankPoints - points) : null,
                progressPercent = RealmStandingPolicy.GetRankProgressPercent(points, currentRankPoints, nextRankPoints),
                todayActions = GetTodayRow(state, realm)?.Actions ?? 0,
                pendingDecision = state.HasPendingDecision(realm),
                isSworn = state.SwornRealm == realm,
                dailyCap = RealmStandingService.GetSettingsForRealm((eRealm)realm).DailyCap,
                relicFactor = relicFactor
            };

            for (int currentRank = 1; currentRank <= RealmStandingCatalog.MaxRank; currentRank++)
                dto.ranks.Add(BuildRank(state, realm, currentRank, rank, relicFactor, includePointTotals));

            return dto;
        }

        private static RealmStandingRankDto BuildRank(RealmStandingState state, int realm, int rank, int earnedRank, double relicFactor, bool includePointTotals)
        {
            EStandingBonus chosen = state.GetChoice(realm, rank);
            bool hasCredit = state.HasChangeCredit(realm, rank);

            RealmStandingRankDto dto = new()
            {
                rank = rank,
                name = RealmStandingCatalog.GetRankName(rank),
                cumulativePoints = includePointTotals ? RealmStandingCatalog.GetThreshold(rank) : null,
                earned = rank <= earnedRank,
                chosenBonusId = (int)chosen,
                chosenBonus = chosen == EStandingBonus.None ? null : RealmStandingCatalog.GetBonusName(chosen),
                changeCost = RealmStandingCatalog.GetChoiceChangeCost(rank),
                changeCredit = hasCredit,
                canBuyChange = !hasCredit
                    && !state.IsFlexible
                    && chosen != EStandingBonus.None
                    && rank <= earnedRank
                    && RealmStandingCatalog.GetChoiceChangeCost(rank) > 0
            };

            IReadOnlyList<StandingBonusGrant> automatic = RealmStandingCatalog.GetAutomatic(rank);
            for (int index = 0; index < automatic.Count; index++)
                dto.automatic.Add(BuildBonus(automatic[index], rank, earnedRank, relicFactor));

            IReadOnlyList<StandingBonusGrant> choices = RealmStandingCatalog.GetChoices(rank);
            for (int index = 0; index < choices.Count; index++)
                dto.choices.Add(BuildBonus(choices[index], rank, earnedRank, relicFactor));

            return dto;
        }

        /// <summary>
        /// Describes a grant both as the catalog offers it and as it currently stands for this
        /// player, so the launcher can show "5% (+2% per rank)" beside the 13% they actually have.
        /// What they have is written as the realm's relics make it.
        /// </summary>
        private static RealmStandingBonusDto BuildBonus(StandingBonusGrant grant, int grantRank, int earnedRank, double relicFactor)
        {
            bool held = grantRank <= earnedRank;
            double heldValue = held
                ? RealmStandingCatalog.GetRelicScaledValue(grant: grant, value: grant.GetValueAtRank(grantRank, earnedRank), relicFactor: relicFactor)
                : grant.BaseValue;

            return new RealmStandingBonusDto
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
                currentValue = heldValue,
                currentTier = held ? grant.GetTierAtRank(earnedRank) : 0,
                shortLabel = held
                    ? RealmStandingCatalog.GetShortLabel(grant, heldValue)
                    : RealmStandingCatalog.GetShortLabel(grant),
                implemented = RealmStandingCatalog.IsImplemented(grant.Bonus),
                description = held
                    ? RealmStandingCatalog.DescribeGrantAtRank(grant, grantRank, earnedRank, relicFactor)
                    : RealmStandingCatalog.DescribeGrant(grant)
            };
        }

        private static int GetTodayPoints(RealmStandingState state)
        {
            int total = 0;

            for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
                total += GetTodayRow(state, realm)?.Points ?? 0;

            return total;
        }

        /// <summary>The realm's row for the day in progress, or null when it has not earned today.</summary>
        private static DBRealmStandingDaily GetTodayRow(RealmStandingState state, int realm)
        {
            DBRealmStandingDaily row = state.GetTodayRow(realm);
            return row != null && row.EarnDay == RealmStandingService.GetCurrentDayKey() ? row : null;
        }

        private static DateTime? AsNullable(DateTime? value)
        {
            return value.HasValue && value.Value != default ? value : null;
        }
    }
}
