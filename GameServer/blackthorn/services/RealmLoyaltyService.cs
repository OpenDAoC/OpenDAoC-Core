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
        public const string WebsiteHwidHash = AccountDeviceIdentityService.WebsiteHwidHash;

        private static readonly TimeSpan SameRealmCooldown = TimeSpan.FromDays(30);
        private static readonly TimeSpan OtherRealmCooldown = TimeSpan.FromDays(14);
        private static readonly TimeSpan DeviceConflictPlayGrace = TimeSpan.FromMinutes(15);
        private static readonly DateTime DeviceConflictCountdownNotStarted = new DateTime(9999, 12, 31);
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

            DbAccountRealmLoyalty loyalty = GetLoadedOrLatestLoyalty(accountName, player);
            bool hasLoyaltyDevice = AccountDeviceIdentityService.TryGetLatestHwid(accountName, out string hwidHash);
            DbRealmLoyaltyDeviceConflict conflict = hasLoyaltyDevice ? GetOpenConflict(hwidHash) : null;
            bool isActive = loyalty?.Status == StatusActive;
            int loyaltyRealm = isActive ? loyalty.Realm : 0;
            int uniqueSocialContacts = isActive ? GetSocialContactCount(accountName, loyaltyRealm) : 0;
            int loyaltyPoints = isActive ? GetLoyaltyPointTotal(accountName, loyaltyRealm) : 0;
            RealmLoyaltyTierProgress tierProgress = RealmLoyaltyPolicy.GetTierProgress(isActive, loyaltyPoints);
            RealmLoyaltyDailyPointState dailyPointState = isActive
                ? GetDailyPointState(accountName, loyaltyRealm, UtcNow().Date)
                : RealmLoyaltyDailyPointState.Empty();

            return new RealmLoyaltyState
            {
                AccountName = accountName,
                CharacterRealm = player == null ? 0 : (int)player.Realm,
                CharacterLevel = player == null ? 0 : player.Level,
                HasDevice = hasLoyaltyDevice,
                IsActive = isActive,
                Realm = loyaltyRealm,
                Status = loyalty?.Status ?? "None",
                DeclaredAt = loyalty?.DeclaredAt,
                CanRedeclareSameRealmAt = loyalty?.CanRedeclareSameRealmAt,
                CanDeclareOtherRealmAt = loyalty?.CanDeclareOtherRealmAt,
                WarningExpiresAt = IsDeviceConflictCountdownStarted(conflict) ? conflict.WarningExpiresAt : null,
                ConflictStatus = conflict?.Status,
                ConflictSummary = conflict?.ConflictSummary,
                CanDeclare = CanDeclare(accountName, player, loyalty, out string reason),
                DeclareBlockedReason = reason,
                LoyaltyPoints = loyaltyPoints,
                TodayPlayedPoint = dailyPointState.Played,
                TodayGroupedPoint = dailyPointState.Grouped,
                TodayNewContactPoint = dailyPointState.NewContact,
                UniqueSocialContacts = uniqueSocialContacts,
                Tier = tierProgress.Tier,
                TierName = tierProgress.TierName,
                PointsRequired = tierProgress.PointsRequired,
                SocialContactsRequired = tierProgress.PointsRequired,
                NextTier = tierProgress.NextTier,
                NextTierName = tierProgress.NextTierName,
                NextTierPointsRequired = tierProgress.NextTierPointsRequired,
                NextTierSocialContactsRequired = tierProgress.NextTierPointsRequired,
                PointsToNextTier = tierProgress.PointsToNextTier,
                SocialContactsToNextTier = tierProgress.PointsToNextTier,
                Perks = GetPerks(tierProgress.Tier)
            };
        }

        public static bool IsLoyalTo(GameClient client, eRealm realm)
        {
            if (!IsEnabled || client?.Account == null)
                return false;

            DbAccountRealmLoyalty loyalty = GetLoadedOrLatestLoyalty(client.Account.Name, client.Player);
            return loyalty?.Status == StatusActive && loyalty.Realm == (int)realm;
        }

        public static void LoadForPlayer(BTPlayer player)
        {
            string accountName = player?.Client?.Account?.Name ?? player?.DBCharacter?.AccountName;
            if (string.IsNullOrWhiteSpace(accountName))
                return;

            player.RealmLoyalty = GetLatestLoyalty(accountName);
            player.RealmLoyaltyLoaded = true;
        }

        public static bool TryGetActiveLoyaltyRealmAtOrAboveTier(string accountName, int minimumTier, out eRealm realm)
        {
            realm = eRealm.None;

            if (!IsEnabled || minimumTier < 1 || string.IsNullOrWhiteSpace(accountName))
                return false;

            DbAccountRealmLoyalty loyalty = GetLatestLoyalty(accountName);
            if (loyalty?.Status != StatusActive)
                return false;

            int loyaltyPoints = GetLoyaltyPointTotal(accountName, loyalty.Realm);
            if (RealmLoyaltyPolicy.GetTierProgress(true, loyaltyPoints).Tier < minimumTier)
                return false;

            realm = (eRealm)loyalty.Realm;
            return true;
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
            Dictionary<string, int> loyaltyPointTotals = TraceSlowQuery(
                nameof(GetLoyalAccountNamesAtOrAboveTier) + ".LoyaltyPointTotals",
                $"realm={(int)realm} candidateAccounts={candidateAccounts.Count} minimumTier={minimumTier}",
                () => DOLDB<DbAccountRealmLoyaltyDailyPoint>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyaltyDailyPoint.AccountName)).IsIn(candidateAccounts)
                            .And(DB.Column(nameof(DbAccountRealmLoyaltyDailyPoint.Realm)).IsEqualTo((int)realm)))
                    .GroupBy(point => NormalizeAccountName(point.AccountName), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .Sum(point => GetDailyPointValue(point)),
                        StringComparer.OrdinalIgnoreCase));

            return candidateAccounts
                .Where(accountName =>
                {
                    loyaltyPointTotals.TryGetValue(accountName, out int loyaltyPoints);
                    return RealmLoyaltyPolicy.GetTierProgress(true, loyaltyPoints).Tier >= minimumTier;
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
            DbAccountRealmLoyalty latest = GetLoadedOrLatestLoyalty(accountName, player);
            return CanDeclare(accountName, player, latest, out reason);
        }

        private static bool CanDeclare(string accountName, GamePlayer player, DbAccountRealmLoyalty latest, out string reason)
        {
            if (!IsEnabled)
            {
                reason = "Realm loyalty is currently disabled.";
                return false;
            }

            reason = null;
            AccountDeviceIdentityService.TryGetLatestHwid(accountName, out string hwidHash);
            RealmLoyaltyPolicyResult result = RealmLoyaltyPolicy.CanDeclare(new RealmLoyaltyDeclarationContext
            {
                HasPlayer = player != null,
                PlayerLevel = player?.Level ?? 0,
                PlayerRealm = player == null ? (int)eRealm.None : (int)player.Realm,
                HasLauncherDevice = IsRealmLoyaltyLauncherDevice(hwidHash),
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
            if (client.Player is BTPlayer btPlayer)
            {
                btPlayer.RealmLoyalty = loyalty;
                btPlayer.RealmLoyaltyLoaded = true;
                SpecSwapService.EnsureUnlockedSpecRows(btPlayer);
            }
            AwardDailyPoint(client.Account.Name, (int)client.Player.Realm, RealmLoyaltyPointKind.Played);
            CheckDeviceConflicts(client.Account.Name);

            return RealmLoyaltyActionResult.Ok($"You have declared loyalty to {GlobalConstants.RealmToName(client.Player.Realm)}.");
        }

        public static void RecordDailyPlay(GamePlayer player)
        {
            if (!IsEnabled || player?.Client?.Account == null || player.Realm == eRealm.None)
                return;

            DbAccountRealmLoyalty loyalty = GetLoadedOrActiveLoyalty(player.Client.Account.Name, player);
            if (loyalty == null || loyalty.Realm != (int)player.Realm)
                return;

            AwardDailyPoint(player.Client.Account.Name, (int)player.Realm, RealmLoyaltyPointKind.Played);
        }

        public static void RecordWorldEntry(GamePlayer player)
        {
            if (!IsEnabled || player?.Client?.Account == null || player.Realm == eRealm.None)
                return;

            RecordForeignRealmConflictPlay(player.Client.Account.Name, player.Realm, player);
        }

        public static RealmLoyaltyActionResult Break(GameClient client)
        {
            if (!IsEnabled)
                return RealmLoyaltyActionResult.Fail("Realm loyalty is currently disabled.");

            if (client?.Account == null)
                return RealmLoyaltyActionResult.Fail("No account was found.");

            DbAccountRealmLoyalty loyalty = GetLoadedOrActiveLoyalty(client.Account.Name, client.Player);
            if (loyalty == null)
                return RealmLoyaltyActionResult.Fail("This account has not declared realm loyalty.");

            DateTime now = UtcNow();
            loyalty.Status = StatusBroken;
            loyalty.BrokenAt = now;
            loyalty.CanRedeclareSameRealmAt = now.Add(SameRealmCooldown);
            loyalty.CanDeclareOtherRealmAt = now.Add(OtherRealmCooldown);
            GameServer.Database.SaveObject(loyalty);
            if (client.Player is BTPlayer btPlayer)
            {
                btPlayer.RealmLoyalty = loyalty;
                btPlayer.RealmLoyaltyLoaded = true;
            }

            return RealmLoyaltyActionResult.Ok($"Your realm loyalty has been broken. You may return to {GlobalConstants.RealmToName((eRealm)loyalty.Realm)} after 30 days, or declare another realm after 14 days.");
        }

        public static void RecordDevice(string accountName, string hwidHash, string ipAddress, string launcherVersion, string operatingSystem)
        {
            DbAccountDeviceIdentity device = AccountDeviceIdentityService.RecordDevice(accountName, hwidHash, ipAddress, launcherVersion, operatingSystem);

            if (IsEnabled && device != null)
                CheckDeviceConflicts(device.AccountName);
        }

        public static bool IsRealmLoyaltyLauncherDevice(string hwidHash)
        {
            return AccountDeviceIdentityService.IsLauncherDevice(hwidHash);
        }

        public static bool IsCharacterAllowed(GameClient client, DbCoreCharacter character, out string reason)
        {
            reason = null;
            if (!IsEnabled)
                return true;

            if (client?.Account == null || character == null || client.Account.PrivLevel > 1)
                return true;

            DbAccountRealmLoyalty loyalty = GetLoadedOrActiveLoyalty(client.Account.Name, client.Player);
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

            AwardDailyGroupedPoints(loyalMembers, groupMembers, now);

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
                    AwardDailyPoint(member.AccountName, member.Realm, RealmLoyaltyPointKind.NewContact);
                }
            }
        }

        private static void AwardDailyGroupedPoints(List<RealmLoyaltyGroupMember> loyalMembers, List<RealmLoyaltyGroupMember> groupMembers, DateTime now)
        {
            foreach (RealmLoyaltyGroupMember member in loyalMembers)
            {
                int qualifyingRealmMates = groupMembers.Count(contactMember =>
                    !string.Equals(member.AccountName, contactMember.AccountName, StringComparison.OrdinalIgnoreCase)
                    && member.Realm == contactMember.Realm
                    && HasEnoughSharedGroupTime(member, contactMember, now));

                if (qualifyingRealmMates >= 2)
                    AwardDailyPoint(member.AccountName, member.Realm, RealmLoyaltyPointKind.Grouped);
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

        private static DbAccountRealmLoyalty GetLoadedOrLatestLoyalty(string accountName, GamePlayer player)
        {
            if (player is BTPlayer btPlayer
                && btPlayer.RealmLoyaltyLoaded
                && string.Equals(btPlayer.Client?.Account?.Name ?? btPlayer.DBCharacter?.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
            {
                return btPlayer.RealmLoyalty;
            }

            return GetLatestLoyalty(accountName);
        }

        private static DbAccountRealmLoyalty GetLoadedOrActiveLoyalty(string accountName, GamePlayer player)
        {
            DbAccountRealmLoyalty loyalty = GetLoadedOrLatestLoyalty(accountName, player);
            return loyalty?.Status == StatusActive ? loyalty : null;
        }

        private static void UpdateRevokedOnlinePlayerLoyalty(string accountName, DbAccountRealmLoyalty loyalty)
        {
            foreach (GameClient onlineClient in ClientService.Instance.GetClients())
            {
                if (onlineClient?.Player is BTPlayer btPlayer
                    && string.Equals(onlineClient.Account?.Name, accountName, StringComparison.OrdinalIgnoreCase))
                {
                    btPlayer.RealmLoyalty = loyalty;
                    btPlayer.RealmLoyaltyLoaded = true;
                }
            }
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
                },
                new RealmLoyaltyPerk
                {
                    Tier = 1,
                    TierName = "Loyalist I",
                    Name = "Third Spec Swap",
                    Description = "Enables the third specialization page while loyal. It costs 25 gold until your second invested respec stone.",
                    Command = "/spec swap 3",
                    IsUnlocked = tier >= 1
                }
            };
        }

        private static int GetLoyaltyPointTotal(string accountName, int realm)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrWhiteSpace(normalizedAccountName) || realm == 0)
                return 0;

            return TraceSlowQuery(
                nameof(GetLoyaltyPointTotal),
                $"account={normalizedAccountName} realm={realm}",
                () => DOLDB<DbAccountRealmLoyaltyDailyPoint>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyaltyDailyPoint.AccountName)).IsEqualTo(normalizedAccountName))
                    .Where(point => point.Realm == realm)
                    .Sum(GetDailyPointValue));
        }

        private static RealmLoyaltyDailyPointState GetDailyPointState(string accountName, int realm, DateTime earnedDate)
        {
            DbAccountRealmLoyaltyDailyPoint point = GetDailyPoint(accountName, realm, earnedDate);
            if (point == null)
                return RealmLoyaltyDailyPointState.Empty();

            return new RealmLoyaltyDailyPointState
            {
                Played = point.Played,
                Grouped = point.Grouped,
                NewContact = point.NewContact
            };
        }

        private static void AwardDailyPoint(string accountName, int realm, RealmLoyaltyPointKind kind)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrWhiteSpace(normalizedAccountName) || realm == 0)
                return;

            DateTime now = UtcNow();
            DbAccountRealmLoyaltyDailyPoint point = GetDailyPoint(normalizedAccountName, realm, now.Date);
            if (point == null)
            {
                point = new DbAccountRealmLoyaltyDailyPoint
                {
                    AccountName = normalizedAccountName,
                    Realm = realm,
                    EarnedDate = now.Date
                };
                GameServer.Database.AddObject(point);
            }

            bool changed = kind switch
            {
                RealmLoyaltyPointKind.Played when !point.Played => point.Played = true,
                RealmLoyaltyPointKind.Grouped when !point.Grouped => point.Grouped = true,
                RealmLoyaltyPointKind.NewContact when !point.NewContact => point.NewContact = true,
                _ => false
            };

            if (!changed)
                return;

            point.UpdatedAt = now;
            GameServer.Database.SaveObject(point);
        }

        private static DbAccountRealmLoyaltyDailyPoint GetDailyPoint(string accountName, int realm, DateTime earnedDate)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
            if (string.IsNullOrWhiteSpace(normalizedAccountName) || realm == 0)
                return null;

            return TraceSlowQuery(
                nameof(GetDailyPoint),
                $"account={normalizedAccountName} realm={realm} earnedDate={earnedDate:yyyy-MM-dd}",
                () => GameServer.Database.SelectObject<DbAccountRealmLoyaltyDailyPoint>(
                    DB.Column(nameof(DbAccountRealmLoyaltyDailyPoint.AccountName)).IsEqualTo(normalizedAccountName)
                        .And(DB.Column(nameof(DbAccountRealmLoyaltyDailyPoint.Realm)).IsEqualTo(realm))
                        .And(DB.Column(nameof(DbAccountRealmLoyaltyDailyPoint.EarnedDate)).IsEqualTo(earnedDate.Date))));
        }

        private static int GetDailyPointValue(DbAccountRealmLoyaltyDailyPoint point)
        {
            if (point == null)
                return 0;

            return (point.Played ? 1 : 0) + (point.Grouped ? 1 : 0) + (point.NewContact ? 1 : 0);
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
            if (!AccountDeviceIdentityService.TryGetLatestHwid(accountName, out string hwidHash))
                return;

            List<string> accountNames = TraceSlowQuery(
                nameof(CheckDeviceConflicts) + ".DeviceAccounts",
                $"account={NormalizeAccountName(accountName)} hwidHashPresent={!string.IsNullOrWhiteSpace(hwidHash)}",
                () => DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                        DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(hwidHash))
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

            DbRealmLoyaltyDeviceConflict conflict = GetOpenConflict(hwidHash);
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
            if (conflict == null)
            {
                conflict = new DbRealmLoyaltyDeviceConflict
                {
                    HwidHash = hwidHash,
                    FirstDetectedAt = now,
                    WarningExpiresAt = DeviceConflictCountdownNotStarted,
                    Status = ConflictStatusWarning
                };
                GameServer.Database.AddObject(conflict);
            }

            conflict.ConflictSummary = summary;
            GameServer.Database.SaveObject(conflict);
        }

        private static void RecordForeignRealmConflictPlay(string accountName, eRealm playingRealm, GamePlayer player)
        {
            if (!AccountDeviceIdentityService.TryGetLatestHwid(accountName, out string hwidHash))
                return;

            List<string> accountNames = GetDeviceAccountNames(hwidHash, accountName);
            if (accountNames.Count < 1)
                return;

            List<DbAccountRealmLoyalty> loyalties = GetActiveDeviceLoyalties(accountNames);
            List<DbAccountRealmLoyalty> foreignLoyalties = loyalties
                .Where(loyalty => loyalty.Realm != (int)playingRealm)
                .ToList();

            if (foreignLoyalties.Count == 0)
                return;

            DateTime now = UtcNow();
            DbRealmLoyaltyDeviceConflict conflict = GetOpenConflict(hwidHash);
            string summary = BuildConflictSummary(loyalties, accountName, playingRealm);
            bool countdownStarted = IsDeviceConflictCountdownStarted(conflict);
            RealmLoyaltyConflictAction action = RealmLoyaltyPolicy.GetForeignRealmPlayAction(
                true,
                countdownStarted,
                conflict?.WarningExpiresAt ?? DeviceConflictCountdownNotStarted,
                now);

            if (action == RealmLoyaltyConflictAction.Revoke)
            {
                RevokeConflictingLoyalties(conflict, foreignLoyalties, summary);
                return;
            }

            if (conflict == null)
            {
                conflict = new DbRealmLoyaltyDeviceConflict
                {
                    HwidHash = hwidHash,
                    FirstDetectedAt = now,
                    Status = ConflictStatusWarning
                };
                GameServer.Database.AddObject(conflict);
            }

            if (!countdownStarted)
            {
                conflict.FirstDetectedAt = now;
                conflict.WarningExpiresAt = now.Add(DeviceConflictPlayGrace);
            }

            conflict.ConflictSummary = summary;
            GameServer.Database.SaveObject(conflict);

            TimeSpan remaining = conflict.WarningExpiresAt - now;
            if (remaining < TimeSpan.Zero)
                remaining = TimeSpan.Zero;

            player.Out.SendMessage(
                $"Realm loyalty warning: this device has active loyalty to another realm. Playing {GlobalConstants.RealmToName(playingRealm)} for {Math.Ceiling(remaining.TotalMinutes)} more minute(s) may revoke that loyalty.",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);
        }

        private static List<string> GetDeviceAccountNames(string hwidHash, string accountName)
        {
            List<string> accountNames = TraceSlowQuery(
                nameof(GetDeviceAccountNames),
                $"account={NormalizeAccountName(accountName)} hwidHashPresent={!string.IsNullOrWhiteSpace(hwidHash)}",
                () => DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                        DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(hwidHash))
                    .Select(x => x.AccountName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList());

            if (!string.IsNullOrWhiteSpace(accountName)
                && !accountNames.Contains(accountName, StringComparer.OrdinalIgnoreCase))
            {
                accountNames.Add(accountName);
            }

            return accountNames;
        }

        private static List<DbAccountRealmLoyalty> GetActiveDeviceLoyalties(List<string> accountNames)
        {
            if (accountNames == null || accountNames.Count == 0)
                return new List<DbAccountRealmLoyalty>();

            return TraceSlowQuery(
                nameof(GetActiveDeviceLoyalties),
                $"deviceAccounts={accountNames.Count}",
                () => DOLDB<DbAccountRealmLoyalty>.SelectObjects(
                        DB.Column(nameof(DbAccountRealmLoyalty.Status)).IsEqualTo(StatusActive))
                    .Where(x => accountNames.Contains(x.AccountName, StringComparer.OrdinalIgnoreCase))
                    .ToList());
        }

        private static string BuildConflictSummary(List<DbAccountRealmLoyalty> loyalties, string playingAccountName, eRealm playingRealm)
        {
            string loyaltySummary = string.Join(", ", loyalties.Select(x => $"{x.AccountName}:{GlobalConstants.RealmToName((eRealm)x.Realm)}"));
            string playingSummary = $"{playingAccountName}:{GlobalConstants.RealmToName(playingRealm)} playing";
            return string.IsNullOrWhiteSpace(loyaltySummary) ? playingSummary : $"{loyaltySummary}; {playingSummary}";
        }

        private static bool IsDeviceConflictCountdownStarted(DbRealmLoyaltyDeviceConflict conflict)
        {
            if (conflict == null || conflict.WarningExpiresAt == default || conflict.WarningExpiresAt == DeviceConflictCountdownNotStarted)
                return false;

            return conflict.WarningExpiresAt - conflict.FirstDetectedAt <= DeviceConflictPlayGrace.Add(TimeSpan.FromMinutes(1));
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
                UpdateRevokedOnlinePlayerLoyalty(loyalty.AccountName, loyalty);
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
        public int LoyaltyPoints { get; set; }
        public bool TodayPlayedPoint { get; set; }
        public bool TodayGroupedPoint { get; set; }
        public bool TodayNewContactPoint { get; set; }
        public int UniqueSocialContacts { get; set; }
        public int Tier { get; set; }
        public string TierName { get; set; }
        public int PointsRequired { get; set; }
        public int SocialContactsRequired { get; set; }
        public int NextTier { get; set; }
        public string NextTierName { get; set; }
        public int NextTierPointsRequired { get; set; }
        public int NextTierSocialContactsRequired { get; set; }
        public int PointsToNextTier { get; set; }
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

    internal sealed class RealmLoyaltyDailyPointState
    {
        public bool Played { get; set; }
        public bool Grouped { get; set; }
        public bool NewContact { get; set; }

        public static RealmLoyaltyDailyPointState Empty()
        {
            return new RealmLoyaltyDailyPointState();
        }
    }

    internal enum RealmLoyaltyPointKind
    {
        Played,
        Grouped,
        NewContact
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
