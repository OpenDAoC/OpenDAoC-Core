using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS.PacketHandler;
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
    }

    public sealed class LiveGroupFinderService
    {
        private const int FlagExpirationHours = 4;
        private const int LevelRange = 5;
        private const int MaxBufferSeconds = 60 * 60;
        private const int DeclinePauseSeconds = 5 * 60;
        public const double FullBufferExperienceBonusPercent = 0.20;
        // Visibility is intentionally live-only: each newly-created group starts
        // public, and its setting is released with the group object.
        private readonly ConditionalWeakTable<Group, GroupVisibility> _groupVisibility = new();

        public static LiveGroupFinderService Instance { get; } = new LiveGroupFinderService();

        private LiveGroupFinderService()
        {
        }

        public GroupWindowDto BuildWindow(string accountName, BTPlayer currentPlayer, int? minLevel = null, int? maxLevel = null)
        {
            List<DbCoreCharacter> myCharacters = LoadAccountCharacters(accountName);
            DbCoreCharacter currentCharacter = currentPlayer?.DBCharacter ?? GetLastPlayedCharacter(myCharacters);

            List<DbLfgFlag> myFlags = GetFlagsForAccount(accountName);
            HashSet<string> myFlaggedCharacterIds = BuildFlaggedCharacterIds(myFlags);
            Dictionary<string, DbLfgFlag> myFlagsByCharacterId = BuildFlagsByCharacterId(myFlags);

            Group currentGroup = currentPlayer?.Group;
            List<GroupWindowMemberDto> groupMembers = BuildGroupMembers(currentPlayer, currentCharacter, currentGroup, out GamePlayer groupLeader);
            GroupBonusBreakdownDto currentBonusBreakdown = GroupBonusCalculator.GetBreakdown(
                GetMemberClassIds(groupMembers),
                groupMembers.Count > 1);
            double currentGroupBonus = currentBonusBreakdown.totalBonusPercent;

            foreach (GroupWindowMemberDto member in groupMembers)
            {
                double withoutMemberBonus = GroupBonusCalculator.GetDisplayBonusPercent(
                    GetMemberClassIds(groupMembers, member.characterId),
                    groupMembers.Count - 1 > 1);

                member.bonusContributionPercent = Math.Max(0, currentGroupBonus - withoutMemberBonus);
            }

            myCharacters.Sort((left, right) => CompareAccountCharacters(left, right, currentCharacter));
            List<GroupWindowCharacterDto> myCharacterDtos = new(myCharacters.Count);
            foreach (DbCoreCharacter character in myCharacters)
            {
                GamePlayer onlinePlayer = ClientService.Instance.GetPlayerByDBID(character.ObjectId);
                myFlagsByCharacterId.TryGetValue(character.ObjectId, out DbLfgFlag characterFlag);
                string unavailableReason = GetLfgUnavailableReason(character, currentCharacter, onlinePlayer);
                bool isFlaggedLfg = unavailableReason == null && myFlaggedCharacterIds.Contains(character.ObjectId);
                myCharacterDtos.Add(new GroupWindowCharacterDto
                {
                    characterId = character.ObjectId,
                    name = character.Name,
                    level = character.Level,
                    classId = character.Class,
                    realm = character.Realm,
                    isCurrent = currentCharacter != null && character.ObjectId == currentCharacter.ObjectId,
                    isFlaggedLfg = isFlaggedLfg,
                    isOnline = onlinePlayer != null,
                    isGrouped = onlinePlayer?.Group != null,
                    canFlagLfg = unavailableReason == null,
                    lfgUnavailableReason = unavailableReason,
                    lfgBufferPercent = characterFlag != null
                        ? GetBufferPercent(characterFlag)
                        : 0,
                    lfgBufferPausedUntil = characterFlag != null
                        ? GetBufferPausedUntil(characterFlag)
                        : null,
                    lfgNote = characterFlag?.Note
                });
            }

            var visibleCandidates = BuildVisibleCandidates(accountName, currentCharacter, groupMembers, currentBonusBreakdown, minLevel, maxLevel);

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
                        isFlaggedLfg = currentGroup == null && myFlaggedCharacterIds.Contains(currentCharacter.ObjectId),
                        isOnline = currentPlayer != null,
                        isGrouped = currentGroup != null,
                        canFlagLfg = currentGroup == null,
                        lfgBufferPercent = myFlagsByCharacterId.TryGetValue(currentCharacter.ObjectId, out DbLfgFlag flag)
                            ? GetBufferPercent(flag)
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
                    lfgBufferBonusPercent = GetProjectedLfgBufferExperienceBonusPercent(GetMemberCharacterIds(groupMembers)),
                    isFull = groupMembers.Count >= 8,
                    isLeader = groupLeader == currentPlayer,
                    isPublic = GetGroupVisibility(currentGroup, groupLeader),
                    members = groupMembers
                },
                myCharacters = myCharacterDtos,
                lfgCandidates = visibleCandidates,
                publicGroups = currentCharacter == null
                    ? new List<PublicGroupDto>()
                    : BuildPublicGroups(currentGroup, currentCharacter.Realm)
            };
        }

        public GroupWindowDto SetGroupVisibility(string accountName, BTPlayer currentPlayer, bool isPublic)
        {
            if (currentPlayer?.Group == null)
                return new GroupWindowDto { success = false, error = "You must be in a group to change its visibility." };

            if (currentPlayer.Group.Leader != currentPlayer)
                return new GroupWindowDto { success = false, error = "Only the group leader can change group visibility." };

            GroupVisibility visibility = _groupVisibility.GetOrCreateValue(currentPlayer.Group);
            visibility.isPublic = isPublic;
            return BuildWindow(accountName, currentPlayer);
        }

        private bool GetGroupVisibility(Group group, GamePlayer leader = null)
        {
            if (group == null || (leader ?? group.Leader) == null)
                return false;

            return !_groupVisibility.TryGetValue(group, out GroupVisibility visibility) || visibility.isPublic;
        }

        private List<PublicGroupDto> BuildPublicGroups(Group currentGroup, int realm)
        {
            List<PublicGroupDto> publicGroups = new();
            HashSet<Group> seenGroups = new();
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                Group group = player?.Group;
                if (group == null || group == currentGroup || !seenGroups.Add(group))
                    continue;

                List<GamePlayer> members = group.GetPlayersInTheGroup(out GamePlayer leader);
                if (!GetGroupVisibility(group, leader))
                    continue;

                if ((int?)leader?.Realm != realm)
                    continue;

                if (members.Count == 0)
                    continue;

                int minLevel = int.MaxValue;
                int maxLevel = int.MinValue;
                foreach (GamePlayer member in members)
                {
                    minLevel = Math.Min(minLevel, member.Level);
                    maxLevel = Math.Max(maxLevel, member.Level);
                }

                publicGroups.Add(new PublicGroupDto
                {
                    leaderCharacterId = leader.InternalID,
                    leaderName = leader.Name,
                    leaderZoneName = leader.CurrentZone?.Description ?? "Unknown zone",
                    minLevel = minLevel,
                    maxLevel = maxLevel,
                    memberCount = members.Count,
                    capacity = Properties.GROUP_MAX_MEMBER,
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
                    isLeader = member == leader
                });
            }

            result.Sort((left, right) => right.isLeader.CompareTo(left.isLeader));
            return result;
        }

        private sealed class GroupVisibility
        {
            public bool isPublic = true;
        }

        public GroupWindowDto ReplaceFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds, string note)
        {
            return ReplaceFlags(accountName, currentPlayer, characterIds, new Dictionary<string, string>(), note);
        }

        public GroupWindowDto ReplaceFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds, IDictionary<string, string> notesByCharacterId, string fallbackNote = null)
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

                GameServer.Database.DeleteObject(flag);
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
                    GameServer.Database.AddObject(flag);
                else
                    GameServer.Database.SaveObject(flag);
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
                GameServer.Database.DeleteObject(flagsToRemove);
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

            RemoveFlagsForAccount(player.AccountName);
        }

        public void ClearFlagsForAccount(string accountName)
        {
            RemoveFlagsForAccount(accountName);
        }

        public GroupWindowDto RemoveFlags(string accountName, BTPlayer currentPlayer, IEnumerable<string> characterIds)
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

                GameServer.Database.DeleteObject(flag);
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
            if (string.IsNullOrWhiteSpace(note))
                return null;

            note = note.Trim();
            return note.Length <= 120 ? note : note[..120];
        }

        public GroupInviteResult InviteCandidate(GamePlayer inviter, string characterId)
        {
            if (inviter == null)
                return GroupInviteResult.Fail("You must be in the realm to invite a player.");

            if (string.IsNullOrWhiteSpace(characterId))
                return GroupInviteResult.Fail("That LFG flag is no longer available.");

            DbLfgFlag flag = GameServer.Database.SelectObject<DbLfgFlag>(
                DB.Column(nameof(DbLfgFlag.CharacterId)).IsEqualTo(characterId));

            if (flag == null || flag.ExpiresAt <= DateTime.UtcNow)
                return GroupInviteResult.Fail("That LFG flag is no longer available.");

            if (string.Equals(flag.AccountName, inviter.AccountName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(flag.CharacterId, inviter.InternalID, StringComparison.OrdinalIgnoreCase))
            {
                return GroupInviteResult.Fail("You can't invite yourself.");
            }

            GamePlayer target = ClientService.Instance.GetPlayerByDBID(flag.CharacterId);
            if (target == null)
            {
                GameClient accountClient = ClientService.Instance.GetClientFromAccountName(flag.AccountName);
                GamePlayer currentCharacter = accountClient?.Player;

                if (currentCharacter != null && !string.IsNullOrWhiteSpace(currentCharacter.Name))
                {
                    string message = $"Your runner finds {currentCharacter.Name} in the field, not {flag.CharacterName}. Send word with /send {currentCharacter.Name} if you still wish to parley.";
                    inviter.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return GroupInviteResult.Fail(message);
                }

                return GroupInviteResult.Fail($"{flag.CharacterName} is no longer in the realm.");
            }

            if (inviter.Group != null && inviter.Group.Leader != inviter)
                return GroupInviteResult.Fail("You are not the leader of your group.");

            if (inviter.Group != null && inviter.Group.MemberCount >= GameServer.ServerRules.GetGroupCap(inviter, target))
                return GroupInviteResult.Fail("The group is full.");

            if (!GameServer.ServerRules.IsAllowedToGroup(inviter, target, false))
                return GroupInviteResult.Fail("That player cannot join your group.");

            if (target.Group != null)
                return GroupInviteResult.Fail("The player is still in a group.");

            inviter.Out.SendMessage($"You have invited {target.Name} to join your group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            target.Out.SendGroupInviteCommand(inviter, $"{inviter.Name} has invited you to join\n{inviter.GetPronoun(1, false)} group. Do you wish to join?");
            target.Out.SendMessage($"{inviter.Name} has invited you to join {inviter.GetPronoun(1, false)} group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return GroupInviteResult.Success($"Invitation sent to {target.Name}.");
        }

        private List<GroupWindowCandidateDto> BuildVisibleCandidates(
            string accountName,
            DbCoreCharacter currentCharacter,
            List<GroupWindowMemberDto> groupMembers,
            GroupBonusBreakdownDto currentBonusBreakdown,
            int? requestedMinLevel,
            int? requestedMaxLevel)
        {
            if (currentCharacter == null)
                return new List<GroupWindowCandidateDto>();

            int realm = currentCharacter.Realm;
            DateTime now = DateTime.UtcNow;
            List<DbLfgFlag> activeFlags = new();
            foreach (DbLfgFlag flag in GameServer.Database.SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.Realm)).IsEqualTo(realm)))
            {
                if (flag != null &&
                    flag.ExpiresAt > now &&
                    !string.Equals(flag.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                {
                    activeFlags.Add(flag);
                }
            }

            HashSet<string> groupedFlagAccounts = new(StringComparer.OrdinalIgnoreCase);
            foreach (DbLfgFlag flag in activeFlags)
            {
                if (IsFlagAccountGrouped(flag))
                {
                    groupedFlagAccounts.Add(flag.AccountName ?? string.Empty);
                }
            }

            HashSet<string> currentGroupMemberIds = BuildMemberIdSet(groupMembers);

            List<int> groupClassIds = GetMemberClassIds(groupMembers);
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

                List<int> projectedClassIds = new(groupClassIds);
                projectedClassIds.Add(flag.ClassId);
                GroupBonusBreakdownDto projectedBreakdown = canAddToGroup
                    ? GroupBonusCalculator.GetBreakdown(projectedClassIds, projectedClassIds.Count > 1)
                    : currentBonusBreakdown;
                double projectedBonus = projectedBreakdown?.totalBonusPercent ?? currentGroupBonus;

                candidates.Add(new GroupWindowCandidateDto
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
                });
            }

            candidates.Sort((left, right) => CompareCandidates(left, right, currentCharacter.Level));
            return candidates;
        }

        private static bool IsFlagAccountGrouped(DbLfgFlag flag)
        {
            if (flag == null)
                return false;

            if (ClientService.Instance.GetPlayerByDBID(flag.CharacterId)?.Group != null)
                return true;

            GameClient client = ClientService.Instance.GetClientFromAccountName(flag.AccountName);
            return client?.Player?.Group != null;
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
            HashSet<string> ids = BuildNonEmptyStringSet(characterIds);

            if (ids.Count == 0)
                return 0;

            DateTime now = DateTime.UtcNow;
            List<DbLfgFlag> flags = new();
            foreach (DbLfgFlag flag in GameServer.Database.SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.ExpiresAt)).IsGreaterThan(now)))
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

        private static double GetProjectedLfgBufferExperienceBonusPercent(IEnumerable<string> characterIds)
        {
            HashSet<string> ids = BuildNonEmptyStringSet(characterIds);
            if (ids.Count == 0)
                return 0;

            DateTime now = DateTime.UtcNow;
            foreach (DbLfgFlag flag in GameServer.Database.SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.ExpiresAt)).IsGreaterThan(now)))
            {
                if (flag != null &&
                    ids.Contains(flag.CharacterId) &&
                    GetProjectedBufferSeconds(flag, now) >= MaxBufferSeconds)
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

            return Math.Clamp((double)GetProjectedBufferSeconds(flag, DateTime.UtcNow) / MaxBufferSeconds, 0, 1);
        }

        private static int GetProjectedBufferSeconds(DbLfgFlag flag, DateTime now)
        {
            int storedSeconds = Math.Clamp(flag?.BufferSeconds ?? 0, 0, MaxBufferSeconds);
            if (flag == null || storedSeconds >= MaxBufferSeconds || IsBufferPaused(flag, now))
                return storedSeconds;

            GamePlayer player = ClientService.Instance.GetPlayerByDBID(flag.CharacterId);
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

            List<DbCoreCharacter> characters = new();
            foreach (DbCoreCharacter character in GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column(nameof(DbCoreCharacter.AccountName)).IsEqualTo(accountName)))
            {
                if (character != null)
                {
                    characters.Add(character);
                }
            }

            return characters;
        }

        private static List<DbLfgFlag> GetFlagsForAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return new List<DbLfgFlag>();

            DateTime now = DateTime.UtcNow;
            List<DbLfgFlag> flags = new();
            foreach (DbLfgFlag flag in GameServer.Database.SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.AccountName)).IsEqualTo(accountName)))
            {
                if (flag != null && flag.ExpiresAt > now)
                {
                    flags.Add(flag);
                }
            }

            return flags;
        }

        private static void RemoveFlagsForAccount(string accountName)
        {
            List<DbLfgFlag> flags = GetAllFlagsForAccount(accountName);
            if (flags.Count > 0)
                GameServer.Database.DeleteObject(flags);
        }

        private static List<DbLfgFlag> GetAllFlagsForAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return new List<DbLfgFlag>();

            List<DbLfgFlag> flags = new();
            foreach (DbLfgFlag flag in GameServer.Database.SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.AccountName)).IsEqualTo(accountName)))
            {
                if (flag != null)
                {
                    flags.Add(flag);
                }
            }

            return flags;
        }

        private static void CleanupExpiredFlags()
        {
            List<DbLfgFlag> expiredFlags = new();
            foreach (DbLfgFlag flag in GameServer.Database.SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.ExpiresAt)).IsLessOrEqualTo(DateTime.UtcNow)))
            {
                if (flag != null)
                {
                    expiredFlags.Add(flag);
                }
            }

            if (expiredFlags.Count > 0)
                GameServer.Database.DeleteObject(expiredFlags);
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

        private static HashSet<string> BuildFlaggedCharacterIds(List<DbLfgFlag> flags)
        {
            HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
            if (flags == null)
            {
                return ids;
            }

            foreach (DbLfgFlag flag in flags)
            {
                if (!string.IsNullOrEmpty(flag?.CharacterId))
                {
                    ids.Add(flag.CharacterId);
                }
            }

            return ids;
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

        private static List<int> GetMemberClassIds(List<GroupWindowMemberDto> groupMembers, string excludedCharacterId = null)
        {
            List<int> classIds = new(groupMembers?.Count ?? 0);
            if (groupMembers == null)
            {
                return classIds;
            }

            foreach (GroupWindowMemberDto member in groupMembers)
            {
                if (member == null ||
                    (excludedCharacterId != null && string.Equals(member.characterId, excludedCharacterId, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                classIds.Add(member.classId);
            }

            return classIds;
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
        public List<GroupWindowMemberDto> members { get; set; } = new List<GroupWindowMemberDto>();
    }

    public class PublicGroupDto
    {
        public string leaderCharacterId { get; set; }
        public string leaderName { get; set; }
        public string leaderZoneName { get; set; }
        public int minLevel { get; set; }
        public int maxLevel { get; set; }
        public int memberCount { get; set; }
        public int capacity { get; set; }
        public List<PublicGroupMemberDto> members { get; set; } = new List<PublicGroupMemberDto>();
    }

    public class PublicGroupMemberDto
    {
        public string characterId { get; set; }
        public string name { get; set; }
        public int level { get; set; }
        public int classId { get; set; }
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
