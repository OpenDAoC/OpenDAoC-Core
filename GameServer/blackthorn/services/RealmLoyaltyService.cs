using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class RealmLoyaltyService
    {
        public const string StatusActive = "Active";
        public const string StatusBroken = "Broken";
        public const string StatusRevoked = "Revoked";
        public const string ConflictStatusWarning = "Warning";
        public const string ConflictStatusRevoked = "Revoked";

        private static readonly TimeSpan SameRealmCooldown = TimeSpan.FromDays(30);
        private static readonly TimeSpan OtherRealmCooldown = TimeSpan.FromDays(14);
        private static readonly TimeSpan DeviceConflictWarning = TimeSpan.FromHours(24);

        public static Func<DateTime> UtcNow = () => DateTime.UtcNow;

        public static bool IsEnabled => Properties.ENABLE_REALM_LOYALTY;

        public static RealmLoyaltyState GetState(GameClient client)
        {
            if (client?.Account == null)
                return RealmLoyaltyState.Empty();

            return GetState(client.Account.Name, client.Player);
        }

        public static RealmLoyaltyState GetState(string accountName, GamePlayer player = null)
        {
            if (!IsEnabled)
                return RealmLoyaltyState.Disabled();

            if (string.IsNullOrWhiteSpace(accountName))
                return RealmLoyaltyState.Empty();

            DbAccountRealmLoyalty loyalty = GetLatestLoyalty(accountName);
            DbAccountDeviceIdentity device = GetLatestDevice(accountName);
            DbRealmLoyaltyDeviceConflict conflict = device == null ? null : GetOpenConflict(device.HwidHash);

            return new RealmLoyaltyState
            {
                AccountName = accountName,
                CharacterRealm = player == null ? 0 : (int)player.Realm,
                CharacterLevel = player == null ? 0 : player.Level,
                HasDevice = device != null && !string.IsNullOrWhiteSpace(device.HwidHash),
                IsActive = loyalty?.Status == StatusActive,
                Realm = loyalty?.Status == StatusActive ? loyalty.Realm : 0,
                Status = loyalty?.Status ?? "None",
                DeclaredAt = loyalty?.DeclaredAt,
                CanRedeclareSameRealmAt = loyalty?.CanRedeclareSameRealmAt,
                CanDeclareOtherRealmAt = loyalty?.CanDeclareOtherRealmAt,
                WarningExpiresAt = conflict?.WarningExpiresAt,
                ConflictStatus = conflict?.Status,
                ConflictSummary = conflict?.ConflictSummary,
                CanDeclare = CanDeclare(accountName, player, out string reason),
                DeclareBlockedReason = reason
            };
        }

        public static bool IsLoyalTo(GameClient client, eRealm realm)
        {
            if (!IsEnabled)
                return false;

            return GetState(client).IsActive && GetState(client).Realm == (int)realm;
        }

        public static int GetAdviceSlowModeSeconds(GameClient client, int baseSeconds)
        {
            if (!IsEnabled)
                return baseSeconds;

            if (client?.Account?.PrivLevel > 1)
                return baseSeconds;

            RealmLoyaltyState state = GetState(client);
            return RealmLoyaltyPolicy.GetAdviceSlowModeSeconds(false, state.IsActive && state.Realm == (int)client.Player.Realm, baseSeconds);
        }

        public static bool CanDeclare(string accountName, GamePlayer player, out string reason)
        {
            if (!IsEnabled)
            {
                reason = "Realm loyalty is currently disabled.";
                return false;
            }

            reason = null;
            DbAccountDeviceIdentity device = GetLatestDevice(accountName);
            DbAccountRealmLoyalty latest = GetLatestLoyalty(accountName);
            RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(new RealmLoyaltyDeclarationContext
            {
                HasPlayer = player != null,
                PlayerLevel = player?.Level ?? 0,
                PlayerRealm = player == null ? (int)eRealm.None : (int)player.Realm,
                HasLauncherDevice = device != null && !string.IsNullOrWhiteSpace(device.HwidHash),
                HasLatestLoyalty = latest != null,
                LatestRealm = latest?.Realm ?? 0,
                LatestStatus = latest?.Status,
                CanRedeclareSameRealmAt = latest?.CanRedeclareSameRealmAt ?? DateTime.MinValue,
                CanDeclareOtherRealmAt = latest?.CanDeclareOtherRealmAt ?? DateTime.MinValue,
                Now = UtcNow()
            });

            reason = result.Reason;
            return result.Allowed;
        }

        public static RealmLoyaltyActionResult Declare(GameClient client)
        {
            if (!IsEnabled)
                return RealmLoyaltyActionResult.Fail("Realm loyalty is currently disabled.");

            if (client?.Account == null || client.Player == null)
                return RealmLoyaltyActionResult.Fail("No player was found.");

            if (!CanDeclare(client.Account.Name, client.Player, out string reason))
                return RealmLoyaltyActionResult.Fail(reason);

            DateTime now = UtcNow();
            var loyalty = new DbAccountRealmLoyalty
            {
                AccountName = client.Account.Name,
                Realm = (int)client.Player.Realm,
                Status = StatusActive,
                DeclaredAt = now
            };

            GameServer.Database.AddObject(loyalty);
            CheckDeviceConflicts(client.Account.Name);

            return RealmLoyaltyActionResult.Ok($"You have declared loyalty to {GlobalConstants.RealmToName(client.Player.Realm)}.");
        }

        public static RealmLoyaltyActionResult Break(GameClient client)
        {
            if (!IsEnabled)
                return RealmLoyaltyActionResult.Fail("Realm loyalty is currently disabled.");

            if (client?.Account == null)
                return RealmLoyaltyActionResult.Fail("No account was found.");

            DbAccountRealmLoyalty loyalty = GetActiveLoyalty(client.Account.Name);
            if (loyalty == null)
                return RealmLoyaltyActionResult.Fail("This account has not declared realm loyalty.");

            DateTime now = UtcNow();
            loyalty.Status = StatusBroken;
            loyalty.BrokenAt = now;
            loyalty.CanRedeclareSameRealmAt = now.Add(SameRealmCooldown);
            loyalty.CanDeclareOtherRealmAt = now.Add(OtherRealmCooldown);
            GameServer.Database.SaveObject(loyalty);

            return RealmLoyaltyActionResult.Ok($"Your realm loyalty has been broken. You may return to {GlobalConstants.RealmToName((eRealm)loyalty.Realm)} after 30 days, or declare another realm after 14 days.");
        }

        public static void RecordDevice(string accountName, string hwidHash, string ipAddress, string launcherVersion)
        {
            if (!IsEnabled)
                return;

            if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(hwidHash) || hwidHash == "HWID Error")
                return;

            string normalizedAccount = accountName.Trim().ToLowerInvariant();
            string normalizedHwid = hwidHash.Trim();
            DbAccountDeviceIdentity device = GameServer.Database.SelectObject<DbAccountDeviceIdentity>(
                DB.Column(nameof(DbAccountDeviceIdentity.AccountName)).IsEqualTo(normalizedAccount)
                    .And(DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(normalizedHwid)));

            DateTime now = UtcNow();
            if (device == null)
            {
                device = new DbAccountDeviceIdentity
                {
                    AccountName = normalizedAccount,
                    HwidHash = normalizedHwid,
                    FirstSeenAt = now
                };
                GameServer.Database.AddObject(device);
            }

            device.LastSeenAt = now;
            device.LastIp = ipAddress;
            device.LauncherVersion = launcherVersion;
            GameServer.Database.SaveObject(device);

            CheckDeviceConflicts(normalizedAccount);
        }

        public static bool IsCharacterAllowed(GameClient client, DbCoreCharacter character, out string reason)
        {
            reason = null;
            if (!IsEnabled)
                return true;

            if (client?.Account == null || character == null || client.Account.PrivLevel > 1)
                return true;

            DbAccountRealmLoyalty loyalty = GetActiveLoyalty(client.Account.Name);
            if (RealmLoyaltyPolicy.IsCharacterAllowed(false, loyalty?.Realm ?? 0, character.Realm))
                return true;

            reason = $"This account has declared loyalty to {GlobalConstants.RealmToName((eRealm)loyalty.Realm)}.";
            return false;
        }

        private static DbAccountRealmLoyalty GetActiveLoyalty(string accountName)
        {
            return DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                    DB.Column(nameof(DbAccountRealmLoyalty.AccountName)).IsEqualTo(accountName)
                        .And(DB.Column(nameof(DbAccountRealmLoyalty.Status)).IsEqualTo(StatusActive)))
                .OrderByDescending(x => x.DeclaredAt)
                .FirstOrDefault();
        }

        private static DbAccountRealmLoyalty GetLatestLoyalty(string accountName)
        {
            return DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                    DB.Column(nameof(DbAccountRealmLoyalty.AccountName)).IsEqualTo(accountName))
                .OrderByDescending(x => x.DeclaredAt)
                .FirstOrDefault();
        }

        private static DbAccountDeviceIdentity GetLatestDevice(string accountName)
        {
            return DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                    DB.Column(nameof(DbAccountDeviceIdentity.AccountName)).IsEqualTo(accountName))
                .OrderByDescending(x => x.LastSeenAt)
                .FirstOrDefault();
        }

        private static DbRealmLoyaltyDeviceConflict GetOpenConflict(string hwidHash)
        {
            return DOLDB<DbRealmLoyaltyDeviceConflict>.SelectObjects(
                    DB.Column(nameof(DbRealmLoyaltyDeviceConflict.HwidHash)).IsEqualTo(hwidHash)
                        .And(DB.Column(nameof(DbRealmLoyaltyDeviceConflict.Status)).IsEqualTo(ConflictStatusWarning)))
                .OrderByDescending(x => x.FirstDetectedAt)
                .FirstOrDefault();
        }

        private static void CheckDeviceConflicts(string accountName)
        {
            DbAccountDeviceIdentity device = GetLatestDevice(accountName);
            if (device == null)
                return;

            List<string> accountNames = DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                    DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(device.HwidHash))
                .Select(x => x.AccountName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (accountNames.Count < 2)
                return;

            List<DbAccountRealmLoyalty> loyalties = DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                    DB.Column(nameof(DbAccountRealmLoyalty.Status)).IsEqualTo(StatusActive))
                .Where(x => accountNames.Contains(x.AccountName, StringComparer.OrdinalIgnoreCase))
                .ToList();

            DbRealmLoyaltyDeviceConflict conflict = GetOpenConflict(device.HwidHash);
            DateTime now = UtcNow();
            RealmLoyaltyConflictAction action = RealmLoyaltyPolicy.GetConflictAction(
                accountNames.Count,
                loyalties.Select(x => x.Realm).Distinct().Count(),
                conflict != null,
                conflict?.WarningExpiresAt ?? DateTime.MinValue,
                now);

            if (action == RealmLoyaltyConflictAction.None)
                return;

            string summary = string.Join(", ", loyalties.Select(x => $"{x.AccountName}:{GlobalConstants.RealmToName((eRealm)x.Realm)}"));
            if (action == RealmLoyaltyConflictAction.Revoke)
            {
                RevokeConflictingLoyalties(conflict, loyalties, summary);
                return;
            }

            if (conflict == null)
            {
                conflict = new DbRealmLoyaltyDeviceConflict
                {
                    HwidHash = device.HwidHash,
                    FirstDetectedAt = now,
                    WarningExpiresAt = now.Add(DeviceConflictWarning),
                    Status = ConflictStatusWarning
                };
                GameServer.Database.AddObject(conflict);
            }

            conflict.ConflictSummary = summary;
            GameServer.Database.SaveObject(conflict);
        }

        private static void RevokeConflictingLoyalties(DbRealmLoyaltyDeviceConflict conflict, List<DbAccountRealmLoyalty> loyalties, string summary)
        {
            DateTime now = UtcNow();
            foreach (DbAccountRealmLoyalty loyalty in loyalties)
            {
                loyalty.Status = StatusRevoked;
                loyalty.BrokenAt = now;
                loyalty.CanRedeclareSameRealmAt = now.Add(SameRealmCooldown);
                loyalty.CanDeclareOtherRealmAt = now.Add(OtherRealmCooldown);
                loyalty.RevocationReason = "Multiple accounts on this machine declared loyalty to different realms.";
                GameServer.Database.SaveObject(loyalty);
            }

            conflict.Status = ConflictStatusRevoked;
            conflict.ResolvedAt = now;
            conflict.ConflictSummary = summary;
            GameServer.Database.SaveObject(conflict);
        }
    }

    public class RealmLoyaltyState
    {
        public string AccountName { get; set; }
        public int CharacterRealm { get; set; }
        public int CharacterLevel { get; set; }
        public bool HasDevice { get; set; }
        public bool IsActive { get; set; }
        public int Realm { get; set; }
        public string Status { get; set; }
        public DateTime? DeclaredAt { get; set; }
        public DateTime? CanRedeclareSameRealmAt { get; set; }
        public DateTime? CanDeclareOtherRealmAt { get; set; }
        public DateTime? WarningExpiresAt { get; set; }
        public string ConflictStatus { get; set; }
        public string ConflictSummary { get; set; }
        public bool CanDeclare { get; set; }
        public string DeclareBlockedReason { get; set; }

        public static RealmLoyaltyState Empty()
        {
            return new RealmLoyaltyState
            {
                Status = "None",
                DeclareBlockedReason = "No account was found."
            };
        }

        public static RealmLoyaltyState Disabled()
        {
            return new RealmLoyaltyState
            {
                Status = "Disabled",
                DeclareBlockedReason = "Realm loyalty is currently disabled."
            };
        }
    }

    public class RealmLoyaltyActionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }

        public static RealmLoyaltyActionResult Ok(string message)
        {
            return new RealmLoyaltyActionResult { Success = true, Message = message };
        }

        public static RealmLoyaltyActionResult Fail(string message)
        {
            return new RealmLoyaltyActionResult { Success = false, Message = message };
        }
    }
}
