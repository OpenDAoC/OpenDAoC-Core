using System;

namespace DOL.GS
{
    public static class RealmLoyaltyPolicy
    {
        private static readonly RealmLoyaltyTierDefinition[] TierDefinitions =
        {
            new RealmLoyaltyTierDefinition(1, "Loyalist I", 0),
            new RealmLoyaltyTierDefinition(2, "Loyalist II", 50),
            new RealmLoyaltyTierDefinition(3, "Loyalist III", 100),
            new RealmLoyaltyTierDefinition(4, "Loyalist IV", 250),
            new RealmLoyaltyTierDefinition(5, "Loyalist V", 500)
        };

        public static RealmLoyaltyPolicyResult CanDeclare(RealmLoyaltyDeclarationContext context)
        {
            if (!context.HasPlayer)
                return RealmLoyaltyPolicyResult.Blocked("You must be in game to declare realm loyalty.");

            if (context.PlayerLevel < 40)
                return RealmLoyaltyPolicyResult.Blocked("You must reach level 40 before declaring realm loyalty.");

            if (context.PlayerRealm == (int)eRealm.None)
                return RealmLoyaltyPolicyResult.Blocked("You must be part of a realm before declaring loyalty.");

            if (!context.HasLauncherDevice)
                return RealmLoyaltyPolicyResult.Blocked("Log in through the Blackthorn Launcher before declaring loyalty.");

            if (context.LatestStatus == RealmLoyaltyService.StatusActive)
                return RealmLoyaltyPolicyResult.Blocked($"This account is already loyal to {GlobalConstants.RealmToName((eRealm)context.LatestRealm)}.");

            if (context.HasLatestLoyalty && context.LatestRealm == context.PlayerRealm && context.CanRedeclareSameRealmAt > context.Now)
                return RealmLoyaltyPolicyResult.Blocked($"You can declare loyalty to this realm again on {context.CanRedeclareSameRealmAt:u}.");

            if (context.HasLatestLoyalty && context.LatestRealm != context.PlayerRealm && context.CanDeclareOtherRealmAt > context.Now)
                return RealmLoyaltyPolicyResult.Blocked($"You can declare loyalty to another realm on {context.CanDeclareOtherRealmAt:u}.");

            return RealmLoyaltyPolicyResult.Allow();
        }

        public static int GetAdviceSlowModeSeconds(bool isStaff, bool isLoyalToCurrentRealm, int baseSeconds)
        {
            if (isStaff || !isLoyalToCurrentRealm)
                return baseSeconds;

            return Math.Max(5, baseSeconds / 2);
        }

        public static bool IsCharacterAllowed(bool isStaff, int activeLoyaltyRealm, int characterRealm)
        {
            return isStaff || activeLoyaltyRealm == 0 || activeLoyaltyRealm == characterRealm;
        }

        public static eRealm ResolveSelectedRealm(bool isStaff, int activeLoyaltyRealm, eRealm selectedRealm)
        {
            if (isStaff || activeLoyaltyRealm == 0)
                return selectedRealm;

            return (eRealm)activeLoyaltyRealm;
        }

        public static RealmLoyaltyTierProgress GetTierProgress(bool isActive, int loyaltyPoints)
        {
            if (!isActive)
            {
                return new RealmLoyaltyTierProgress
                {
                    Tier = 0,
                    TierName = "Unsworn",
                    PointsRequired = 0,
                    NextTier = 1,
                    NextTierName = "Loyalist I",
                    NextTierPointsRequired = 0,
                    PointsToNextTier = 0
                };
            }

            loyaltyPoints = Math.Max(0, loyaltyPoints);
            RealmLoyaltyTierDefinition current = TierDefinitions[0];
            RealmLoyaltyTierDefinition next = null;

            foreach (RealmLoyaltyTierDefinition tier in TierDefinitions)
            {
                if (loyaltyPoints >= tier.RequiredPoints)
                {
                    current = tier;
                    continue;
                }

                next = tier;
                break;
            }

            return new RealmLoyaltyTierProgress
            {
                Tier = current.Tier,
                TierName = current.Name,
                PointsRequired = current.RequiredPoints,
                NextTier = next?.Tier ?? 0,
                NextTierName = next?.Name,
                NextTierPointsRequired = next?.RequiredPoints ?? 0,
                PointsToNextTier = next == null ? 0 : next.RequiredPoints - loyaltyPoints
            };
        }

        public static RealmLoyaltyConflictAction GetConflictAction(int deviceAccountCount, int activeRealmCount, bool hasOpenWarning, DateTime warningExpiresAt, DateTime now)
        {
            if (deviceAccountCount < 2 || activeRealmCount < 2)
                return RealmLoyaltyConflictAction.None;

            return hasOpenWarning ? RealmLoyaltyConflictAction.UpdateWarning : RealmLoyaltyConflictAction.CreateWarning;
        }

        public static RealmLoyaltyConflictAction GetForeignRealmPlayAction(bool hasConflict, bool playCountdownStarted, DateTime warningExpiresAt, DateTime now)
        {
            if (!hasConflict)
                return RealmLoyaltyConflictAction.None;

            if (playCountdownStarted && warningExpiresAt <= now)
                return RealmLoyaltyConflictAction.Revoke;

            return playCountdownStarted ? RealmLoyaltyConflictAction.UpdateWarning : RealmLoyaltyConflictAction.CreateWarning;
        }
    }

    public record RealmLoyaltyDeclarationContext
    {
        public bool HasPlayer { get; set; }
        public int PlayerLevel { get; set; }
        public int PlayerRealm { get; set; }
        public bool HasLauncherDevice { get; set; }
        public bool HasLatestLoyalty { get; set; }
        public int LatestRealm { get; set; }
        public string LatestStatus { get; set; }
        public DateTime CanRedeclareSameRealmAt { get; set; }
        public DateTime CanDeclareOtherRealmAt { get; set; }
        public DateTime Now { get; set; }
    }

    public class RealmLoyaltyPolicyResult
    {
        public bool Allowed { get; set; }
        public string Reason { get; set; }

        public static RealmLoyaltyPolicyResult Allow()
        {
            return new RealmLoyaltyPolicyResult { Allowed = true };
        }

        public static RealmLoyaltyPolicyResult Blocked(string reason)
        {
            return new RealmLoyaltyPolicyResult { Allowed = false, Reason = reason };
        }
    }

    public sealed class RealmLoyaltyTierProgress
    {
        public int Tier { get; set; }
        public string TierName { get; set; }
        public int PointsRequired { get; set; }
        public int NextTier { get; set; }
        public string NextTierName { get; set; }
        public int NextTierPointsRequired { get; set; }
        public int PointsToNextTier { get; set; }
    }

    internal sealed class RealmLoyaltyTierDefinition
    {
        public RealmLoyaltyTierDefinition(int tier, string name, int requiredPoints)
        {
            Tier = tier;
            Name = name;
            RequiredPoints = requiredPoints;
        }

        public int Tier { get; }
        public string Name { get; }
        public int RequiredPoints { get; }
    }

    public enum RealmLoyaltyConflictAction
    {
        None,
        CreateWarning,
        UpdateWarning,
        Revoke
    }
}
