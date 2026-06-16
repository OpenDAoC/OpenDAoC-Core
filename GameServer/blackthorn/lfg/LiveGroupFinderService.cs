using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DOL.Database;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class GroupBonusCalculator
    {
        public static double GetDisplayBonusPercent(IEnumerable<int> classIds, bool isGrouped)
        {
            return GetBreakdown(classIds, isGrouped).totalBonusPercent;
        }

        public static GroupBonusBreakdownDto GetBreakdown(IEnumerable<int> classIds, bool isGrouped)
        {
            var classes = (classIds ?? Enumerable.Empty<int>())
                .Where(classId => classId > 0)
                .ToList();

            if (!isGrouped || classes.Count <= 1)
            {
                return new GroupBonusBreakdownDto
                {
                    memberCount = classes.Count,
                    uniqueClassCount = classes.Distinct().Count(),
                    groupSizeBonusPercent = 0,
                    uniqueClassBonusPercent = 0,
                    totalBonusPercent = 0
                };
            }

            var groupSizeBonuses = ParseGroupSizeBonuses();
            double groupBase = classes.Count <= groupSizeBonuses.Length
                ? groupSizeBonuses[classes.Count - 1]
                : 0;

            int uniqueClassCount = classes.Distinct().Count();
            double uniqueClassBonus = uniqueClassCount * Properties.UNIQUE_CLASS_XP_BONUS;

            return new GroupBonusBreakdownDto
            {
                memberCount = classes.Count,
                uniqueClassCount = uniqueClassCount,
                groupSizeBonusPercent = groupBase,
                uniqueClassBonusPercent = uniqueClassBonus,
                totalBonusPercent = groupBase + uniqueClassBonus
            };
        }

        private static double[] ParseGroupSizeBonuses()
        {
            try
            {
                return (Properties.GROUP_SIZE_XP_BONUS ?? string.Empty)
                    .Split(',')
                    .Select(value => double.Parse(value.Trim(), CultureInfo.InvariantCulture))
                    .ToArray();
            }
            catch
            {
                return new[] { 0.5, 0.35, 0.20, 0.10, 0.05, 0.025, 0.01, 0.01 };
            }
        }
    }

    public sealed class LiveGroupFinderService
    {
        private const int FlagExpirationHours = 4;
        private const int LevelRange = 5;
        private const int MaxBufferSeconds = 60 * 60;
        private const int DeclinePauseSeconds = 5 * 60;
        public const double FullBufferExperienceBonusPercent = 0.20;

        public static LiveGroupFinderService Instance { get; } = new LiveGroupFinderService();

        private LiveGroupFinderService()
        {
        }

        public GroupWindowDto BuildWindow(string accountName, BTPlayer currentPlayer)
        {
            CleanupExpiredFlags();

            List<DbCoreCharacter> myCharacters = LoadAccountCharacters(accountName);
            DbCoreCharacter currentCharacter = currentPlayer?.DBCharacter ?? myCharacters
                .OrderByDescending(character => character.LastPlayed)
                .FirstOrDefault();

            List<DbLfgFlag> myFlags = GetFlagsForAccount(accountName);
            UpdateBufferAccrual(myFlags);
            HashSet<string> myFlaggedCharacterIds = myFlags
                .Select(flag => flag.CharacterId)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, DbLfgFlag> myFlagsByCharacterId = myFlags
                .Where(flag => !string.IsNullOrEmpty(flag.CharacterId))
                .ToDictionary(flag => flag.CharacterId, StringComparer.OrdinalIgnoreCase);

            var groupMembers = BuildGroupMembers(currentPlayer, currentCharacter);
            GroupBonusBreakdownDto currentBonusBreakdown = GroupBonusCalculator.GetBreakdown(
                groupMembers.Select(member => member.classId),
                groupMembers.Count > 1);
            double currentGroupBonus = currentBonusBreakdown.totalBonusPercent;

            foreach (GroupWindowMemberDto member in groupMembers)
            {
                var withoutMemberClasses = groupMembers
                    .Where(candidate => !string.Equals(candidate.characterId, member.characterId, StringComparison.OrdinalIgnoreCase))
                    .Select(candidate => candidate.classId);

                double withoutMemberBonus = GroupBonusCalculator.GetDisplayBonusPercent(
                    withoutMemberClasses,
                    groupMembers.Count - 1 > 1);

                member.bonusContributionPercent = Math.Max(0, currentGroupBonus - withoutMemberBonus);
            }

            var myCharacterDtos = myCharacters
                .OrderByDescending(character => currentCharacter != null && character.ObjectId == currentCharacter.ObjectId)
                .ThenByDescending(character => character.Level)
                .ThenBy(character => character.Name)
                .Select(character => new GroupWindowCharacterDto
                {
                    characterId = character.ObjectId,
                    name = character.Name,
                    level = character.Level,
                    classId = character.Class,
                    realm = character.Realm,
                    isCurrent = currentCharacter != null && character.ObjectId == currentCharacter.ObjectId,
                    isFlaggedLfg = myFlaggedCharacterIds.Contains(character.ObjectId),
                    isOnline = ClientService.Instance.GetPlayerByDBID(character.ObjectId) != null,
                    isGrouped = ClientService.Instance.GetPlayerByDBID(character.ObjectId)?.Group != null,
                    lfgBufferPercent = myFlagsByCharacterId.TryGetValue(character.ObjectId, out DbLfgFlag flag)
                        ? GetBufferPercent(flag)
                        : 0,
                    lfgBufferPausedUntil = myFlagsByCharacterId.TryGetValue(character.ObjectId, out flag)
                        ? GetBufferPausedUntil(flag)
                        : null
                })
                .ToList();

            var visibleCandidates = BuildVisibleCandidates(accountName, currentCharacter, groupMembers, currentBonusBreakdown);

            return new GroupWindowDto
            {
                success = true,
                currentPlayer = currentCharacter == null
                    ? null
                    : new GroupWindowCharacterDto
                    {
                        characterId = currentCharacter.ObjectId,
                        name = currentCharacter.Name,
                        level = currentCharacter.Level,
                        classId = currentCharacter.Class,
                        realm = currentCharacter.Realm,
                        isCurrent = true,
                        isFlaggedLfg = myFlaggedCharacterIds.Contains(currentCharacter.ObjectId),
                        isOnline = currentPlayer != null,
                        isGrouped = currentPlayer?.Group != null,
                        lfgBufferPercent = myFlagsByCharacterId.TryGetValue(currentCharacter.ObjectId, out DbLfgFlag flag)
                            ? GetBufferPercent(flag)
                            : 0,
                        lfgBufferPausedUntil = myFlagsByCharacterId.TryGetValue(currentCharacter.ObjectId, out flag)
                            ? GetBufferPausedUntil(flag)
                            : null
                    },
                group = new GroupWindowGroupDto
                {
                    memberCount = groupMembers.Count,
                    bonusPercent = currentGroupBonus,
                    bonusBreakdown = currentBonusBreakdown,
                    lfgBufferBonusPercent = GetLfgBufferExperienceBonusPercent(groupMembers.Select(member => member.characterId)),
                    isFull = groupMembers.Count >= 8,
                    members = groupMembers
                },
                myCharacters = myCharacterDtos,
                lfgCandidates = visibleCandidates
            };
        }

        public GroupWindowDto ReplaceFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds, string note)
        {
            if (currentPlayer?.Group != null)
            {
                return new GroupWindowDto
                {
                    success = false,
                    error = "You cannot flag characters as LFG while you are in a group."
                };
            }

            List<DbCoreCharacter> myCharacters = LoadAccountCharacters(accountName);
            Dictionary<string, DbCoreCharacter> charactersById = myCharacters
                .Where(character => !string.IsNullOrEmpty(character.ObjectId))
                .ToDictionary(character => character.ObjectId, StringComparer.OrdinalIgnoreCase);

            HashSet<string> requestedIds = (characterIds ?? Enumerable.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (requestedIds.Any(id => !charactersById.ContainsKey(id)))
            {
                return new GroupWindowDto
                {
                    success = false,
                    error = "One or more selected characters were not found on this account."
                };
            }

            List<DbLfgFlag> existingFlags = GetFlagsForAccount(accountName);
            DateTime now = DateTime.UtcNow;
            string flaggedByCharacterId = currentPlayer?.InternalID;

            foreach (DbLfgFlag flag in existingFlags.Where(flag => !requestedIds.Contains(flag.CharacterId)).ToList())
            {
                GameServer.Database.DeleteObject(flag);
            }

            foreach (string characterId in requestedIds)
            {
                DbCoreCharacter character = charactersById[characterId];
                DbLfgFlag flag = existingFlags.FirstOrDefault(existing =>
                    string.Equals(existing.CharacterId, characterId, StringComparison.OrdinalIgnoreCase));

                if (flag == null)
                {
                    flag = new DbLfgFlag
                    {
                        ObjectId = Guid.NewGuid().ToString(),
                        CharacterId = character.ObjectId,
                        AccountName = accountName
                    };
                    GameServer.Database.AddObject(flag);
                }

                flag.CharacterName = character.Name;
                flag.Level = character.Level;
                flag.ClassId = character.Class;
                flag.Realm = character.Realm;
                    flag.FlaggedByCharacterId = flaggedByCharacterId;
                    flag.FlaggedAt = now;
                    flag.ExpiresAt = now.AddHours(FlagExpirationHours);
                    if (flag.LastBufferTickAt == DateTime.MinValue)
                        flag.LastBufferTickAt = now;
                    flag.Note = note;
                    GameServer.Database.SaveObject(flag);
                }

            return BuildWindow(accountName, currentPlayer);
        }

        public GroupWindowDto RemoveFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds)
        {
            HashSet<string> requestedIds = (characterIds ?? Enumerable.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            IEnumerable<DbLfgFlag> flags = GetFlagsForAccount(accountName);
            if (requestedIds.Count > 0)
            {
                flags = flags.Where(flag => requestedIds.Contains(flag.CharacterId));
            }

            foreach (DbLfgFlag flag in flags.ToList())
            {
                GameServer.Database.DeleteObject(flag);
            }

            return BuildWindow(accountName, currentPlayer);
        }

        private List<GroupWindowCandidateDto> BuildVisibleCandidates(
            string accountName,
            DbCoreCharacter currentCharacter,
            List<GroupWindowMemberDto> groupMembers,
            GroupBonusBreakdownDto currentBonusBreakdown)
        {
            if (currentCharacter == null)
                return new List<GroupWindowCandidateDto>();

            int realm = currentCharacter.Realm;
            List<DbLfgFlag> activeFlags = GameServer.Database
                .SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.Realm)).IsEqualTo(realm))
                .Where(flag => flag.ExpiresAt > DateTime.UtcNow)
                .Where(flag => !string.Equals(flag.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            UpdateBufferAccrual(activeFlags);

            HashSet<string> groupedFlagAccounts = activeFlags
                .GroupBy(flag => flag.AccountName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Any(flag => ClientService.Instance.GetPlayerByDBID(flag.CharacterId)?.Group != null))
                .Select(group => group.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            HashSet<string> currentGroupMemberIds = groupMembers
                .Select(member => member.characterId)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var groupClassIds = groupMembers.Select(member => member.classId).Where(classId => classId > 0).ToList();
            bool canAddToGroup = groupMembers.Count < 8;
            double currentGroupBonus = currentBonusBreakdown?.totalBonusPercent ?? 0;

            return activeFlags
                .Where(flag => !groupedFlagAccounts.Contains(flag.AccountName ?? string.Empty))
                .Where(flag => !currentGroupMemberIds.Contains(flag.CharacterId))
                .Where(flag => IsInLevelRange(flag.Level, currentCharacter.Level, groupMembers))
                .OrderByDescending(flag => ClientService.Instance.GetPlayerByDBID(flag.CharacterId) != null)
                .ThenBy(flag => Math.Abs(flag.Level - currentCharacter.Level))
                .ThenBy(flag => flag.CharacterName)
                .Select(flag =>
                {
                    List<int> projectedClassIds = groupClassIds.Concat(new[] { flag.ClassId }).ToList();
                    GroupBonusBreakdownDto projectedBreakdown = canAddToGroup
                        ? GroupBonusCalculator.GetBreakdown(projectedClassIds, projectedClassIds.Count > 1)
                        : currentBonusBreakdown;
                    double projectedBonus = projectedBreakdown?.totalBonusPercent ?? currentGroupBonus;

                    return new GroupWindowCandidateDto
                    {
                        characterId = flag.CharacterId,
                        name = flag.CharacterName,
                        level = flag.Level,
                        classId = flag.ClassId,
                        realm = flag.Realm,
                        accountContactCharacterName = GetContactCharacterName(flag),
                        flaggedAt = AsUtc(flag.FlaggedAt),
                        expiresAt = AsUtc(flag.ExpiresAt),
                        note = flag.Note,
                        projectedBonusPercent = projectedBonus,
                        currentBonusBreakdown = currentBonusBreakdown,
                        projectedBonusBreakdown = projectedBreakdown,
                        bonusDeltaPercent = Math.Max(0, projectedBonus - currentGroupBonus),
                        lfgBufferPercent = GetBufferPercent(flag),
                        lfgBufferPausedUntil = GetBufferPausedUntil(flag),
                        isOnline = ClientService.Instance.GetPlayerByDBID(flag.CharacterId) != null,
                        canInvite = canAddToGroup
                    };
                })
                .ToList();
        }

        private static bool IsInLevelRange(int candidateLevel, int currentLevel, List<GroupWindowMemberDto> groupMembers)
        {
            if (groupMembers.Count <= 1)
                return Math.Abs(candidateLevel - currentLevel) <= LevelRange;

            int minLevel = groupMembers.Min(member => member.level);
            int maxLevel = groupMembers.Max(member => member.level);
            return candidateLevel >= minLevel - LevelRange && candidateLevel <= maxLevel + LevelRange;
        }

        private static string GetContactCharacterName(DbLfgFlag flag)
        {
            GameClient client = ClientService.Instance.GetClientFromAccountName(flag.AccountName);
            if (!string.IsNullOrWhiteSpace(client?.Player?.Name))
                return client.Player.Name;

            return flag.CharacterName;
        }

        public void RecordGroupInviteDeclined(GamePlayer player)
        {
            if (player == null || string.IsNullOrEmpty(player.InternalID))
                return;

            DbLfgFlag flag = GameServer.Database.SelectObject<DbLfgFlag>(
                DB.Column(nameof(DbLfgFlag.CharacterId)).IsEqualTo(player.InternalID));

            if (flag == null)
                return;

            DateTime now = DateTime.UtcNow;
            UpdateBufferAccrual(flag, now);
            flag.LastGroupInviteDeclinedAt = now;
            flag.LastBufferTickAt = now;
            GameServer.Database.SaveObject(flag);
        }

        public double GetLfgBufferExperienceBonusPercent(IEnumerable<string> characterIds)
        {
            HashSet<string> ids = (characterIds ?? Enumerable.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (ids.Count == 0)
                return 0;

            List<DbLfgFlag> flags = GameServer.Database
                .SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.ExpiresAt)).IsGreaterThan(DateTime.UtcNow))
                .Where(flag => ids.Contains(flag.CharacterId))
                .ToList();

            UpdateBufferAccrual(flags);

            return flags.Any(flag => flag.BufferSeconds >= MaxBufferSeconds)
                ? FullBufferExperienceBonusPercent
                : 0;
        }

        private static void UpdateBufferAccrual(IEnumerable<DbLfgFlag> flags)
        {
            DateTime now = DateTime.UtcNow;

            foreach (DbLfgFlag flag in flags ?? Enumerable.Empty<DbLfgFlag>())
                UpdateBufferAccrual(flag, now);
        }

        private static void UpdateBufferAccrual(DbLfgFlag flag, DateTime now)
        {
            if (flag == null)
                return;

            if (flag.LastBufferTickAt == DateTime.MinValue)
                flag.LastBufferTickAt = flag.FlaggedAt == DateTime.MinValue ? now : flag.FlaggedAt;

            if (flag.BufferSeconds >= MaxBufferSeconds)
            {
                flag.BufferSeconds = MaxBufferSeconds;
                flag.LastBufferTickAt = now;
                GameServer.Database.SaveObject(flag);
                return;
            }

            if (IsBufferPaused(flag, now))
            {
                flag.LastBufferTickAt = now;
                GameServer.Database.SaveObject(flag);
                return;
            }

            GamePlayer player = ClientService.Instance.GetPlayerByDBID(flag.CharacterId);
            if (player == null || player.Group != null)
            {
                flag.LastBufferTickAt = now;
                GameServer.Database.SaveObject(flag);
                return;
            }

            int elapsedSeconds = (int)Math.Floor((now - AsUtc(flag.LastBufferTickAt)).TotalSeconds);
            if (elapsedSeconds <= 0)
                return;

            flag.BufferSeconds = Math.Min(MaxBufferSeconds, flag.BufferSeconds + elapsedSeconds);
            flag.LastBufferTickAt = now;
            GameServer.Database.SaveObject(flag);
        }

        private static double GetBufferPercent(DbLfgFlag flag)
        {
            if (flag == null)
                return 0;

            return Math.Clamp((double)flag.BufferSeconds / MaxBufferSeconds, 0, 1);
        }

        private static DateTime? GetBufferPausedUntil(DbLfgFlag flag)
        {
            if (flag == null || flag.LastGroupInviteDeclinedAt == DateTime.MinValue)
                return null;

            DateTime pausedUntil = AsUtc(flag.LastGroupInviteDeclinedAt).AddSeconds(DeclinePauseSeconds);
            return pausedUntil > DateTime.UtcNow ? pausedUntil : null;
        }

        private static bool IsBufferPaused(DbLfgFlag flag, DateTime now)
        {
            if (flag.LastGroupInviteDeclinedAt == DateTime.MinValue)
                return false;

            return AsUtc(flag.LastGroupInviteDeclinedAt).AddSeconds(DeclinePauseSeconds) > now;
        }

        private static List<GroupWindowMemberDto> BuildGroupMembers(BTPlayer currentPlayer, DbCoreCharacter currentCharacter)
        {
            if (currentPlayer?.Group != null)
            {
                return currentPlayer.Group.GetPlayersInTheGroup()
                    .OfType<GamePlayer>()
                    .Select(player => new GroupWindowMemberDto
                    {
                        characterId = player.InternalID,
                        name = player.Name,
                        level = player.Level,
                        classId = player.CharacterClass?.ID ?? 0,
                        realm = (int)player.Realm,
                        isLeader = currentPlayer.Group.Leader == player,
                        isMe = currentPlayer.InternalID == player.InternalID,
                        isOnline = true,
                        bonusContributionPercent = 0
                    })
                    .OrderByDescending(member => member.isLeader)
                    .ThenByDescending(member => member.isMe)
                    .ThenBy(member => member.name)
                    .ToList();
            }

            if (currentCharacter == null)
                return new List<GroupWindowMemberDto>();

            return new List<GroupWindowMemberDto>
            {
                new GroupWindowMemberDto
                {
                    characterId = currentCharacter.ObjectId,
                    name = currentCharacter.Name,
                    level = currentCharacter.Level,
                    classId = currentCharacter.Class,
                    realm = currentCharacter.Realm,
                    isLeader = true,
                    isMe = true,
                    isOnline = currentPlayer != null,
                    bonusContributionPercent = 0
                }
            };
        }

        private static List<DbCoreCharacter> LoadAccountCharacters(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return new List<DbCoreCharacter>();

            return GameServer.Database
                .SelectObjects<DbCoreCharacter>(DB.Column(nameof(DbCoreCharacter.AccountName)).IsEqualTo(accountName))
                .ToList();
        }

        private static List<DbLfgFlag> GetFlagsForAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return new List<DbLfgFlag>();

            return GameServer.Database
                .SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.AccountName)).IsEqualTo(accountName))
                .Where(flag => flag.ExpiresAt > DateTime.UtcNow)
                .ToList();
        }

        private static void CleanupExpiredFlags()
        {
            List<DbLfgFlag> expiredFlags = GameServer.Database
                .SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.ExpiresAt)).IsLessOrEqualTo(DateTime.UtcNow))
                .ToList();

            if (expiredFlags.Count > 0)
                GameServer.Database.DeleteObject(expiredFlags);
        }

        private static DateTime AsUtc(DateTime value)
        {
            return value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }
    }

    public class GroupWindowDto
    {
        public bool success { get; set; }
        public string error { get; set; }
        public GroupWindowCharacterDto currentPlayer { get; set; }
        public GroupWindowGroupDto group { get; set; }
        public List<GroupWindowCharacterDto> myCharacters { get; set; } = new List<GroupWindowCharacterDto>();
        public List<GroupWindowCandidateDto> lfgCandidates { get; set; } = new List<GroupWindowCandidateDto>();
    }

    public class GroupWindowGroupDto
    {
        public int memberCount { get; set; }
        public double bonusPercent { get; set; }
        public GroupBonusBreakdownDto bonusBreakdown { get; set; }
        public double lfgBufferBonusPercent { get; set; }
        public bool isFull { get; set; }
        public List<GroupWindowMemberDto> members { get; set; } = new List<GroupWindowMemberDto>();
    }

    public class GroupBonusBreakdownDto
    {
        public int memberCount { get; set; }
        public int uniqueClassCount { get; set; }
        public double groupSizeBonusPercent { get; set; }
        public double uniqueClassBonusPercent { get; set; }
        public double totalBonusPercent { get; set; }
    }

    public class GroupWindowCharacterDto
    {
        public string characterId { get; set; }
        public string name { get; set; }
        public int level { get; set; }
        public int classId { get; set; }
        public int realm { get; set; }
        public bool isCurrent { get; set; }
        public bool isFlaggedLfg { get; set; }
        public bool isOnline { get; set; }
        public bool isGrouped { get; set; }
        public double lfgBufferPercent { get; set; }
        public DateTime? lfgBufferPausedUntil { get; set; }
    }

    public class GroupWindowMemberDto : GroupWindowCharacterDto
    {
        public bool isLeader { get; set; }
        public bool isMe { get; set; }
        public double bonusContributionPercent { get; set; }
    }

    public class GroupWindowCandidateDto : GroupWindowCharacterDto
    {
        public string accountContactCharacterName { get; set; }
        public DateTime flaggedAt { get; set; }
        public DateTime expiresAt { get; set; }
        public string note { get; set; }
        public double projectedBonusPercent { get; set; }
        public GroupBonusBreakdownDto currentBonusBreakdown { get; set; }
        public GroupBonusBreakdownDto projectedBonusBreakdown { get; set; }
        public double bonusDeltaPercent { get; set; }
        public bool canInvite { get; set; }
    }
}
