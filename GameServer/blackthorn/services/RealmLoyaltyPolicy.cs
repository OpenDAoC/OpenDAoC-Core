using System;

namespace DOL.GS
{
    public static class RealmLoyaltyPolicy
    {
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

        public static RealmLoyaltyConflictAction GetConflictAction(int deviceAccountCount, int activeRealmCount, bool hasOpenWarning, DateTime warningExpiresAt, DateTime now)
        {
            if (deviceAccountCount < 2 || activeRealmCount < 2)
                return RealmLoyaltyConflictAction.None;

            if (hasOpenWarning && warningExpiresAt <= now)
                return RealmLoyaltyConflictAction.Revoke;

            return hasOpenWarning ? RealmLoyaltyConflictAction.UpdateWarning : RealmLoyaltyConflictAction.CreateWarning;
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

    public enum RealmLoyaltyConflictAction
    {
        None,
        CreateWarning,
        UpdateWarning,
        Revoke
    }
}
