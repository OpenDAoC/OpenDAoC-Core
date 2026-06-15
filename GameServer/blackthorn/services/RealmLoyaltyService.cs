using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    public static class RealmLoyaltyService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private const long SlowQueryWarningMilliseconds = 100;

        public const string StatusActive = "Active";
        public const string StatusBroken = "Broken";
        public const string StatusRevoked = "Revoked";
        public const string ConflictStatusWarning = "Warning";
        public const string ConflictStatusRevoked = "Revoked";

        private static readonly TimeSpan SameRealmCooldown = TimeSpan.FromDays(30);
        private static readonly TimeSpan OtherRealmCooldown = TimeSpan.FromDays(14);
        private static readonly TimeSpan DeviceConflictWarning = TimeSpan.FromHours(24);
        public static readonly TimeSpan MinimumSocialContactDuration = TimeSpan.FromMinutes(15);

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
            bool isActive = loyalty?.Status == StatusActive;
            int loyaltyRealm = isActive ? loyalty.Realm : 0;
            int uniqueSocialContacts = isActive ? GetSocialContactCount(accountName, loyaltyRealm) : 0;
            RealmLoyaltyTierProgress tierProgress = RealmLoyaltyPolicy.GetTierProgress(isActive, uniqueSocialContacts);

            return new RealmLoyaltyState
            {
                AccountName = accountName,
                CharacterRealm = player == null ? 0 : (int)player.Realm,
                CharacterLevel = player == null ? 0 : player.Level,
                HasDevice = device != null && !string.IsNullOrWhiteSpace(device.HwidHash),
                IsActive = isActive,
                Realm = loyaltyRealm,
                Status = loyalty?.Status ?? "None",
                DeclaredAt = loyalty?.DeclaredAt,
                CanRedeclareSameRealmAt = loyalty?.CanRedeclareSameRealmAt,
                CanDeclareOtherRealmAt = loyalty?.CanDeclareOtherRealmAt,
                WarningExpiresAt = conflict?.WarningExpiresAt,
                ConflictStatus = conflict?.Status,
                ConflictSummary = conflict?.ConflictSummary,
                CanDeclare = CanDeclare(accountName, player, out string reason),
                DeclareBlockedReason = reason,
                UniqueSocialContacts = uniqueSocialContacts,
                Tier = tierProgress.Tier,
                TierName = tierProgress.TierName,
                SocialContactsRequired = tierProgress.SocialContactsRequired,
                NextTier = tierProgress.NextTier,
                NextTierName = tierProgress.NextTierName,
                NextTierSocialContactsRequired = tierProgress.NextTierSocialContactsRequired,
                SocialContactsToNextTier = tierProgress.SocialContactsToNextTier,
                Perks = GetPerks(tierProgress.Tier)
            };
        }

        public static bool IsLoyalTo(GameClient client, eRealm realm)
        {
            if (!IsEnabled)
                return false;

            return GetState(client).IsActive && GetState(client).Realm == (int)realm;
        }

        public static HashSet<string> GetActiveLoyalAccountNames(eRealm realm, IEnumerable<string> accountNames)
        {
            return GetLoyalAccountNamesAtOrAboveTier(realm, accountNames, 1);
        }

        public static HashSet<string> GetLoyalAccountNamesAtOrAboveTier(eRealm realm, IEnumerable<string> accountNames, int minimumTier)
        {
            if (!IsEnabled || realm == eRealm.None || accountNames == null)
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            List<string> accountQueryValues = accountNames
                .Where(accountName => !string.IsNullOrWhiteSpace(accountName))
                .SelectMany(accountName => new[] { accountName.Trim(), NormalizeAccountName(accountName) })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (accountQueryValues.Count == 0)
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Dictionary<string, DbAccountRealmLoyalty> activeLoyalties = TraceSlowQuery(
                nameof(GetLoyalAccountNamesAtOrAboveTier) + ".ActiveLoyalties",
                $"realm={(int)realm} accountQueryValues={accountQueryValues.Count} minimumTier={minimumTier}",
                () => DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyalty.Status)).IsEqualTo(StatusActive)
                            .And(DB.Column(nameof(DbAccountRealmLoyalty.Realm)).IsEqualTo((int)realm))
                            .And(DB.Column(nameof(DbAccountRealmLoyalty.AccountName)).IsIn(accountQueryValues)))
                    .GroupBy(loyalty => NormalizeAccountName(loyalty.AccountName), StringComparer.OrdinalIgnoreCase)
                    .Where(group => !string.IsNullOrWhiteSpace(group.Key))
                    .ToDictionary(group => group.Key, group => group.OrderByDescending(loyalty => loyalty.DeclaredAt).First(), StringComparer.OrdinalIgnoreCase));

            if (activeLoyalties.Count == 0)
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (minimumTier <= 1)
                return activeLoyalties.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

            List<string> candidateAccounts = activeLoyalties.Keys.ToList();
            Dictionary<string, int> socialContactCounts = TraceSlowQuery(
                nameof(GetLoyalAccountNamesAtOrAboveTier) + ".SocialContactCounts",
                $"realm={(int)realm} candidateAccounts={candidateAccounts.Count} minimumTier={minimumTier}",
                () => DOLDB<DbAccountRealmLoyaltyContact>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyaltyContact.AccountName)).IsIn(candidateAccounts)
                            .And(DB.Column(nameof(DbAccountRealmLoyaltyContact.Realm)).IsEqualTo((int)realm)))
                    .GroupBy(contact => NormalizeAccountName(contact.AccountName), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .Select(contact => NormalizeAccountName(contact.ContactAccountName))
                            .Where(contactAccountName => !string.IsNullOrWhiteSpace(contactAccountName))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .Count(),
                        StringComparer.OrdinalIgnoreCase));

            return candidateAccounts
                .Where(accountName =>
                {
                    socialContactCounts.TryGetValue(accountName, out int socialContactCount);
                    return RealmLoyaltyPolicy.GetTierProgress(true, socialContactCount).Tier >= minimumTier;
                })
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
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
            DbAccountDeviceIdentity device = TraceSlowQuery(
                nameof(RecordDevice) + ".SelectDevice",
                $"account={normalizedAccount}",
                () => GameServer.Database.SelectObject<DbAccountDeviceIdentity>(
                    DB.Column(nameof(DbAccountDeviceIdentity.AccountName)).IsEqualTo(normalizedAccount)
                        .And(DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(normalizedHwid))));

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

        public static void TrackSocialContacts(IEnumerable<GamePlayer> members, IReadOnlyDictionary<string, DateTime> currentGroupJoinedAtByAccount = null)
        {
            if (!IsEnabled || members == null)
                return;

            DateTime now = UtcNow();
            List<RealmLoyaltyGroupMember> groupMembers = members
                .Where(member => member?.Client?.Account != null)
                .Select(member => new RealmLoyaltyGroupMember
                {
                    AccountName = NormalizeAccountName(member.Client.Account.Name),
                    RawAccountName = member.Client.Account.Name,
                    Realm = (int)member.Realm,
                    CurrentGroupJoinedAt = GetCurrentGroupJoinedAt(currentGroupJoinedAtByAccount, member.Client.Account.Name)
                })
                .Where(member => !string.IsNullOrWhiteSpace(member.AccountName) && member.Realm != (int)eRealm.None)
                .GroupBy(member => member.AccountName, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();

            if (groupMembers.Count < 2)
                return;

            List<string> accountQueryValues = groupMembers
                .SelectMany(member => new[] { member.AccountName, member.RawAccountName })
                .Where(accountName => !string.IsNullOrWhiteSpace(accountName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            Dictionary<string, DbAccountRealmLoyalty> activeLoyalties = TraceSlowQuery(
                nameof(TrackSocialContacts) + ".ActiveLoyalties",
                $"groupMembers={groupMembers.Count} accountQueryValues={accountQueryValues.Count}",
                () => DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyalty.Status)).IsEqualTo(StatusActive)
                            .And(DB.Column(nameof(DbAccountRealmLoyalty.AccountName)).IsIn(accountQueryValues)))
                    .GroupBy(loyalty => NormalizeAccountName(loyalty.AccountName), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.OrderByDescending(loyalty => loyalty.DeclaredAt).First(), StringComparer.OrdinalIgnoreCase));

            List<RealmLoyaltyGroupMember> loyalMembers = groupMembers
                .Where(member => activeLoyalties.TryGetValue(member.AccountName, out DbAccountRealmLoyalty loyalty)
                    && loyalty.Realm == member.Realm)
                .ToList();

            if (loyalMembers.Count < 1)
                return;

            List<string> eligibleAccounts = loyalMembers
                .Select(member => member.AccountName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            List<DbAccountRealmLoyaltyContact> existingContacts = TraceSlowQuery(
                nameof(TrackSocialContacts) + ".ExistingContacts",
                $"groupMembers={groupMembers.Count} loyalMembers={loyalMembers.Count} eligibleAccounts={eligibleAccounts.Count}",
                () => DOLDB<DbAccountRealmLoyaltyContact>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyaltyContact.AccountName)).IsIn(eligibleAccounts))
                    .ToList());

            Dictionary<string, DbAccountRealmLoyaltyContact> existingByKey = existingContacts
                .GroupBy(GetContactKey, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            foreach (RealmLoyaltyGroupMember member in loyalMembers)
            {
                foreach (RealmLoyaltyGroupMember contactMember in groupMembers)
                {
                    if (string.Equals(member.AccountName, contactMember.AccountName, StringComparison.OrdinalIgnoreCase)
                        || member.Realm != contactMember.Realm)
                    {
                        continue;
                    }

                    if (!HasEnoughSharedGroupTime(member, contactMember, now))
                        continue;

                    string contactKey = GetContactKey(member.AccountName, contactMember.AccountName, member.Realm);
                    if (existingByKey.TryGetValue(contactKey, out DbAccountRealmLoyaltyContact existing))
                    {
                        existing.LastGroupedAt = now;
                        existing.GroupCount++;
                        GameServer.Database.SaveObject(existing);
                        continue;
                    }

                    var contact = new DbAccountRealmLoyaltyContact
                    {
                        AccountName = member.AccountName,
                        ContactAccountName = contactMember.AccountName,
                        Realm = member.Realm,
                        FirstGroupedAt = now,
                        LastGroupedAt = now,
                        GroupCount = 1
                    };
                    GameServer.Database.AddObject(contact);
                    existingByKey[contactKey] = contact;
                }
            }
        }

        private static bool HasEnoughSharedGroupTime(RealmLoyaltyGroupMember member, RealmLoyaltyGroupMember contactMember, DateTime now)
        {
            if (!member.CurrentGroupJoinedAt.HasValue || !contactMember.CurrentGroupJoinedAt.HasValue)
                return true;

            DateTime sharedSince = member.CurrentGroupJoinedAt.Value > contactMember.CurrentGroupJoinedAt.Value
                ? member.CurrentGroupJoinedAt.Value
                : contactMember.CurrentGroupJoinedAt.Value;

            return now - sharedSince >= MinimumSocialContactDuration;
        }

        private static DbAccountRealmLoyalty GetActiveLoyalty(string accountName)
        {
            return TraceSlowQuery(
                nameof(GetActiveLoyalty),
                $"account={NormalizeAccountName(accountName)}",
                () => DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyalty.AccountName)).IsEqualTo(accountName)
                            .And(DB.Column(nameof(DbAccountRealmLoyalty.Status)).IsEqualTo(StatusActive)))
                    .OrderByDescending(x => x.DeclaredAt)
                    .FirstOrDefault());
        }

        private static DbAccountRealmLoyalty GetLatestLoyalty(string accountName)
        {
            return TraceSlowQuery(
                nameof(GetLatestLoyalty),
                $"account={NormalizeAccountName(accountName)}",
                () => DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyalty.AccountName)).IsEqualTo(accountName))
                    .OrderByDescending(x => x.DeclaredAt)
                    .FirstOrDefault());
        }

        private static DbAccountDeviceIdentity GetLatestDevice(string accountName)
        {
            return TraceSlowQuery(
                nameof(GetLatestDevice),
                $"account={NormalizeAccountName(accountName)}",
                () => DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                        DB.Column(nameof(DbAccountDeviceIdentity.AccountName)).IsEqualTo(accountName))
                    .OrderByDescending(x => x.LastSeenAt)
                    .FirstOrDefault());
        }

        private static DbRealmLoyaltyDeviceConflict GetOpenConflict(string hwidHash)
        {
            return TraceSlowQuery(
                nameof(GetOpenConflict),
                $"hwidHashPresent={!string.IsNullOrWhiteSpace(hwidHash)}",
                () => DOLDB<DbRealmLoyaltyDeviceConflict>.SelectObjects(
                        DB.Column(nameof(DbRealmLoyaltyDeviceConflict.HwidHash)).IsEqualTo(hwidHash)
                            .And(DB.Column(nameof(DbRealmLoyaltyDeviceConflict.Status)).IsEqualTo(ConflictStatusWarning)))
                    .OrderByDescending(x => x.FirstDetectedAt)
                    .FirstOrDefault());
        }

        private static int GetSocialContactCount(string accountName, int realm)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrWhiteSpace(normalizedAccountName) || realm == 0)
                return 0;

            return TraceSlowQuery(
                nameof(GetSocialContactCount),
                $"account={normalizedAccountName} realm={realm}",
                () => DOLDB<DbAccountRealmLoyaltyContact>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyaltyContact.AccountName)).IsEqualTo(normalizedAccountName)
                            .And(DB.Column(nameof(DbAccountRealmLoyaltyContact.Realm)).IsEqualTo(realm)))
                    .Select(contact => NormalizeAccountName(contact.ContactAccountName))
                    .Where(contactAccountName => !string.IsNullOrWhiteSpace(contactAccountName))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count());
        }

        private static string GetContactKey(DbAccountRealmLoyaltyContact contact)
        {
            return GetContactKey(contact.AccountName, contact.ContactAccountName, contact.Realm);
        }

        private static string GetContactKey(string accountName, string contactAccountName, int realm)
        {
            return $"{NormalizeAccountName(accountName)}:{realm}:{NormalizeAccountName(contactAccountName)}";
        }

        private static string NormalizeAccountName(string accountName)
        {
            return string.IsNullOrWhiteSpace(accountName) ? string.Empty : accountName.Trim().ToLowerInvariant();
        }

        private static T TraceSlowQuery<T>(string operation, string context, Func<T> query)
        {
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                return query();
            }
            finally
            {
                long elapsedMs = watch.ElapsedMilliseconds;
                if (elapsedMs >= SlowQueryWarningMilliseconds)
                {
                    log.WarnFormat(
                        "[REALM_LOYALTY_SLOW_DB] {0} took {1}ms. {2}",
                        operation,
                        elapsedMs,
                        context);
                }
            }
        }

        internal static List<RealmLoyaltyPerk> GetPerks(int tier)
        {
            return new List<RealmLoyaltyPerk>
            {
                new RealmLoyaltyPerk
                {
                    Tier = 1,
                    TierName = "Loyalist I",
                    Name = "Realm Oath Status",
                    Description = "Display your active realm oath and loyalist rank.",
                    IsUnlocked = tier >= 1
                },
                new RealmLoyaltyPerk
                {
                    Tier = 2,
                    TierName = "Loyalist II",
                    Name = "Loyalist Realm Channel",
                    Description = "Speak with Loyalist II+ realm-mates in your realm.",
                    Command = "/loyalist <message>",
                    IsUnlocked = tier >= 2
                }
            };
        }

        private static DateTime? GetCurrentGroupJoinedAt(IReadOnlyDictionary<string, DateTime> currentGroupJoinedAtByAccount, string accountName)
        {
            if (currentGroupJoinedAtByAccount == null)
                return null;

            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrWhiteSpace(normalizedAccountName))
                return null;

            return currentGroupJoinedAtByAccount.TryGetValue(normalizedAccountName, out DateTime joinedAt) ? joinedAt : null;
        }

        private static void CheckDeviceConflicts(string accountName)
        {
            DbAccountDeviceIdentity device = GetLatestDevice(accountName);
            if (device == null)
                return;

            List<string> accountNames = TraceSlowQuery(
                nameof(CheckDeviceConflicts) + ".DeviceAccounts",
                $"account={NormalizeAccountName(accountName)} hwidHashPresent={!string.IsNullOrWhiteSpace(device.HwidHash)}",
                () => DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                        DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(device.HwidHash))
                    .Select(x => x.AccountName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList());

            if (accountNames.Count < 2)
                return;

            List<DbAccountRealmLoyalty> loyalties = TraceSlowQuery(
                nameof(CheckDeviceConflicts) + ".ActiveLoyalties",
                $"deviceAccounts={accountNames.Count}",
                () => DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyalty.Status)).IsEqualTo(StatusActive))
                    .Where(x => accountNames.Contains(x.AccountName, StringComparer.OrdinalIgnoreCase))
                    .ToList());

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
        public int UniqueSocialContacts { get; set; }
        public int Tier { get; set; }
        public string TierName { get; set; }
        public int SocialContactsRequired { get; set; }
        public int NextTier { get; set; }
        public string NextTierName { get; set; }
        public int NextTierSocialContactsRequired { get; set; }
        public int SocialContactsToNextTier { get; set; }
        public List<RealmLoyaltyPerk> Perks { get; set; } = new();

        public static RealmLoyaltyState Empty()
        {
            return new RealmLoyaltyState
            {
                Status = "None",
                TierName = "Unsworn",
                DeclareBlockedReason = "No account was found.",
                Perks = RealmLoyaltyService.GetPerks(0)
            };
        }

        public static RealmLoyaltyState Disabled()
        {
            return new RealmLoyaltyState
            {
                Status = "Disabled",
                TierName = "Unsworn",
                DeclareBlockedReason = "Realm loyalty is currently disabled.",
                Perks = RealmLoyaltyService.GetPerks(0)
            };
        }
    }

    public class RealmLoyaltyPerk
    {
        public int Tier { get; set; }
        public string TierName { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Command { get; set; }
        public bool IsUnlocked { get; set; }
    }

    internal sealed class RealmLoyaltyGroupMember
    {
        public string AccountName { get; set; }
        public string RawAccountName { get; set; }
        public int Realm { get; set; }
        public DateTime? CurrentGroupJoinedAt { get; set; }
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
