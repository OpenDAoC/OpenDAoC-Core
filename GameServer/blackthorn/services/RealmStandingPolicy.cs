using System;

namespace DOL.GS
{
    /// <summary>The account level parts of standing that the rollover mutates.</summary>
    public struct StandingAccountSnapshot
    {
        public int OverflowPoints;
        public int OverflowRealm;
        public int PendingPoints;
        public int EarnDayStreak;
        public int SwornRealm;
    }

    /// <summary>The per realm parts of standing that the rollover mutates.</summary>
    public struct StandingRealmSnapshot
    {
        public int StandingPoints;
        public int Rank;
        public bool PendingDecision;
    }

    /// <summary>Server tunables the rollover reads, passed in so the math stays testable.</summary>
    public readonly struct StandingRolloverSettings
    {
        public StandingRolloverSettings(int dailyCap, int qualifyDays, int maxRank, int unswornMaxRank)
        {
            DailyCap = Math.Max(1, dailyCap);
            QualifyDays = Math.Max(1, qualifyDays);
            MaxRank = Math.Clamp(maxRank, 1, RealmStandingCatalog.MaxRank);
            UnswornMaxRank = Math.Clamp(unswornMaxRank, 0, MaxRank);
        }

        public int DailyCap { get; }
        public int QualifyDays { get; }
        public int MaxRank { get; }
        public int UnswornMaxRank { get; }

        public static StandingRolloverSettings Default =>
            new StandingRolloverSettings(10, 3, RealmStandingCatalog.MaxRank, RealmStandingCatalog.UnswornMaxRank);
    }

    /// <summary>What to do about a machine holding oaths to more than one realm.</summary>
    public enum EStandingConflictAction
    {
        None,
        CreateWarning,
        UpdateWarning,
        Forsake
    }

    /// <summary>
    /// All realm standing decision math, with no database and no server state, so every rule can be
    /// exercised by a unit test.
    /// </summary>
    public static class RealmStandingPolicy
    {
        /// <summary>
        /// Resolves the standing day containing the given moment. Uses a fixed UTC offset rather
        /// than a time zone so the boundary does not move with daylight saving.
        /// </summary>
        /// <param name="utcNow">Current UTC time.</param>
        /// <param name="rolloverHour">Local hour of day the standing day closes, 0-23.</param>
        /// <param name="utcOffsetHours">Fixed offset from UTC that defines local.</param>
        /// <returns>The UTC start of the day, and its yyyyMMdd local key.</returns>
        public static (DateTime StartUtc, int DayKey) GetStandingDay(DateTime utcNow, int rolloverHour, int utcOffsetHours)
        {
            if (rolloverHour < 0 || rolloverHour > 23)
                rolloverHour = 2;

            DateTime localNow = utcNow.AddHours(utcOffsetHours);
            DateTime localBoundary = localNow.Date.AddHours(rolloverHour);

            if (localNow < localBoundary)
                localBoundary = localBoundary.AddDays(-1);

            int dayKey = (localBoundary.Year * 10000) + (localBoundary.Month * 100) + localBoundary.Day;
            return (localBoundary.AddHours(-utcOffsetHours), dayKey);
        }

        /// <summary>
        /// Whether an earning day has already been banked and must not be applied again.
        ///
        /// The nightly pass records the last day it applied on the account and refuses anything at
        /// or below it, which is what makes a restart or a double tick harmless. A staff forced
        /// rollover records nothing and always applies, because its purpose is to replay the day
        /// still in progress as many times as testing needs; it deletes the rows it consumes, so
        /// there is nothing left for the nightly pass to pick up a second time.
        /// </summary>
        public static bool IsEarnDayAlreadyApplied(bool forced, int earnDay, int lastRolloverDay)
        {
            return !forced && earnDay <= lastRolloverDay;
        }

        /// <summary>
        /// Applies one closed earning day. Points bank until the account has earned on enough days
        /// in a row for the same realm; after that every earning day flushes immediately. Earning
        /// for a different realm discards the bank and the streak, as designed.
        /// </summary>
        /// <returns>How many points actually reached the standing score.</returns>
        public static int ApplyEarnDay(
            ref StandingAccountSnapshot account,
            ref StandingRealmSnapshot realmRow,
            int realm,
            int earnedPoints,
            in StandingRolloverSettings settings)
        {
            if (earnedPoints <= 0)
                return 0;

            if (account.OverflowRealm != realm)
            {
                account.OverflowPoints = 0;
                account.PendingPoints = 0;
                account.EarnDayStreak = 0;
                account.OverflowRealm = realm;
            }

            if (account.EarnDayStreak < settings.QualifyDays)
                account.EarnDayStreak++;

            if (account.EarnDayStreak < settings.QualifyDays)
            {
                account.PendingPoints += earnedPoints;
                return 0;
            }

            int pool = account.PendingPoints + earnedPoints;
            account.PendingPoints = 0;

            // Earning something but less than the cap pulls the shortfall back out of overflow.
            if (pool < settings.DailyCap && account.OverflowPoints > 0)
            {
                int draw = Math.Min(settings.DailyCap - pool, account.OverflowPoints);
                account.OverflowPoints -= draw;
                pool += draw;
            }

            int apply = Math.Min(settings.DailyCap, pool);
            account.OverflowPoints += pool - apply;

            return ApplyStanding(ref account, ref realmRow, realm, apply, settings);
        }

        /// <summary>
        /// Moves points onto a realm score. Every path that refuses points routes them to overflow
        /// instead of discarding them, so a frozen standing never costs a player progress.
        /// </summary>
        /// <returns>How many points were absorbed by the standing score.</returns>
        public static int ApplyStanding(
            ref StandingAccountSnapshot account,
            ref StandingRealmSnapshot realmRow,
            int realm,
            int points,
            in StandingRolloverSettings settings)
        {
            if (points <= 0)
                return 0;

            // An unresolved decision freezes the realm until the player spends it.
            if (realmRow.PendingDecision)
            {
                account.OverflowPoints += points;
                return 0;
            }

            int maxRank = account.SwornRealm == realm ? settings.MaxRank : settings.UnswornMaxRank;

            int ceiling = maxRank >= settings.MaxRank
                ? RealmStandingCatalog.GetThreshold(settings.MaxRank) + RealmStandingCatalog.GetTokenCost()
                : RealmStandingCatalog.GetThreshold(maxRank + 1);

            int absorbed = Math.Min(points, Math.Max(0, ceiling - realmRow.StandingPoints));
            account.OverflowPoints += points - absorbed;
            realmRow.StandingPoints += absorbed;

            if (realmRow.Rank == 0 && maxRank >= 1 && realmRow.StandingPoints >= RealmStandingCatalog.GetThreshold(1))
            {
                // Rank 0 to 1 is automatic, but the rank 1 bonus is still owed.
                realmRow.Rank = 1;
                realmRow.PendingDecision = true;
            }
            else if (realmRow.Rank < maxRank && realmRow.StandingPoints >= RealmStandingCatalog.GetThreshold(realmRow.Rank + 1))
            {
                // The rank does not move yet: the player may spend this on a re-pick instead.
                realmRow.PendingDecision = true;
            }
            else if (realmRow.Rank >= settings.MaxRank
                && realmRow.StandingPoints >= RealmStandingCatalog.GetThreshold(settings.MaxRank) + RealmStandingCatalog.GetTokenCost())
            {
                realmRow.PendingDecision = true;
            }

            return absorbed;
        }

        /// <summary>Highest rank this account may reach in the given realm right now.</summary>
        public static int GetMaxReachableRank(int swornRealm, int realm, in StandingRolloverSettings settings)
        {
            return swornRealm == realm ? settings.MaxRank : settings.UnswornMaxRank;
        }

        /// <summary>
        /// The score a realm keeps after an oath is broken. Clamped down to the unsworn ceiling so
        /// the player retains what they could have earned without ever swearing.
        /// </summary>
        public static int GetForsakenPoints(int standingPoints, in StandingRolloverSettings settings)
        {
            return Math.Min(standingPoints, RealmStandingCatalog.GetThreshold(settings.UnswornMaxRank));
        }

        /// <summary>Whether a character in the given realm may be played on this account.</summary>
        public static bool IsCharacterAllowed(bool isStaff, int swornRealm, int characterRealm)
        {
            return isStaff || swornRealm == 0 || swornRealm == characterRealm;
        }

        /// <summary>Forces the character select screen onto the sworn realm.</summary>
        public static eRealm ResolveSelectedRealm(bool isStaff, int swornRealm, eRealm selectedRealm)
        {
            if (isStaff || swornRealm == 0)
                return selectedRealm;

            return (eRealm)swornRealm;
        }

        /// <summary>Whether the owed decision may be spent on climbing to the next rank.</summary>
        public static bool CanAdvance(int rank, bool pendingDecision, int maxRank, out string reason)
        {
            if (!pendingDecision)
            {
                reason = "You have no realm standing decision to make right now.";
                return false;
            }

            if (rank >= maxRank)
            {
                reason = rank >= RealmStandingCatalog.MaxRank
                    ? "You are already at the highest realm standing rank. Change an earlier choice instead."
                    : "You must swear loyalty to this realm before you can rise any further. Change an earlier choice instead.";
                return false;
            }

            reason = null;
            return true;
        }

        /// <summary>Whether the owed decision may be spent on re-picking an earlier rank's bonus.</summary>
        public static bool CanRechoose(int targetRank, int currentRank, bool pendingDecision, out string reason)
        {
            if (!pendingDecision)
            {
                reason = "You have no realm standing decision to make right now.";
                return false;
            }

            if (targetRank < 1 || targetRank > currentRank)
            {
                reason = currentRank < 1
                    ? "You have not chosen any realm standing bonuses yet."
                    : $"Pick a rank between 1 and {currentRank}.";
                return false;
            }

            if (!RealmStandingCatalog.HasChoices(targetRank))
            {
                reason = $"Rank {targetRank} does not offer a choice of bonuses.";
                return false;
            }

            reason = null;
            return true;
        }

        public static bool CanSwear(int swornRealm, DateTime canSwearAgainAt, DateTime now, int playerRealm, out string reason)
        {
            if (playerRealm == (int)eRealm.None)
            {
                reason = "You must be part of a realm to swear loyalty.";
                return false;
            }

            if (swornRealm == playerRealm)
            {
                reason = $"You are already sworn to {GlobalConstants.RealmToName((eRealm)swornRealm)}.";
                return false;
            }

            if (swornRealm != 0)
            {
                reason = $"You are sworn to {GlobalConstants.RealmToName((eRealm)swornRealm)}. Forsake that oath first.";
                return false;
            }

            if (canSwearAgainAt > now)
            {
                reason = $"You may swear loyalty again on {canSwearAgainAt:u}.";
                return false;
            }

            reason = null;
            return true;
        }

        #region Sources

        /// <summary>How many counters <c>DBRealmStandingDaily.SourceCounts</c> can hold.</summary>
        public const int CountedSourceSlots = 16;

        /// <summary>Four bits saturate at 15, which is above every limit a counted source has.</summary>
        private const int CountedSourceBits = 4;
        private const long CountedSourceMask = (1L << CountedSourceBits) - 1;

        /// <summary>The points one occurrence of a source is worth.</summary>
        public static int GetSourcePoints(EStandingSource source)
        {
            return source switch
            {
                EStandingSource.NewContact => 1,
                EStandingSource.EnhanceForOther => 1,
                EStandingSource.CraftedItemAssessed => 1,
                EStandingSource.CraftOrderForOther => 2,
                EStandingSource.ReforgeContribution => 3,
                EStandingSource.ZoneExploration => 3,
                EStandingSource.ZoneNamedKills => 3,
                EStandingSource.Level50 => 30,
                EStandingSource.RealmRank5 => 50,
                EStandingSource.GovannonKill => 4,
                EStandingSource.LegionKill => 4,
                EStandingSource.GolestandtKill => 3,
                EStandingSource.GjalpinulvaKill => 3,
                EStandingSource.CuuldurachKill => 3,
                EStandingSource.SupplyCampCapture => 1,
                EStandingSource.ScoutCampCapture => 1,
                EStandingSource.KeepDefense => 1,
                EStandingSource.KeepCapture => 2,
                EStandingSource.RelicCapture => 5,
                EStandingSource.RelicRestored => 3,
                _ => 0
            };
        }

        /// <summary>
        /// How many times a day a repeatable source pays out, or 0 when it is not limited. A boss
        /// is capped well above what its respawn allows; the number is there to bound an accident,
        /// not to ration anything a raid could reach.
        /// </summary>
        public static int GetDailyLimit(EStandingSource source)
        {
            return source switch
            {
                EStandingSource.EnhanceForOther => 10,
                EStandingSource.CraftedItemAssessed => 10,
                EStandingSource.CraftOrderForOther => 10,
                EStandingSource.ReforgeContribution => 10,
                EStandingSource.GovannonKill => 3,
                EStandingSource.LegionKill => 3,
                EStandingSource.GolestandtKill => 3,
                EStandingSource.GjalpinulvaKill => 3,
                EStandingSource.CuuldurachKill => 3,
                EStandingSource.SupplyCampCapture => 5,
                EStandingSource.ScoutCampCapture => 5,
                EStandingSource.KeepDefense => 10,
                EStandingSource.KeepCapture => 10,
                EStandingSource.RelicCapture => 4,
                EStandingSource.RelicRestored => 2,
                _ => 0
            };
        }

        /// <summary>The counter a repeatable source occupies, or -1 for a source that keeps no count.</summary>
        public static int GetCountedSourceSlot(EStandingSource source)
        {
            return source switch
            {
                EStandingSource.EnhanceForOther => 0,
                EStandingSource.CraftedItemAssessed => 1,
                EStandingSource.CraftOrderForOther => 2,
                EStandingSource.ReforgeContribution => 3,
                EStandingSource.GovannonKill => 4,
                EStandingSource.LegionKill => 5,
                EStandingSource.GolestandtKill => 6,
                EStandingSource.GjalpinulvaKill => 7,
                EStandingSource.CuuldurachKill => 8,
                EStandingSource.SupplyCampCapture => 9,
                EStandingSource.ScoutCampCapture => 10,
                EStandingSource.KeepDefense => 11,
                EStandingSource.KeepCapture => 12,
                EStandingSource.RelicCapture => 13,
                EStandingSource.RelicRestored => 14,
                _ => -1
            };
        }

        /// <summary>Whether a source is claimed once for the life of the account rather than daily.</summary>
        public static bool IsMilestoneSource(EStandingSource source)
        {
            return source is EStandingSource.ZoneExploration
                or EStandingSource.ZoneNamedKills
                or EStandingSource.Level50
                or EStandingSource.RealmRank5;
        }

        public static int GetSourceCount(long counts, int slot)
        {
            if (slot < 0 || slot >= CountedSourceSlots)
                return 0;

            return (int)((counts >> (slot * CountedSourceBits)) & CountedSourceMask);
        }

        public static long SetSourceCount(long counts, int slot, int value)
        {
            if (slot < 0 || slot >= CountedSourceSlots)
                return counts;

            int shift = slot * CountedSourceBits;
            long clamped = Math.Clamp(value, 0, (int)CountedSourceMask);
            return (counts & ~(CountedSourceMask << shift)) | (clamped << shift);
        }

        /// <summary>
        /// The realm the account's earning run currently belongs to, or 0 when it has none to lose.
        /// A day already opened wins, because that is the realm the next rollover will apply; with
        /// no day open it is the realm holding the streak, the bank or the overflow.
        /// </summary>
        public static int GetActiveEarnRealm(int realmEarnedToday, int overflowRealm, int earnDayStreak, int pendingPoints, int overflowPoints)
        {
            if (realmEarnedToday > 0)
                return realmEarnedToday;

            return earnDayStreak > 0 || pendingPoints > 0 || overflowPoints > 0 ? overflowRealm : 0;
        }

        /// <summary>
        /// Whether earning in this realm would cost the account the run it is building elsewhere.
        /// The rollover discards the streak, the bank and the overflow the moment a day for another
        /// realm is applied, so a source that fires on someone else's schedule asks this first and
        /// stays silent rather than setting the account back for something it did not do.
        /// </summary>
        public static bool WouldBreakEarnStreak(int earningRealm, int activeEarnRealm)
        {
            return activeEarnRealm != 0 && activeEarnRealm != earningRealm;
        }

        /// <summary>What the player is told they were paid for.</summary>
        public static string GetSourceName(EStandingSource source)
        {
            return source switch
            {
                EStandingSource.NewContact => "meeting someone new",
                EStandingSource.Admin => "a staff grant",
                EStandingSource.EnhanceForOther => "enhancing an item for another player",
                EStandingSource.CraftedItemAssessed => "an item you crafted finishing its quality assessment",
                EStandingSource.CraftOrderForOther => "completing a craft order",
                EStandingSource.ReforgeContribution => "contributing to another player's reforge",
                EStandingSource.ZoneExploration => "exploring every point in a zone",
                EStandingSource.ZoneNamedKills => "killing every named in a zone",
                EStandingSource.Level50 => "reaching level 50",
                EStandingSource.RealmRank5 => "reaching realm rank 5",
                EStandingSource.GovannonKill => "the death of Grand Summoner Govannon",
                EStandingSource.LegionKill => "the death of Legion",
                EStandingSource.GolestandtKill => "the death of Golestandt",
                EStandingSource.GjalpinulvaKill => "the death of Gjalpinulva",
                EStandingSource.CuuldurachKill => "the death of Cuuldurach",
                EStandingSource.SupplyCampCapture => "capturing a supply camp",
                EStandingSource.ScoutCampCapture => "capturing a scouting post",
                EStandingSource.KeepDefense => "helping hold a keep against a siege",
                EStandingSource.KeepCapture => "capturing a keep for the realm",
                EStandingSource.RelicCapture => "capturing an enemy relic",
                EStandingSource.RelicRestored => "returning your realm's relic",
                _ => "your deeds"
            };
        }

        #endregion Sources

        public static bool CanForsake(int swornRealm, out string reason)
        {
            if (swornRealm == 0)
            {
                reason = "You have not sworn loyalty to any realm.";
                return false;
            }

            reason = null;
            return true;
        }

        /// <summary>
        /// One machine carrying accounts sworn to different realms. Raises or refreshes a warning,
        /// but never forsakes on its own; that only happens once a foreign realm is actually played.
        /// </summary>
        public static EStandingConflictAction GetConflictAction(int deviceAccountCount, int swornRealmCount, bool hasOpenWarning)
        {
            if (deviceAccountCount < 2 || swornRealmCount < 2)
                return EStandingConflictAction.None;

            return hasOpenWarning ? EStandingConflictAction.UpdateWarning : EStandingConflictAction.CreateWarning;
        }

        /// <summary>
        /// Playing a realm this machine is not sworn to. Starts a grace period on the first
        /// sighting, and forsakes the conflicting oaths once that period has run out.
        /// </summary>
        public static EStandingConflictAction GetForeignRealmPlayAction(bool hasConflict, bool countdownStarted, DateTime warningExpiresAt, DateTime now)
        {
            if (!hasConflict)
                return EStandingConflictAction.None;

            if (countdownStarted && warningExpiresAt <= now)
                return EStandingConflictAction.Forsake;

            return countdownStarted ? EStandingConflictAction.UpdateWarning : EStandingConflictAction.CreateWarning;
        }
    }
}
