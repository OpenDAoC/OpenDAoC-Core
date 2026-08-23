using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;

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
            List<int> classes = new();
            HashSet<int> uniqueClasses = new();
            if (classIds != null)
            {
                foreach (int classId in classIds)
                {
                    if (classId <= 0)
                    {
                        continue;
                    }

                    classes.Add(classId);
                    uniqueClasses.Add(classId);
                }
            }

            if (!isGrouped || classes.Count <= 1)
            {
                return new GroupBonusBreakdownDto
                {
                    memberCount = classes.Count,
                    uniqueClassCount = uniqueClasses.Count,
                    groupSizeBonusPercent = classes.Count == 1 ? Properties.SOLO_XP_BONUS : 0,
                    groupXpScalingPercent = 1,
                    uniqueClassBonusPercent = 0,
                    totalBonusPercent = classes.Count == 1 ? Properties.SOLO_XP_BONUS : 0
                };
            }

            int uniqueClassCount = uniqueClasses.Count;
            double uniqueClassBonus = uniqueClassCount * Properties.UNIQUE_CLASS_XP_BONUS;
            double groupXpScaling = ServerRules.GroupExperienceScaling.GetFactor(
                classes.Count,
                Properties.GROUP_XP_SCALING);

            return new GroupBonusBreakdownDto
            {
                memberCount = classes.Count,
                uniqueClassCount = uniqueClassCount,
                groupSizeBonusPercent = 0,
                groupXpScalingPercent = groupXpScaling,
                uniqueClassBonusPercent = uniqueClassBonus,
                totalBonusPercent = uniqueClassBonus
            };
        }

        public static GroupBonusBreakdownDto GetBreakdown(ReadOnlySpan<int> classIds, bool isGrouped)
        {
            int memberCount = 0;
            int uniqueClassCount = 0;
            for (int index = 0; index < classIds.Length; index++)
            {
                int classId = classIds[index];
                if (classId <= 0)
                    continue;

                memberCount++;
                bool seen = false;
                for (int previousIndex = 0; previousIndex < index; previousIndex++)
                {
                    if (classIds[previousIndex] == classId)
                    {
                        seen = true;
                        break;
                    }
                }

                if (!seen)
                    uniqueClassCount++;
            }

            if (!isGrouped || memberCount <= 1)
            {
                return new GroupBonusBreakdownDto
                {
                    memberCount = memberCount,
                    uniqueClassCount = uniqueClassCount,
                    groupSizeBonusPercent = memberCount == 1 ? Properties.SOLO_XP_BONUS : 0,
                    groupXpScalingPercent = 1,
                    uniqueClassBonusPercent = 0,
                    totalBonusPercent = memberCount == 1 ? Properties.SOLO_XP_BONUS : 0
                };
            }

            double uniqueClassBonus = uniqueClassCount * Properties.UNIQUE_CLASS_XP_BONUS;
            return new GroupBonusBreakdownDto
            {
                memberCount = memberCount,
                uniqueClassCount = uniqueClassCount,
                groupSizeBonusPercent = 0,
                groupXpScalingPercent = ServerRules.GroupExperienceScaling.GetFactor(
                    memberCount,
                    Properties.GROUP_XP_SCALING),
                uniqueClassBonusPercent = uniqueClassBonus,
                totalBonusPercent = uniqueClassBonus
            };
        }
    }

    public sealed class LiveGroupFinderService
    {
        internal const int FlagExpirationHours = 4;
        private const int LevelRange = 5;
        private const int MaxBufferSeconds = 60 * 60;
        private const int DeclinePauseSeconds = 5 * 60;
        private const int AccountCharacterCacheSeconds = 5 * 60;
        private const int OnlinePlayerSnapshotMilliseconds = 250;
        private const int JoinRequestExpirationSeconds = 10 * 60;
        private const int MaxPurposeLength = 120;
        private const int MaxJoinRequestMessageLength = 200;
        private const string AccountCharacterCacheKeyPrefix = "group_window_characters_";
        public const double FullBufferExperienceBonusPercent = 0.20;
        // Visibility and purpose are intentionally live-only: each newly-created group starts
        // public with no purpose, and its settings are released with the group object.
        private readonly ConditionalWeakTable<Group, GroupSettings> _groupSettings = new();
        // Join requests are live-only as well, keyed by the leader's character id so a leader
        // who has not formed a group yet can still collect them.
        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, GroupJoinRequestDto>> _joinRequestsByLeaderId =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, DbLfgFlag> _flagsByCharacterId =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly object _flagLoadLock = new();
        private readonly ReaderWriterLockSlim _flagStateLock =
            new(LockRecursionPolicy.SupportsRecursion);
        private readonly object _onlinePlayerSnapshotLock = new();
        private volatile OnlinePlayerSnapshot _onlinePlayerSnapshot;
        private long _onlinePlayerSnapshotExpiresAt;
        private object _loadedFlagDatabase;
        private volatile bool _flagsLoaded;

        public static LiveGroupFinderService Instance { get; } = new LiveGroupFinderService();

        private LiveGroupFinderService()
        {
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Instance.LoadFlagsFromDatabase();
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
        }

        /// <summary>
        /// Flags live until the account leaves the game. Leaving the world is not a logout: a
        /// loading screen removes the player from the world and adds them back moments later,
        /// so the flags must survive it.
        /// </summary>
        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player)
                return;

            string accountName = player.AccountName;

            if (!ClientService.Instance.HasInGamePlayerForAccount(accountName, excludedPlayer: player))
                Instance.ClearFlagsForAccount(accountName);
        }

        private void LoadFlagsFromDatabase()
        {
            lock (_flagLoadLock)
            {
                _flagStateLock.EnterWriteLock();
                try
                {
                    _flagsByCharacterId.Clear();
                    foreach (DbLfgFlag flag in GameServer.Database.SelectAllObjects<DbLfgFlag>())
                    {
                        if (flag != null && !string.IsNullOrWhiteSpace(flag.CharacterId))
                            _flagsByCharacterId[flag.CharacterId] = flag;
                    }

                    _loadedFlagDatabase = GameServer.Database;
                    _flagsLoaded = true;
                }
                finally
                {
                    _flagStateLock.ExitWriteLock();
                }
            }
        }

        private void EnsureFlagsLoaded()
        {
            if (!_flagsLoaded || !ReferenceEquals(_loadedFlagDatabase, GameServer.Database))
                LoadFlagsFromDatabase();
        }

        public GroupWindowDto BuildWindow(string accountName, BTPlayer currentPlayer, int? minLevel = null, int? maxLevel = null)
        {
            EnsureFlagsLoaded();
            _flagStateLock.EnterReadLock();
            try
            {
                return BuildWindowCore(accountName, currentPlayer, minLevel, maxLevel);
            }
            finally
            {
                _flagStateLock.ExitReadLock();
            }
        }

        private GroupWindowDto BuildWindowCore(string accountName, BTPlayer currentPlayer, int? minLevel, int? maxLevel)
        {
            List<DbCoreCharacter> myCharacters = LoadAccountCharacters(accountName);
            DbCoreCharacter currentCharacter = currentPlayer?.DBCharacter ?? GetLastPlayedCharacter(myCharacters);
            OnlinePlayerSnapshot onlinePlayers = CaptureOnlinePlayers();

            List<DbLfgFlag> myFlags = GetFlagsForAccount(accountName);
            Dictionary<string, DbLfgFlag> myFlagsByCharacterId = BuildFlagsByCharacterId(myFlags);

            Group currentGroup = currentPlayer?.Group;
            List<GroupWindowMemberDto> groupMembers = BuildGroupMembers(currentPlayer, currentCharacter, currentGroup, out GamePlayer groupLeader);
            Span<int> memberClassIds = stackalloc int[groupMembers.Count];
            for (int index = 0; index < groupMembers.Count; index++)
                memberClassIds[index] = groupMembers[index].classId;
            GroupBonusBreakdownDto currentBonusBreakdown = GroupBonusCalculator.GetBreakdown(
                memberClassIds,
                groupMembers.Count > 1);
            double currentGroupBonus = currentBonusBreakdown.totalBonusPercent;

            Span<int> remainingClassIds = groupMembers.Count > 1
                ? stackalloc int[groupMembers.Count - 1]
                : Span<int>.Empty;
            for (int excludedIndex = 0; excludedIndex < groupMembers.Count; excludedIndex++)
            {
                int remainingIndex = 0;
                for (int index = 0; index < memberClassIds.Length; index++)
                {
                    if (index != excludedIndex)
                        remainingClassIds[remainingIndex++] = memberClassIds[index];
                }

                double withoutMemberBonus = GroupBonusCalculator.GetBreakdown(
                    remainingClassIds,
                    groupMembers.Count - 1 > 1).totalBonusPercent;
                groupMembers[excludedIndex].bonusContributionPercent =
                    Math.Max(0, currentGroupBonus - withoutMemberBonus);
            }

            myCharacters.Sort((left, right) => CompareAccountCharacters(left, right, currentCharacter));
            List<GroupWindowCharacterDto> myCharacterDtos = new(myCharacters.Count);
            foreach (DbCoreCharacter character in myCharacters)
            {
                onlinePlayers.TryGetByCharacterId(character.ObjectId, out GamePlayer onlinePlayer);
                myFlagsByCharacterId.TryGetValue(character.ObjectId, out DbLfgFlag characterFlag);
                string unavailableReason = GetLfgUnavailableReason(character, currentCharacter, onlinePlayer);
                bool isFlaggedLfg = unavailableReason == null && myFlagsByCharacterId.ContainsKey(character.ObjectId);
                myCharacterDtos.Add(new GroupWindowCharacterDto
                {
                    characterId = character.ObjectId,
                    name = character.Name,
                    level = character.Level,
                    classId = character.Class,
                    realm = character.Realm,
                    guildName = onlinePlayer != null
                        ? NormalizeGuildName(onlinePlayer.GuildName)
                        : GetGuildName(character),
                    isCurrent = currentCharacter != null && character.ObjectId == currentCharacter.ObjectId,
                    isFlaggedLfg = isFlaggedLfg,
                    isOnline = onlinePlayer != null,
                    isGrouped = onlinePlayer?.Group != null,
                    canFlagLfg = unavailableReason == null,
                    lfgUnavailableReason = unavailableReason,
                    lfgBufferPercent = characterFlag != null
                        ? GetBufferPercent(characterFlag, onlinePlayers)
                        : 0,
                    lfgBufferPausedUntil = characterFlag != null
                        ? GetBufferPausedUntil(characterFlag)
                        : null,
                    lfgNote = characterFlag?.Note
                });
            }

            var visibleCandidates = BuildVisibleCandidates(
                accountName,
                currentCharacter,
                groupMembers,
                currentBonusBreakdown,
                minLevel,
                maxLevel,
                onlinePlayers);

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
                        guildName = currentPlayer != null
                            ? NormalizeGuildName(currentPlayer.GuildName)
                            : GetGuildName(currentCharacter),
                        isCurrent = true,
                        isFlaggedLfg = currentGroup == null && myFlagsByCharacterId.ContainsKey(currentCharacter.ObjectId),
                        isOnline = currentPlayer != null,
                        isGrouped = currentGroup != null,
                        canFlagLfg = currentGroup == null,
                        lfgBufferPercent = myFlagsByCharacterId.TryGetValue(currentCharacter.ObjectId, out DbLfgFlag flag)
                            ? GetBufferPercent(flag, onlinePlayers)
                            : 0,
                        lfgBufferPausedUntil = myFlagsByCharacterId.TryGetValue(currentCharacter.ObjectId, out flag)
                            ? GetBufferPausedUntil(flag)
                            : null,
                        lfgNote = myFlagsByCharacterId.TryGetValue(currentCharacter.ObjectId, out flag)
                            ? flag.Note
                            : null
                    },
                group = new GroupWindowGroupDto
                {
                    memberCount = groupMembers.Count,
                    bonusPercent = currentGroupBonus,
                    bonusBreakdown = currentBonusBreakdown,
                    lfgBufferBonusPercent = GetProjectedLfgBufferExperienceBonusPercent(
                        GetMemberCharacterIds(groupMembers),
                        onlinePlayers),
                    isFull = groupMembers.Count >= 8,
                    isLeader = groupLeader == currentPlayer,
                    isPublic = GetGroupVisibility(currentGroup, groupLeader),
                    purpose = GetGroupPurpose(currentGroup),
                    members = groupMembers
                },
                myCharacters = myCharacterDtos,
                lfgCandidates = visibleCandidates,
                publicGroups = currentCharacter == null
                    ? new List<PublicGroupDto>()
                    : BuildPublicGroups(currentGroup, currentCharacter.Realm, onlinePlayers.Players),
                joinRequests = currentGroup != null && groupLeader != currentPlayer
                    ? new List<GroupJoinRequestDto>()
                    : GetPendingJoinRequests(currentPlayer?.InternalID)
            };
        }

        public GroupWindowDto SetGroupVisibility(string accountName, BTPlayer currentPlayer, bool isPublic)
        {
            if (currentPlayer?.Group == null)
                return new GroupWindowDto { success = false, error = "You must be in a group to change its visibility." };

            if (currentPlayer.Group.Leader != currentPlayer)
                return new GroupWindowDto { success = false, error = "Only the group leader can change group visibility." };

            GroupSettings settings = _groupSettings.GetOrCreateValue(currentPlayer.Group);
            settings.isPublic = isPublic;
            return BuildWindow(accountName, currentPlayer);
        }

        public GroupWindowDto SetGroupPurpose(string accountName, BTPlayer currentPlayer, string purpose)
        {
            if (currentPlayer?.Group == null)
                return new GroupWindowDto { success = false, error = "You must be in a group to set its purpose." };

            if (currentPlayer.Group.Leader != currentPlayer)
                return new GroupWindowDto { success = false, error = "Only the group leader can set the group purpose." };

            SetGroupPurpose(currentPlayer.Group, purpose);
            return BuildWindow(accountName, currentPlayer);
        }

        /// <summary>
        /// Sets a purpose on a group without going through its leader, for groups that have no
        /// real client behind them such as admin mock groups.
        /// </summary>
        internal void SetGroupPurpose(Group group, string purpose)
        {
            if (group == null)
                return;

            _groupSettings.GetOrCreateValue(group).purpose = NormalizeText(purpose, MaxPurposeLength);
        }

        private bool GetGroupVisibility(Group group, GamePlayer leader = null)
        {
            if (group == null || (leader ?? group.Leader) == null)
                return false;

            return !_groupSettings.TryGetValue(group, out GroupSettings settings) || settings.isPublic;
        }

        private string GetGroupPurpose(Group group)
        {
            if (group == null)
                return null;

            return _groupSettings.TryGetValue(group, out GroupSettings settings) ? settings.purpose : null;
        }

        private List<PublicGroupDto> BuildPublicGroups(Group currentGroup, int realm, GamePlayer[] onlinePlayers)
        {
            List<PublicGroupDto> publicGroups = new();
            HashSet<Group> seenGroups = new();
            foreach (GamePlayer player in onlinePlayers)
            {
                Group group = player?.Group;
                if (group == null || !seenGroups.Add(group))
                    continue;

                List<GamePlayer> members = group.GetPlayersInTheGroup(out GamePlayer leader);
                bool isCurrentGroup = group == currentGroup;

                // The player's own group is always sent, whatever its visibility, so the launcher
                // can read back its own purpose and settings. It is flagged for filtering.
                if (!isCurrentGroup && !GetGroupVisibility(group, leader))
                    continue;

                if ((int?)leader?.Realm != realm)
                    continue;

                if (members.Count == 0)
                    continue;

                int minLevel = int.MaxValue;
                int maxLevel = int.MinValue;
                bool hideZoneName = false;
                foreach (GamePlayer member in members)
                {
                    minLevel = Math.Min(minLevel, member.Level);
                    maxLevel = Math.Max(maxLevel, member.Level);
                    hideZoneName |= member.IsAnonymous;
                }

                publicGroups.Add(new PublicGroupDto
                {
                    leaderCharacterId = leader.InternalID,
                    leaderName = leader.Name,
                    leaderZoneName = hideZoneName
                        ? string.Empty
                        : leader.CurrentZone?.IsRvR == true
                            ? "Frontiers"
                            : leader.CurrentZone?.Description ?? "Unknown zone",
                    minLevel = minLevel,
                    maxLevel = maxLevel,
                    memberCount = members.Count,
                    capacity = Properties.GROUP_MAX_MEMBER,
                    purpose = GetGroupPurpose(group),
                    isCurrentGroup = isCurrentGroup,
                    members = BuildPublicGroupMembers(members, leader)
                });
            }

            publicGroups.Sort((left, right) => string.Compare(left.leaderName, right.leaderName, StringComparison.OrdinalIgnoreCase));
            return publicGroups;
        }

        private static List<PublicGroupMemberDto> BuildPublicGroupMembers(List<GamePlayer> members, GamePlayer leader)
        {
            List<PublicGroupMemberDto> result = new(members.Count);
            foreach (GamePlayer member in members)
            {
                result.Add(new PublicGroupMemberDto
                {
                    characterId = member.InternalID,
                    name = member.Name,
                    level = member.Level,
                    classId = member.CharacterClass?.ID ?? 0,
                    guildName = NormalizeGuildName(member.GuildName),
                    isLeader = member == leader
                });
            }

            result.Sort((left, right) => right.isLeader.CompareTo(left.isLeader));
            return result;
        }

        private sealed class GroupSettings
        {
            public bool isPublic = true;
            public string purpose;
        }

        /// <summary>
        /// Flags the character the player is currently logged in on, keeping the flags and notes
        /// of the other characters on the account intact.
        /// </summary>
        public GroupWindowDto FlagCurrentCharacter(string accountName, BTPlayer currentPlayer, string note)
        {
            if (currentPlayer == null)
                return new GroupWindowDto { success = false, error = "You must be in the realm to be flagged as LFG." };

            GroupWindowDto current = BuildWindow(accountName, currentPlayer);
            List<string> characterIds = new();
            Dictionary<string, string> notesByCharacterId = new();

            foreach (GroupWindowCharacterDto character in current.myCharacters)
            {
                if (character == null || !character.isFlaggedLfg || character.isCurrent)
                    continue;

                characterIds.Add(character.characterId);
                if (!string.IsNullOrEmpty(character.lfgNote))
                    notesByCharacterId[character.characterId] = character.lfgNote;
            }

            string selfNote = string.IsNullOrWhiteSpace(note) ? current.currentPlayer?.lfgNote : note;
            characterIds.Add(currentPlayer.InternalID);
            if (!string.IsNullOrWhiteSpace(selfNote))
                notesByCharacterId[currentPlayer.InternalID] = selfNote;

            return ReplaceFlags(
                accountName: accountName,
                currentPlayer: currentPlayer,
                characterIds: characterIds,
                notesByCharacterId: notesByCharacterId);
        }

        public GroupWindowDto ReplaceFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds, string note)
        {
            return ReplaceFlags(accountName, currentPlayer, characterIds, new Dictionary<string, string>(), note);
        }

        public GroupWindowDto ReplaceFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds, IDictionary<string, string> notesByCharacterId, string fallbackNote = null)
        {
            return ExecuteFlagWrite(() =>
                ReplaceFlagsCore(accountName, currentPlayer, characterIds, notesByCharacterId, fallbackNote));
        }

        private GroupWindowDto ReplaceFlagsCore(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds, IDictionary<string, string> notesByCharacterId, string fallbackNote)
        {
            CleanupExpiredFlags();

            if (currentPlayer?.Group != null)
            {
                RemoveFlagsForAccount(accountName);
                return new GroupWindowDto
                {
                    success = false,
                    error = "You cannot flag characters as LFG while you are in a group."
                };
            }

            List<DbCoreCharacter> myCharacters = LoadAccountCharacters(accountName);
            DbCoreCharacter currentCharacter = currentPlayer?.DBCharacter ?? GetLastPlayedCharacter(myCharacters);
            RemoveUnavailableFlags(accountName, myCharacters, currentCharacter);
            Dictionary<string, DbCoreCharacter> charactersById = BuildCharactersById(myCharacters);

            HashSet<string> requestedIds = BuildNonEmptyStringSet(characterIds);
            foreach (string requestedId in requestedIds)
            {
                if (charactersById.TryGetValue(requestedId, out DbCoreCharacter character))
                {
                    string unavailableReason = GetLfgUnavailableReason(
                        character,
                        currentCharacter,
                        ClientService.Instance.GetPlayerByDBID(character.ObjectId));

                    if (unavailableReason == null)
                    {
                        continue;
                    }

                    return new GroupWindowDto
                    {
                        success = false,
                        error = unavailableReason
                    };
                }

                return new GroupWindowDto
                {
                    success = false,
                    error = "One or more selected characters were not found on this account."
                };
            }

            List<DbLfgFlag> existingFlags = GetFlagsForAccount(accountName);
            Dictionary<string, DbLfgFlag> existingFlagsByCharacterId = BuildFlagsByCharacterId(existingFlags);
            DateTime now = DateTime.UtcNow;
            string flaggedByCharacterId = currentPlayer?.InternalID;

            foreach (DbLfgFlag flag in existingFlags)
            {
                if (flag == null || requestedIds.Contains(flag.CharacterId))
                {
                    continue;
                }

                DeleteFlag(flag);
            }

            foreach (string characterId in requestedIds)
            {
                DbCoreCharacter character = charactersById[characterId];
                existingFlagsByCharacterId.TryGetValue(characterId, out DbLfgFlag flag);
                bool isNewFlag = flag == null;

                if (isNewFlag)
                {
                    flag = new DbLfgFlag
                    {
                        ObjectId = Guid.NewGuid().ToString(),
                        CharacterId = character.ObjectId,
                        AccountName = accountName
                    };
                }

                flag.CharacterName = character.Name;
                flag.GuildName = GetGuildName(character);
                flag.Level = character.Level;
                flag.ClassId = character.Class;
                flag.Realm = character.Realm;
                flag.FlaggedByCharacterId = flaggedByCharacterId;
                flag.FlaggedAt = now;
                flag.ExpiresAt = now.AddHours(FlagExpirationHours);
                if (flag.LastBufferTickAt == DateTime.MinValue)
                    flag.LastBufferTickAt = now;
                flag.Note = NormalizeNote(GetNoteForCharacter(characterId, notesByCharacterId, fallbackNote));

                if (isNewFlag)
                    AddFlag(flag);
                else
                    SaveFlag(flag);
            }

            return BuildWindow(accountName, currentPlayer);
        }

        private static void RemoveUnavailableFlags(string accountName, List<DbCoreCharacter> myCharacters, DbCoreCharacter currentCharacter)
        {
            List<DbLfgFlag> flags = GetFlagsForAccount(accountName);
            if (flags.Count == 0)
                return;

            Dictionary<string, DbCoreCharacter> charactersById = BuildCharactersById(myCharacters);
            List<DbLfgFlag> flagsToRemove = new();

            foreach (DbLfgFlag flag in flags)
            {
                if (flag == null ||
                    !charactersById.TryGetValue(flag.CharacterId, out DbCoreCharacter character) ||
                    GetLfgUnavailableReason(character, currentCharacter, ClientService.Instance.GetPlayerByDBID(character.ObjectId)) != null)
                {
                    flagsToRemove.Add(flag);
                }
            }

            if (flagsToRemove.Count > 0)
                DeleteFlags(flagsToRemove);
        }

        private static string GetLfgUnavailableReason(DbCoreCharacter character, DbCoreCharacter currentCharacter, GamePlayer onlinePlayer)
        {
            if (character == null)
                return "That character was not found on this account.";

            if (currentCharacter != null && character.Realm != currentCharacter.Realm)
                return $"Only {GetRealmName(currentCharacter.Realm)} characters can be flagged while your active character is {GetRealmName(currentCharacter.Realm)}.";

            if (character.IsPermanentDeathLocked())
                return $"{character.Name} cannot be flagged for LFG: {character.GetPermanentDeathLockLocation()}.";

            if (onlinePlayer?.Group != null)
                return $"{character.Name} is already in a group.";

            return null;
        }

        private static string GetRealmName(int realm)
        {
            return ((eRealm)realm) switch
            {
                eRealm.Albion => "Albion",
                eRealm.Midgard => "Midgard",
                eRealm.Hibernia => "Hibernia",
                _ => "this realm"
            };
        }

        public void RemoveFlagsForGroupedPlayer(GamePlayer player)
        {
            if (player?.Group == null)
                return;

            ExecuteFlagWrite(() => RemoveFlagsForAccount(player.AccountName));
        }

        public void ClearFlagsForAccount(string accountName)
        {
            ExecuteFlagWrite(() => RemoveFlagsForAccount(accountName));
        }

        public GroupWindowDto RemoveFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds)
        {
            return ExecuteFlagWrite(() => RemoveFlagsCore(accountName, currentPlayer, characterIds));
        }

        private GroupWindowDto RemoveFlagsCore(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds)
        {
            CleanupExpiredFlags();
            HashSet<string> requestedIds = BuildNonEmptyStringSet(characterIds);

            List<DbLfgFlag> flags = GetFlagsForAccount(accountName);
            foreach (DbLfgFlag flag in flags)
            {
                if (flag == null || (requestedIds.Count > 0 && !requestedIds.Contains(flag.CharacterId)))
                {
                    continue;
                }

                DeleteFlag(flag);
            }

            return BuildWindow(accountName, currentPlayer);
        }

        private static string GetNoteForCharacter(string characterId, IDictionary<string, string> notesByCharacterId, string fallbackNote)
        {
            if (!string.IsNullOrWhiteSpace(characterId) &&
                notesByCharacterId != null &&
                notesByCharacterId.TryGetValue(characterId, out string note))
            {
                return note;
            }

            return fallbackNote;
        }

        private static string NormalizeNote(string note)
        {
            return NormalizeText(note, 120);
        }

        public GroupInviteResult InviteCandidate(GamePlayer inviter, string characterId, string message = null)
        {
            EnsureFlagsLoaded();
            _flagStateLock.EnterReadLock();
            try
            {
                return InviteCandidateCore(inviter, characterId, message);
            }
            finally
            {
                _flagStateLock.ExitReadLock();
            }
        }

        private static GroupInviteResult InviteCandidateCore(GamePlayer inviter, string characterId, string message)
        {
            if (inviter == null)
                return GroupInviteResult.Fail("You must be in the realm to invite a player.");

            if (string.IsNullOrWhiteSpace(characterId))
                return GroupInviteResult.Fail("That LFG flag is no longer available.");

            DbLfgFlag flag = GetFlagByCharacterId(characterId);
            // A player who asked to join through the group window is invitable even without an LFG flag.
            bool hasPendingJoinRequest = Instance.HasPendingJoinRequest(inviter.InternalID, characterId);

            if ((flag == null || flag.ExpiresAt <= DateTime.UtcNow) && !hasPendingJoinRequest)
                return GroupInviteResult.Fail("That LFG flag is no longer available.");

            if (flag != null &&
                (string.Equals(flag.AccountName, inviter.AccountName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(flag.CharacterId, inviter.InternalID, StringComparison.OrdinalIgnoreCase)))
            {
                return GroupInviteResult.Fail("You can't invite yourself.");
            }

            if (string.Equals(characterId, inviter.InternalID, StringComparison.OrdinalIgnoreCase))
                return GroupInviteResult.Fail("You can't invite yourself.");

            GamePlayer target = ClientService.Instance.GetPlayerByDBID(flag?.CharacterId ?? characterId);
            if (target == null)
            {
                string targetName = flag?.CharacterName;
                GameClient accountClient = flag == null
                    ? null
                    : ClientService.Instance.GetClientFromAccountName(flag.AccountName);
                GamePlayer currentCharacter = accountClient?.Player;

                if (currentCharacter != null && !string.IsNullOrWhiteSpace(currentCharacter.Name))
                {
                    string notFoundMessage = $"Your runner finds {currentCharacter.Name} in the field, not {targetName}. Send word with /send {currentCharacter.Name} if you still wish to parley.";
                    inviter.Out.SendMessage(notFoundMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return GroupInviteResult.Fail(notFoundMessage);
                }

                return GroupInviteResult.Fail(
                    string.IsNullOrWhiteSpace(targetName)
                        ? "That player is no longer in the realm."
                        : $"{targetName} is no longer in the realm.");
            }

            if (string.Equals(target.AccountName, inviter.AccountName, StringComparison.OrdinalIgnoreCase))
                return GroupInviteResult.Fail("You can't invite yourself.");

            if (inviter.Group != null && inviter.Group.Leader != inviter)
                return GroupInviteResult.Fail("You are not the leader of your group.");

            if (inviter.Group != null && inviter.Group.MemberCount >= GameServer.ServerRules.GetGroupCap(inviter, target))
                return GroupInviteResult.Fail("The group is full.");

            if (!GameServer.ServerRules.IsAllowedToGroup(inviter, target, false))
                return GroupInviteResult.Fail("That player cannot join your group.");

            if (target.Group != null)
                return GroupInviteResult.Fail("The player is still in a group.");

            string tell = NormalizeText(message, MaxJoinRequestMessageLength);
            if (tell != null)
                inviter.SendPrivateMessage(target, tell);

            Instance.RemoveJoinRequest(inviter.InternalID, target.InternalID);
            inviter.Out.SendMessage($"You have invited {target.Name} to join your group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            target.Out.SendGroupInviteCommand(inviter, $"{inviter.Name} has invited you to join\n{inviter.GetPronoun(1, false)} group. Do you wish to join?");
            target.Out.SendMessage($"{inviter.Name} has invited you to join {inviter.GetPronoun(1, false)} group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return GroupInviteResult.Success($"Invitation sent to {target.Name}.");
        }

        /// <summary>
        /// Sends the group leader a tell from <paramref name="requester"/> plus a launcher notification
        /// carrying the requester's details, which the leader answers with an invite or a decline.
        /// </summary>
        public GroupJoinRequestResult RequestToJoinGroup(BTPlayer requester, string leaderCharacterId, string message)
        {
            if (requester == null)
                return GroupJoinRequestResult.Fail("You must be in the realm to ask to join a group.");

            if (requester.Group != null)
                return GroupJoinRequestResult.Fail("You are already in a group.");

            if (string.IsNullOrWhiteSpace(leaderCharacterId))
                return GroupJoinRequestResult.Fail("That group is no longer available.");

            if (string.Equals(leaderCharacterId, requester.InternalID, StringComparison.OrdinalIgnoreCase))
                return GroupJoinRequestResult.Fail("You can't ask to join your own group.");

            GamePlayer leader = ClientService.Instance.GetPlayerByDBID(leaderCharacterId);
            if (leader == null)
                return GroupJoinRequestResult.Fail("That group leader is no longer in the realm.");

            if (string.Equals(leader.AccountName, requester.AccountName, StringComparison.OrdinalIgnoreCase))
                return GroupJoinRequestResult.Fail("You can't ask to join your own group.");

            Group group = leader.Group;
            if (group != null && group.Leader != leader)
                return GroupJoinRequestResult.Fail("That player no longer leads the group.");

            if (group != null && group.MemberCount >= GameServer.ServerRules.GetGroupCap(leader, requester))
                return GroupJoinRequestResult.Fail("The group is full.");

            if (!GameServer.ServerRules.IsAllowedToGroup(leader, requester, true))
                return GroupJoinRequestResult.Fail("You cannot join that group.");

            string tell = NormalizeText(message, MaxJoinRequestMessageLength)
                ?? "I would like to join your group.";

            if (!requester.SendPrivateMessage(leader, tell))
                return GroupJoinRequestResult.Fail($"{leader.Name} could not be reached.");

            DateTime now = DateTime.UtcNow;
            GroupJoinRequestDto request = new()
            {
                requestId = Guid.NewGuid().ToString(),
                leaderCharacterId = leader.InternalID,
                characterId = requester.InternalID,
                name = requester.Name,
                level = requester.Level,
                classId = requester.CharacterClass?.ID ?? 0,
                className = requester.CharacterClass?.Name,
                guildName = NormalizeGuildName(requester.GuildName),
                realm = (int)requester.Realm,
                message = tell,
                requestedAt = now,
                expiresAt = now.AddSeconds(JoinRequestExpirationSeconds)
            };

            ConcurrentDictionary<string, GroupJoinRequestDto> requests = _joinRequestsByLeaderId.GetOrAdd(
                leader.InternalID,
                static _ => new ConcurrentDictionary<string, GroupJoinRequestDto>(StringComparer.OrdinalIgnoreCase));
            PruneExpiredJoinRequests(requests, now);
            requests[requester.InternalID] = request;

            NotifyLeaderOfJoinRequest(leader, request);
            return GroupJoinRequestResult.Success($"Your request was sent to {leader.Name}.");
        }

        public GroupJoinRequestResult DeclineJoinRequest(BTPlayer leader, string requesterCharacterId)
        {
            if (leader == null)
                return GroupJoinRequestResult.Fail("You must be in the realm to answer a request.");

            if (string.IsNullOrWhiteSpace(requesterCharacterId))
                return GroupJoinRequestResult.Fail("That request is no longer pending.");

            if (!_joinRequestsByLeaderId.TryGetValue(leader.InternalID, out ConcurrentDictionary<string, GroupJoinRequestDto> requests) ||
                !requests.TryRemove(requesterCharacterId, out GroupJoinRequestDto request))
            {
                return GroupJoinRequestResult.Fail("That request is no longer pending.");
            }

            GamePlayer requester = ClientService.Instance.GetPlayerByDBID(requesterCharacterId);
            requester?.Out.SendMessage(
                $"{leader.Name} declined your request.",
                eChatType.CT_Send,
                eChatLoc.CL_ChatWindow);

            return GroupJoinRequestResult.Success($"You declined {request.name}'s request.");
        }

        public List<GroupJoinRequestDto> GetPendingJoinRequests(string leaderCharacterId)
        {
            if (string.IsNullOrWhiteSpace(leaderCharacterId) ||
                !_joinRequestsByLeaderId.TryGetValue(leaderCharacterId, out ConcurrentDictionary<string, GroupJoinRequestDto> requests))
            {
                return new List<GroupJoinRequestDto>();
            }

            DateTime now = DateTime.UtcNow;
            PruneExpiredJoinRequests(requests, now);

            List<GroupJoinRequestDto> pending = new(requests.Count);
            foreach (GroupJoinRequestDto request in requests.Values)
            {
                // A requester who logged off or found a group in the meantime is no longer invitable.
                GamePlayer requester = ClientService.Instance.GetPlayerByDBID(request.characterId);
                if (requester == null || requester.Group != null)
                {
                    requests.TryRemove(request.characterId, out _);
                    continue;
                }

                pending.Add(request);
            }

            pending.Sort(static (left, right) => right.requestedAt.CompareTo(left.requestedAt));
            return pending;
        }

        private bool HasPendingJoinRequest(string leaderCharacterId, string requesterCharacterId)
        {
            if (string.IsNullOrWhiteSpace(leaderCharacterId) ||
                string.IsNullOrWhiteSpace(requesterCharacterId) ||
                !_joinRequestsByLeaderId.TryGetValue(leaderCharacterId, out ConcurrentDictionary<string, GroupJoinRequestDto> requests) ||
                !requests.TryGetValue(requesterCharacterId, out GroupJoinRequestDto request))
            {
                return false;
            }

            if (request.expiresAt > DateTime.UtcNow)
                return true;

            requests.TryRemove(requesterCharacterId, out _);
            return false;
        }

        private void RemoveJoinRequest(string leaderCharacterId, string requesterCharacterId)
        {
            if (string.IsNullOrWhiteSpace(leaderCharacterId) || string.IsNullOrWhiteSpace(requesterCharacterId))
                return;

            if (_joinRequestsByLeaderId.TryGetValue(leaderCharacterId, out ConcurrentDictionary<string, GroupJoinRequestDto> requests))
                requests.TryRemove(requesterCharacterId, out _);
        }

        private static void PruneExpiredJoinRequests(ConcurrentDictionary<string, GroupJoinRequestDto> requests, DateTime now)
        {
            foreach (GroupJoinRequestDto request in requests.Values)
            {
                if (request.expiresAt <= now)
                    requests.TryRemove(request.characterId, out _);
            }
        }

        private static void NotifyLeaderOfJoinRequest(GamePlayer leader, GroupJoinRequestDto request)
        {
            string token = BlackthornWebSocket.GetPlayerToken(leader);
            if (string.IsNullOrWhiteSpace(token))
                return;

            string payload = JsonConvert.SerializeObject(new
            {
                Type = BTWebSocketMessageType.GroupJoinRequest,
                Data = request
            });
            _ = BlackthornWebSocket.SendToLauncherAsync(token, payload);
        }

        private static string GetGuildName(DbCoreCharacter character)
        {
            // GuildMgr keeps every guild in memory, so this stays off the database.
            return NormalizeGuildName(GuildMgr.GetGuildByGuildID(character?.GuildID)?.Name);
        }

        private static string NormalizeGuildName(string guildName)
        {
            return string.IsNullOrWhiteSpace(guildName) ? null : guildName;
        }

        private static string NormalizeText(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            value = value.Trim();
            return value.Length <= maxLength ? value : value[..maxLength];
        }

        private List<GroupWindowCandidateDto> BuildVisibleCandidates(
            string accountName,
            DbCoreCharacter currentCharacter,
            List<GroupWindowMemberDto> groupMembers,
            GroupBonusBreakdownDto currentBonusBreakdown,
            int? requestedMinLevel,
            int? requestedMaxLevel,
            OnlinePlayerSnapshot onlinePlayers)
        {
            if (currentCharacter == null)
                return new List<GroupWindowCandidateDto>();

            int realm = currentCharacter.Realm;
            DateTime now = DateTime.UtcNow;
            List<DbLfgFlag> activeFlags = GetFlagsForRealm(realm, now);
            activeFlags.RemoveAll(flag =>
                string.Equals(flag.AccountName, accountName, StringComparison.OrdinalIgnoreCase));

            HashSet<string> groupedFlagAccounts = new(StringComparer.OrdinalIgnoreCase);
            foreach (DbLfgFlag flag in activeFlags)
            {
                if (IsFlagAccountGrouped(flag, onlinePlayers))
                {
                    groupedFlagAccounts.Add(flag.AccountName ?? string.Empty);
                }
            }

            HashSet<string> currentGroupMemberIds = BuildMemberIdSet(groupMembers);

            Span<int> projectedClassIds = stackalloc int[groupMembers.Count + 1];
            for (int index = 0; index < groupMembers.Count; index++)
                projectedClassIds[index] = groupMembers[index].classId;
            bool canAddToGroup = groupMembers.Count < 8;
            double currentGroupBonus = currentBonusBreakdown?.totalBonusPercent ?? 0;
            List<GroupWindowCandidateDto> candidates = new();

            foreach (DbLfgFlag flag in activeFlags)
            {
                if (groupedFlagAccounts.Contains(flag.AccountName ?? string.Empty) ||
                    currentGroupMemberIds.Contains(flag.CharacterId) ||
                    !IsInLevelRange(flag.Level, currentCharacter.Level, groupMembers, requestedMinLevel, requestedMaxLevel))
                {
                    continue;
                }

                projectedClassIds[groupMembers.Count] = flag.ClassId;
                GroupBonusBreakdownDto projectedBreakdown = canAddToGroup
                    ? GroupBonusCalculator.GetBreakdown(projectedClassIds, projectedClassIds.Length > 1)
                    : currentBonusBreakdown;
                double projectedBonus = projectedBreakdown?.totalBonusPercent ?? currentGroupBonus;

                candidates.Add(new GroupWindowCandidateDto
                {
                    characterId = flag.CharacterId,
                    name = flag.CharacterName,
                    level = flag.Level,
                    classId = flag.ClassId,
                    realm = flag.Realm,
                    // An online candidate's guild is read live; the flag's snapshot covers offline alts.
                    guildName = onlinePlayers.TryGetByCharacterId(flag.CharacterId, out GamePlayer flaggedPlayer)
                        ? NormalizeGuildName(flaggedPlayer.GuildName)
                        : NormalizeGuildName(flag.GuildName),
                    accountContactCharacterName = GetContactCharacterName(flag, onlinePlayers),
                    flaggedAt = AsUtc(flag.FlaggedAt),
                    expiresAt = AsUtc(flag.ExpiresAt),
                    note = flag.Note,
                    projectedBonusPercent = projectedBonus,
                    currentBonusBreakdown = currentBonusBreakdown,
                    projectedBonusBreakdown = projectedBreakdown,
                    bonusDeltaPercent = Math.Max(0, projectedBonus - currentGroupBonus),
                    lfgBufferPercent = GetBufferPercent(flag, onlinePlayers),
                    lfgBufferPausedUntil = GetBufferPausedUntil(flag),
                    isOnline = onlinePlayers.ContainsCharacterId(flag.CharacterId),
                    canInvite = canAddToGroup
                });
            }

            candidates.Sort((left, right) => CompareCandidates(left, right, currentCharacter.Level));
            return candidates;
        }

        private static bool IsFlagAccountGrouped(DbLfgFlag flag, OnlinePlayerSnapshot onlinePlayers)
        {
            if (flag == null)
                return false;

            if (onlinePlayers.TryGetByCharacterId(flag.CharacterId, out GamePlayer flaggedPlayer) &&
                flaggedPlayer.Group != null)
                return true;

            return onlinePlayers.TryGetByAccountName(flag.AccountName, out GamePlayer accountPlayer) &&
                accountPlayer.Group != null;
        }

        private static bool IsInLevelRange(
            int candidateLevel,
            int currentLevel,
            List<GroupWindowMemberDto> groupMembers,
            int? requestedMinLevel,
            int? requestedMaxLevel)
        {
            if (requestedMinLevel.HasValue || requestedMaxLevel.HasValue)
            {
                int requestedMin = Math.Max(1, Math.Min(50, requestedMinLevel ?? 1));
                int requestedMax = Math.Max(1, Math.Min(50, requestedMaxLevel ?? 50));
                int requestedLowerLevel = Math.Min(requestedMin, requestedMax);
                int requestedUpperLevel = Math.Max(requestedMin, requestedMax);
                return candidateLevel >= requestedLowerLevel && candidateLevel <= requestedUpperLevel;
            }

            if (groupMembers.Count <= 1)
                return Math.Abs(candidateLevel - currentLevel) <= LevelRange;

            int minLevel = int.MaxValue;
            int maxLevel = int.MinValue;
            foreach (GroupWindowMemberDto member in groupMembers)
            {
                if (member.level < minLevel)
                {
                    minLevel = member.level;
                }

                if (member.level > maxLevel)
                {
                    maxLevel = member.level;
                }
            }

            return candidateLevel >= minLevel - LevelRange && candidateLevel <= maxLevel + LevelRange;
        }

        private static string GetContactCharacterName(DbLfgFlag flag, OnlinePlayerSnapshot onlinePlayers)
        {
            if (onlinePlayers.TryGetByAccountName(flag.AccountName, out GamePlayer player) &&
                !string.IsNullOrWhiteSpace(player.Name))
                return player.Name;

            return flag.CharacterName;
        }

        public void RecordGroupInviteDeclined(GamePlayer player)
        {
            ExecuteFlagWrite(() => RecordGroupInviteDeclinedCore(player));
        }

        private static void RecordGroupInviteDeclinedCore(GamePlayer player)
        {
            if (player == null || string.IsNullOrEmpty(player.InternalID))
                return;

            DbLfgFlag flag = GetFlagByCharacterId(player.InternalID);

            if (flag == null)
                return;

            DateTime now = DateTime.UtcNow;
            UpdateBufferAccrual(flag, now);
            flag.LastGroupInviteDeclinedAt = now;
            flag.LastBufferTickAt = now;
            SaveFlag(flag);
        }

        public double GetLfgBufferExperienceBonusPercent(IEnumerable<string> characterIds)
        {
            return ExecuteFlagWrite(() => GetLfgBufferExperienceBonusPercentCore(characterIds));
        }

        private static double GetLfgBufferExperienceBonusPercentCore(IEnumerable<string> characterIds)
        {
            HashSet<string> ids = BuildNonEmptyStringSet(characterIds);

            if (ids.Count == 0)
                return 0;

            DateTime now = DateTime.UtcNow;
            List<DbLfgFlag> flags = new();
            foreach (DbLfgFlag flag in GetActiveFlags(now))
            {
                if (flag != null && ids.Contains(flag.CharacterId))
                {
                    flags.Add(flag);
                }
            }

            UpdateBufferAccrual(flags);

            foreach (DbLfgFlag flag in flags)
            {
                if (flag.BufferSeconds >= MaxBufferSeconds)
                {
                    return FullBufferExperienceBonusPercent;
                }
            }

            return 0;
        }

        private static double GetProjectedLfgBufferExperienceBonusPercent(
            IEnumerable<string> characterIds,
            OnlinePlayerSnapshot onlinePlayers)
        {
            HashSet<string> ids = BuildNonEmptyStringSet(characterIds);
            if (ids.Count == 0)
                return 0;

            DateTime now = DateTime.UtcNow;
            foreach (DbLfgFlag flag in GetActiveFlags(now))
            {
                if (flag != null &&
                    ids.Contains(flag.CharacterId) &&
                    GetProjectedBufferSeconds(flag, now, onlinePlayers) >= MaxBufferSeconds)
                {
                    return FullBufferExperienceBonusPercent;
                }
            }

            return 0;
        }

        private static void UpdateBufferAccrual(IEnumerable<DbLfgFlag> flags)
        {
            if (flags == null)
                return;

            DateTime now = DateTime.UtcNow;

            foreach (DbLfgFlag flag in flags)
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
                SaveFlag(flag);
                return;
            }

            if (IsBufferPaused(flag, now))
            {
                flag.LastBufferTickAt = now;
                SaveFlag(flag);
                return;
            }

            GamePlayer player = ClientService.Instance.GetPlayerByDBID(flag.CharacterId);
            if (player == null || player.Group != null)
            {
                flag.LastBufferTickAt = now;
                SaveFlag(flag);
                return;
            }

            int elapsedSeconds = (int)Math.Floor((now - AsUtc(flag.LastBufferTickAt)).TotalSeconds);
            if (elapsedSeconds <= 0)
                return;

            flag.BufferSeconds = Math.Min(MaxBufferSeconds, flag.BufferSeconds + elapsedSeconds);
            flag.LastBufferTickAt = now;
            SaveFlag(flag);
        }

        private static double GetBufferPercent(DbLfgFlag flag, OnlinePlayerSnapshot onlinePlayers = null)
        {
            if (flag == null)
                return 0;

            return Math.Clamp(
                (double)GetProjectedBufferSeconds(flag, DateTime.UtcNow, onlinePlayers) / MaxBufferSeconds,
                0,
                1);
        }

        private static int GetProjectedBufferSeconds(
            DbLfgFlag flag,
            DateTime now,
            OnlinePlayerSnapshot onlinePlayers = null)
        {
            int storedSeconds = Math.Clamp(flag?.BufferSeconds ?? 0, 0, MaxBufferSeconds);
            if (flag == null || storedSeconds >= MaxBufferSeconds || IsBufferPaused(flag, now))
                return storedSeconds;

            GamePlayer player;
            if (onlinePlayers == null)
                player = ClientService.Instance.GetPlayerByDBID(flag.CharacterId);
            else
                onlinePlayers.TryGetByCharacterId(flag.CharacterId, out player);
            if (player == null || player.Group != null)
                return storedSeconds;

            DateTime lastTickAt = flag.LastBufferTickAt == DateTime.MinValue
                ? (flag.FlaggedAt == DateTime.MinValue ? now : AsUtc(flag.FlaggedAt))
                : AsUtc(flag.LastBufferTickAt);
            DateTime pausedUntil = flag.LastGroupInviteDeclinedAt == DateTime.MinValue
                ? DateTime.MinValue
                : AsUtc(flag.LastGroupInviteDeclinedAt).AddSeconds(DeclinePauseSeconds);
            DateTime accrualStart = pausedUntil > lastTickAt ? pausedUntil : lastTickAt;
            int elapsedSeconds = Math.Max(0, (int)Math.Floor((now - accrualStart).TotalSeconds));
            return Math.Min(MaxBufferSeconds, storedSeconds + elapsedSeconds);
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

        private static List<GroupWindowMemberDto> BuildGroupMembers(
            BTPlayer currentPlayer,
            DbCoreCharacter currentCharacter,
            Group currentGroup,
            out GamePlayer groupLeader)
        {
            groupLeader = null;
            if (currentGroup != null)
            {
                List<GroupWindowMemberDto> members = new();
                foreach (GamePlayer player in currentGroup.GetPlayersInTheGroup(out groupLeader))
                {
                    members.Add(new GroupWindowMemberDto
                    {
                        characterId = player.InternalID,
                        name = player.Name,
                        level = player.Level,
                        classId = player.CharacterClass?.ID ?? 0,
                        realm = (int)player.Realm,
                        guildName = NormalizeGuildName(player.GuildName),
                        isLeader = groupLeader == player,
                        isMe = currentPlayer.InternalID == player.InternalID,
                        isOnline = true,
                        bonusContributionPercent = 0
                    });
                }

                members.Sort(CompareGroupMembers);
                return members;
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
                    guildName = currentPlayer != null
                        ? NormalizeGuildName(currentPlayer.GuildName)
                        : GetGuildName(currentCharacter),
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

            //might need to run from gameloop?
            var ingameClient = ClientService.Instance.GetClientFromAccountName(accountName);
            if (ingameClient?.Account?.Characters != null)
            {
                return ingameClient.Account.Characters.ToList();
            }
            string cacheKey = AccountCharacterCacheKeyPrefix + accountName;
            DbCoreCharacter[] characters = BTCache.GetOrUpdate(
                cacheKey,
                () =>
                {
                    List<DbCoreCharacter> loaded = new();
                    foreach (DbCoreCharacter character in GameServer.Database.SelectObjects<DbCoreCharacter>(
                        DB.Column(nameof(DbCoreCharacter.AccountName)).IsEqualTo(accountName)))
                    {
                        if (character != null)
                            loaded.Add(character);
                    }

                    return loaded.ToArray();
                },
                AccountCharacterCacheSeconds);

            return characters == null ? new List<DbCoreCharacter>() : new List<DbCoreCharacter>(characters);
        }

        private OnlinePlayerSnapshot CaptureOnlinePlayers()
        {
            long now = Environment.TickCount64;
            OnlinePlayerSnapshot current = _onlinePlayerSnapshot;
            if (current != null && now < Volatile.Read(ref _onlinePlayerSnapshotExpiresAt))
                return current;

            lock (_onlinePlayerSnapshotLock)
            {
                current = _onlinePlayerSnapshot;
                if (current != null && now < _onlinePlayerSnapshotExpiresAt)
                    return current;

                List<GamePlayer> players = ClientService.Instance.GetPlayers();
                GamePlayer[] playerArray = players.ToArray();
                Dictionary<PlayerLookupKey, GamePlayer> lookup = new(playerArray.Length * 2);

                foreach (GamePlayer player in playerArray)
                {
                    if (!string.IsNullOrWhiteSpace(player?.InternalID))
                        lookup[new PlayerLookupKey(false, player.InternalID)] = player;
                    if (!string.IsNullOrWhiteSpace(player?.AccountName))
                        lookup[new PlayerLookupKey(true, player.AccountName)] = player;
                }

                current = new OnlinePlayerSnapshot(playerArray, lookup);
                _onlinePlayerSnapshot = current;
                Volatile.Write(
                    ref _onlinePlayerSnapshotExpiresAt,
                    now + OnlinePlayerSnapshotMilliseconds);
                return current;
            }
        }

        private sealed class OnlinePlayerSnapshot
        {
            public OnlinePlayerSnapshot(
                GamePlayer[] players,
                Dictionary<PlayerLookupKey, GamePlayer> lookup)
            {
                Players = players;
                _lookup = lookup;
            }

            private readonly Dictionary<PlayerLookupKey, GamePlayer> _lookup;
            public GamePlayer[] Players { get; }

            public bool TryGetByCharacterId(string characterId, out GamePlayer player)
            {
                if (string.IsNullOrWhiteSpace(characterId))
                {
                    player = null;
                    return false;
                }

                return _lookup.TryGetValue(new PlayerLookupKey(false, characterId), out player);
            }

            public bool ContainsCharacterId(string characterId)
            {
                return !string.IsNullOrWhiteSpace(characterId) &&
                    _lookup.ContainsKey(new PlayerLookupKey(false, characterId));
            }

            public bool TryGetByAccountName(string accountName, out GamePlayer player)
            {
                if (string.IsNullOrWhiteSpace(accountName))
                {
                    player = null;
                    return false;
                }

                return _lookup.TryGetValue(new PlayerLookupKey(true, accountName), out player);
            }
        }

        private readonly struct PlayerLookupKey : IEquatable<PlayerLookupKey>
        {
            public PlayerLookupKey(bool isAccount, string value)
            {
                IsAccount = isAccount;
                Value = value;
            }

            private bool IsAccount { get; }
            private string Value { get; }

            public bool Equals(PlayerLookupKey other)
            {
                return IsAccount == other.IsAccount &&
                    string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj)
            {
                return obj is PlayerLookupKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(
                    IsAccount,
                    StringComparer.OrdinalIgnoreCase.GetHashCode(Value ?? string.Empty));
            }
        }

        private static List<DbLfgFlag> GetFlagsForAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return new List<DbLfgFlag>();

            Instance.EnsureFlagsLoaded();
            DateTime now = DateTime.UtcNow;
            List<DbLfgFlag> flags = new();
            foreach (DbLfgFlag flag in Instance._flagsByCharacterId.Values)
            {
                if (flag != null &&
                    flag.ExpiresAt > now &&
                    string.Equals(flag.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                    flags.Add(flag);
            }

            return flags;
        }

        private static void RemoveFlagsForAccount(string accountName)
        {
            List<DbLfgFlag> flags = GetAllFlagsForAccount(accountName);
            if (flags.Count > 0)
                DeleteFlags(flags);
        }

        private static DbLfgFlag GetFlagByCharacterId(string characterId)
        {
            if (string.IsNullOrWhiteSpace(characterId))
                return null;

            Instance.EnsureFlagsLoaded();
            if (!Instance._flagsByCharacterId.TryGetValue(characterId, out DbLfgFlag flag))
                return null;

            if (flag.ExpiresAt > DateTime.UtcNow)
                return flag;

            return null;
        }

        private static List<DbLfgFlag> GetActiveFlags(DateTime now)
        {
            Instance.EnsureFlagsLoaded();
            List<DbLfgFlag> flags = new(Instance._flagsByCharacterId.Count);
            foreach (DbLfgFlag flag in Instance._flagsByCharacterId.Values)
            {
                if (flag != null && flag.ExpiresAt > now)
                    flags.Add(flag);
            }

            return flags;
        }

        internal HashSet<string> GetActiveFlaggedCharacterIds()
        {
            EnsureFlagsLoaded();
            _flagStateLock.EnterReadLock();
            try
            {
                HashSet<string> characterIds = new(StringComparer.OrdinalIgnoreCase);
                foreach (DbLfgFlag flag in GetActiveFlags(DateTime.UtcNow))
                {
                    if (!string.IsNullOrWhiteSpace(flag.CharacterId))
                        characterIds.Add(flag.CharacterId);
                }

                return characterIds;
            }
            finally
            {
                _flagStateLock.ExitReadLock();
            }
        }

        private T ExecuteFlagWrite<T>(Func<T> action)
        {
            EnsureFlagsLoaded();
            _flagStateLock.EnterWriteLock();
            try
            {
                return action();
            }
            finally
            {
                _flagStateLock.ExitWriteLock();
            }
        }

        private void ExecuteFlagWrite(Action action)
        {
            EnsureFlagsLoaded();
            _flagStateLock.EnterWriteLock();
            try
            {
                action();
            }
            finally
            {
                _flagStateLock.ExitWriteLock();
            }
        }

        private static List<DbLfgFlag> GetFlagsForRealm(int realm, DateTime now)
        {
            Instance.EnsureFlagsLoaded();
            List<DbLfgFlag> flags = new();
            foreach (DbLfgFlag flag in Instance._flagsByCharacterId.Values)
            {
                if (flag != null && flag.Realm == realm && flag.ExpiresAt > now)
                    flags.Add(flag);
            }

            return flags;
        }

        /// <summary>
        /// Whether the character currently holds an unexpired LFG flag.
        /// </summary>
        internal bool IsFlaggedAsLfg(string characterId)
        {
            if (string.IsNullOrWhiteSpace(characterId))
                return false;

            EnsureFlagsLoaded();
            _flagStateLock.EnterReadLock();
            try
            {
                return _flagsByCharacterId.TryGetValue(characterId, out DbLfgFlag flag) && flag.ExpiresAt > DateTime.UtcNow;
            }
            finally
            {
                _flagStateLock.ExitReadLock();
            }
        }

        internal static void AddFlag(DbLfgFlag flag)
        {
            Instance.ExecuteFlagWrite(() => AddFlagCore(flag));
        }

        private static void AddFlagCore(DbLfgFlag flag)
        {
            if (flag == null || string.IsNullOrWhiteSpace(flag.CharacterId))
                return;

            Instance.EnsureFlagsLoaded();
            GameServer.Database.AddObject(flag);
            Instance._flagsByCharacterId[flag.CharacterId] = flag;
        }

        private static void SaveFlag(DbLfgFlag flag)
        {
            Instance.ExecuteFlagWrite(() => SaveFlagCore(flag));
        }

        private static void SaveFlagCore(DbLfgFlag flag)
        {
            if (flag == null || string.IsNullOrWhiteSpace(flag.CharacterId))
                return;

            Instance.EnsureFlagsLoaded();
            Instance._flagsByCharacterId[flag.CharacterId] = flag;
            GameServer.Database.SaveObject(flag);
        }

        internal static void DeleteFlag(DbLfgFlag flag)
        {
            Instance.ExecuteFlagWrite(() => DeleteFlagCore(flag));
        }

        private static void DeleteFlagCore(DbLfgFlag flag)
        {
            if (flag == null)
                return;

            Instance.EnsureFlagsLoaded();
            GameServer.Database.DeleteObject(flag);
            if (!string.IsNullOrWhiteSpace(flag.CharacterId))
                Instance._flagsByCharacterId.TryRemove(flag.CharacterId, out _);
        }

        private static void DeleteFlags(List<DbLfgFlag> flags)
        {
            Instance.ExecuteFlagWrite(() => DeleteFlagsCore(flags));
        }

        private static void DeleteFlagsCore(List<DbLfgFlag> flags)
        {
            if (flags == null || flags.Count == 0)
                return;

            Instance.EnsureFlagsLoaded();
            GameServer.Database.DeleteObject(flags);
            foreach (DbLfgFlag flag in flags)
            {
                if (!string.IsNullOrWhiteSpace(flag?.CharacterId))
                    Instance._flagsByCharacterId.TryRemove(flag.CharacterId, out _);
            }
        }

        private static List<DbLfgFlag> GetAllFlagsForAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return new List<DbLfgFlag>();

            Instance.EnsureFlagsLoaded();
            List<DbLfgFlag> flags = new();
            foreach (DbLfgFlag flag in Instance._flagsByCharacterId.Values)
            {
                if (flag != null &&
                    string.Equals(flag.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                    flags.Add(flag);
            }

            return flags;
        }

        private static void CleanupExpiredFlags()
        {
            Instance.EnsureFlagsLoaded();
            DateTime now = DateTime.UtcNow;
            List<DbLfgFlag> expiredFlags = new();
            foreach (DbLfgFlag flag in Instance._flagsByCharacterId.Values)
            {
                if (flag != null && flag.ExpiresAt <= now)
                    expiredFlags.Add(flag);
            }

            if (expiredFlags.Count > 0)
                DeleteFlags(expiredFlags);
        }

        private static DbCoreCharacter GetLastPlayedCharacter(List<DbCoreCharacter> characters)
        {
            DbCoreCharacter latest = null;
            if (characters == null)
            {
                return null;
            }

            foreach (DbCoreCharacter character in characters)
            {
                if (character != null && (latest == null || character.LastPlayed > latest.LastPlayed))
                {
                    latest = character;
                }
            }

            return latest;
        }

        private static Dictionary<string, DbLfgFlag> BuildFlagsByCharacterId(List<DbLfgFlag> flags)
        {
            Dictionary<string, DbLfgFlag> flagsByCharacterId = new(StringComparer.OrdinalIgnoreCase);
            if (flags == null)
            {
                return flagsByCharacterId;
            }

            foreach (DbLfgFlag flag in flags)
            {
                if (!string.IsNullOrEmpty(flag?.CharacterId))
                {
                    flagsByCharacterId[flag.CharacterId] = flag;
                }
            }

            return flagsByCharacterId;
        }

        private static Dictionary<string, DbCoreCharacter> BuildCharactersById(List<DbCoreCharacter> characters)
        {
            Dictionary<string, DbCoreCharacter> charactersById = new(StringComparer.OrdinalIgnoreCase);
            if (characters == null)
            {
                return charactersById;
            }

            foreach (DbCoreCharacter character in characters)
            {
                if (!string.IsNullOrEmpty(character?.ObjectId))
                {
                    charactersById[character.ObjectId] = character;
                }
            }

            return charactersById;
        }

        private static HashSet<string> BuildNonEmptyStringSet(IEnumerable<string> values)
        {
            HashSet<string> result = new(StringComparer.OrdinalIgnoreCase);
            if (values == null)
            {
                return result;
            }

            foreach (string value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    result.Add(value);
                }
            }

            return result;
        }

        private static List<string> GetMemberCharacterIds(List<GroupWindowMemberDto> groupMembers)
        {
            List<string> characterIds = new(groupMembers?.Count ?? 0);
            if (groupMembers == null)
            {
                return characterIds;
            }

            foreach (GroupWindowMemberDto member in groupMembers)
            {
                if (!string.IsNullOrWhiteSpace(member?.characterId))
                {
                    characterIds.Add(member.characterId);
                }
            }

            return characterIds;
        }

        private static HashSet<string> BuildMemberIdSet(List<GroupWindowMemberDto> groupMembers)
        {
            HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
            if (groupMembers == null)
            {
                return ids;
            }

            foreach (GroupWindowMemberDto member in groupMembers)
            {
                if (!string.IsNullOrEmpty(member?.characterId))
                {
                    ids.Add(member.characterId);
                }
            }

            return ids;
        }

        private static int CompareAccountCharacters(DbCoreCharacter left, DbCoreCharacter right, DbCoreCharacter currentCharacter)
        {
            bool leftIsCurrent = currentCharacter != null && left?.ObjectId == currentCharacter.ObjectId;
            bool rightIsCurrent = currentCharacter != null && right?.ObjectId == currentCharacter.ObjectId;
            int currentComparison = rightIsCurrent.CompareTo(leftIsCurrent);
            if (currentComparison != 0)
            {
                return currentComparison;
            }

            int levelComparison = right.Level.CompareTo(left.Level);
            return levelComparison != 0 ? levelComparison : Comparer<string>.Default.Compare(left.Name, right.Name);
        }

        private static int CompareCandidates(GroupWindowCandidateDto left, GroupWindowCandidateDto right, int currentLevel)
        {
            int onlineComparison = right.isOnline.CompareTo(left.isOnline);
            if (onlineComparison != 0)
            {
                return onlineComparison;
            }

            int levelComparison = Math.Abs(left.level - currentLevel).CompareTo(Math.Abs(right.level - currentLevel));
            return levelComparison != 0 ? levelComparison : Comparer<string>.Default.Compare(left.name, right.name);
        }

        private static int CompareGroupMembers(GroupWindowMemberDto left, GroupWindowMemberDto right)
        {
            int leaderComparison = right.isLeader.CompareTo(left.isLeader);
            if (leaderComparison != 0)
            {
                return leaderComparison;
            }

            int meComparison = right.isMe.CompareTo(left.isMe);
            return meComparison != 0 ? meComparison : Comparer<string>.Default.Compare(left.name, right.name);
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
        public List<PublicGroupDto> publicGroups { get; set; } = new List<PublicGroupDto>();
        public List<GroupJoinRequestDto> joinRequests { get; set; } = new List<GroupJoinRequestDto>();
    }

    public class GroupWindowGroupDto
    {
        public int memberCount { get; set; }
        public double bonusPercent { get; set; }
        public GroupBonusBreakdownDto bonusBreakdown { get; set; }
        public double lfgBufferBonusPercent { get; set; }
        public bool isFull { get; set; }
        public bool isLeader { get; set; }
        public bool isPublic { get; set; } = true;
        public string purpose { get; set; }
        public List<GroupWindowMemberDto> members { get; set; } = new List<GroupWindowMemberDto>();
    }

    public class PublicGroupDto
    {
        public bool isCurrentGroup { get; set; }
        public string leaderCharacterId { get; set; }
        public string leaderName { get; set; }
        public string leaderZoneName { get; set; }
        public int minLevel { get; set; }
        public int maxLevel { get; set; }
        public int memberCount { get; set; }
        public int capacity { get; set; }
        public string purpose { get; set; }
        public List<PublicGroupMemberDto> members { get; set; } = new List<PublicGroupMemberDto>();
    }

    public class PublicGroupMemberDto
    {
        public string characterId { get; set; }
        public string name { get; set; }
        public int level { get; set; }
        public int classId { get; set; }
        public string guildName { get; set; }
        public bool isLeader { get; set; }
    }

    public class GroupBonusBreakdownDto
    {
        public int memberCount { get; set; }
        public int uniqueClassCount { get; set; }
        public double groupSizeBonusPercent { get; set; }
        public double groupXpScalingPercent { get; set; }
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
        public string guildName { get; set; }
        public bool isCurrent { get; set; }
        public bool isFlaggedLfg { get; set; }
        public bool isOnline { get; set; }
        public bool isGrouped { get; set; }
        public bool canFlagLfg { get; set; }
        public string lfgUnavailableReason { get; set; }
        public double lfgBufferPercent { get; set; }
        public DateTime? lfgBufferPausedUntil { get; set; }
        public string lfgNote { get; set; }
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

    public class GroupJoinRequestDto
    {
        public string requestId { get; set; }
        public string leaderCharacterId { get; set; }
        public string characterId { get; set; }
        public string name { get; set; }
        public int level { get; set; }
        public int classId { get; set; }
        public string className { get; set; }
        public string guildName { get; set; }
        public int realm { get; set; }
        public string message { get; set; }
        public DateTime requestedAt { get; set; }
        public DateTime expiresAt { get; set; }
    }

    public class GroupJoinRequestResult
    {
        public bool success { get; set; }
        public string message { get; set; }
        public string error { get; set; }

        public static GroupJoinRequestResult Success(string message)
        {
            return new GroupJoinRequestResult
            {
                success = true,
                message = message
            };
        }

        public static GroupJoinRequestResult Fail(string error)
        {
            return new GroupJoinRequestResult
            {
                success = false,
                error = error,
                message = error
            };
        }
    }

    public class GroupInviteResult
    {
        public bool success { get; set; }
        public string message { get; set; }
        public string error { get; set; }

        public static GroupInviteResult Success(string message)
        {
            return new GroupInviteResult
            {
                success = true,
                message = message
            };
        }

        public static GroupInviteResult Fail(string error)
        {
            return new GroupInviteResult
            {
                success = false,
                error = error,
                message = error
            };
        }
    }
}
