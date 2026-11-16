using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.ServerProperties;
using DOL.Language;
using static DOL.GS.GameObject;
using Blackthorn.GS;

namespace DOL.GS
{
    /// <summary>
    /// This class represents a Group inside the game
    /// </summary>
    public class Group : IGameStaticItemOwner
    {
        private readonly List<GameLiving> _groupMembers;
        private readonly Dictionary<string, DateTime> _standingMemberJoinedAt;
        private readonly Lock _groupMembersLock = new();
        private GroupMemberPositionUpdateTimer _memberPositionUpdateTimer;

        // [BT]
        private AbstractMission _mission;
        private GroupLevelSync _levelSync;
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public byte MemberCount
        {
            get
            {
                lock (_groupMembersLock)
                {
                    return (byte) _groupMembers.Count;
                }
            }
        }

        public GameLiving LivingLeader { get; private set; }

        public GamePlayer Leader
        {
            get => LivingLeader as GamePlayer;
            private set => LivingLeader = value;
        }

        public bool AutosplitLoot { get; set; } = true;
        public bool AutosplitCoins { get; set; } = true;

        // Loot roll mode for BTUI group loot rolls. Lives only as long as the group; a leader
        // change does not reset it, and disbanding the group discards it. Ignored while the
        // group is part of a battlegroup (the battlegroup's mode takes precedence).
        public LootRollMode LootRollMode { get; set; } = LootRollMode.Raid;

        // Loot roll decision timer (seconds). Same lifetime/precedence rules as LootRollMode.
        public int LootRollTimerSeconds { get; set; } = GroupLootRollService.DecisionSeconds;

        // Minimum mob level for a drop to be rolled for. Null means "use the current mode's default".
        public int? LootRollMobMinimumLevel { get; set; }

        // Raid roll quota: max rolls a member may make per quota window. Same lifetime/precedence rules.
        public int LootRollMaxRolls { get; set; } = GroupLootRollService.RollsPerCooldownWindow;

        // Minimum item utility a Raid drop must have before it is rolled for. Same lifetime/precedence rules.
        public int LootRollMinUtility { get; set; } = GroupLootRollService.MinimumUtility;

        // True while the leader has paused Raid loot rolls. While paused, qualifying Raid drops are held in
        // PausedLootRolls instead of dropping/rolling, and released when the leader resumes. Same lifetime rules.
        public bool LootRollPaused { get; set; }
        public List<PausedLootRoll> PausedLootRolls { get; } = new();
        public byte Status { get; set; } = 0x0A;
        public GroupLevelSync LevelSync => LazyInitializer.EnsureInitialized(ref _levelSync, () => new GroupLevelSync(this));
        public bool LevelSyncEnabled => _levelSync?.Enabled == true;

        public AbstractMission Mission
        {
            get;
            set
            {
                field = value;

                foreach (GamePlayer groupMember in GetPlayersInTheGroup())
                {
                    groupMember.Out.SendQuestListUpdate();

                    if (value != null)
                        groupMember.Out.SendMessage(field.Description, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        public Group(GameLiving leader)
        {
            LivingLeader = leader;
            _groupMembers = new(Properties.GROUP_MAX_MEMBER);
            _memberPositionUpdateTimer = new(this);
            _standingMemberJoinedAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        }

        public List<GameLiving> GetMembersInTheGroup()
        {
            List<GameLiving> temp = GameLoop.GetListForTick<GameLiving>();

            lock (_groupMembersLock)
            {
                temp.AddRange(_groupMembers);
            }

            return temp;
        }

        public List<GamePlayer> GetPlayersInTheGroup()
        {
            return GetPlayersInTheGroup(out _);
        }

        public List<GamePlayer> GetPlayersInTheGroup(out GamePlayer leader)
        {
            List<GamePlayer> temp = GameLoop.GetListForTick<GamePlayer>();

            lock (_groupMembersLock)
            {
                leader = LivingLeader as GamePlayer;

                foreach (GameLiving groupMember in _groupMembers)
                {
                    if (groupMember is GamePlayer player)
                        temp.Add(player);
                }
            }

            return temp;
        }

        public bool HasPlayerCompanion(GamePlayer player, out bool hasNonDownleveledPlayer)
        {
            hasNonDownleveledPlayer = false;
            bool containsPlayer = false;
            bool hasCompanion = false;
            lock (_groupMembersLock)
            {
                foreach (GameLiving member in _groupMembers)
                {
                    if (member is not GamePlayer groupPlayer)
                        continue;

                    if (groupPlayer == player)
                        containsPlayer = true;
                    else
                        hasCompanion = true;

                    if (!groupPlayer.IsActivelyDownleveled)
                        hasNonDownleveledPlayer = true;
                }
            }

            return containsPlayer && hasCompanion;
        }

        public bool HasActiveDownlevelMember()
        {
            lock (_groupMembersLock)
            {
                foreach (GameLiving groupMember in _groupMembers)
                {
                    if (groupMember is GamePlayer player && player.IsActivelyDownleveled)
                        return true;
                }
            }

            return false;
        }

        public bool AddMember(GameLiving living)
        {
            int memberCount;

            if (living is BTPlayer btPlayer && TaskmasterService.GetPlayerTask(btPlayer) != null)
            {
                TaskmasterService.CancelPlayerTask(btPlayer);
                btPlayer.Out.SendMessage("The Taskmaster's charge fades as you answer your allies' call.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            ContenderBounty contenderUnitToJoin = null;

            if (living is GamePlayer contenderCandidate)
            {
                if (ContenderHuntState.PlayerIsActive(contenderCandidate) || ContenderHuntState.IsPlayerQueued(contenderCandidate))
                {
                    contenderCandidate.Out.SendMessage("You cannot join a group while you are active or queued in the hunt. Leave the hunt first.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                foreach (GamePlayer groupMember in GetPlayersInTheGroup())
                {
                    contenderUnitToJoin = ContenderHuntState.GetBountyForContender(groupMember);

                    if (contenderUnitToJoin != null)
                        break;
                }

                if (contenderUnitToJoin != null && !ContenderRoster.IsEligibleToJoin(contenderCandidate, out string contenderReason))
                {
                    contenderCandidate.Out.SendMessage($"You cannot join this group while it hunts: {contenderReason}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (Leader != null && Leader != contenderCandidate)
                        Leader.Out.SendMessage($"{contenderCandidate.Name} cannot join the hunt: {contenderReason}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    return false;
                }
            }

            if (living is GamePlayer joiningPlayer)
            {
                lock (_groupMembersLock)
                {
                    foreach (GameLiving member in _groupMembers)
                    {
                        if (member is GamePlayer groupPlayer && !CharacterModeRules.CanInteract(joiningPlayer, groupPlayer))
                            return false;
                    }
                }
            }

            // // Hardcore check: HC players can only group with other HC players
            // if (living is GamePlayer HCplayer)
            // {
            //     bool isHardcore = HCplayer.HCFlag && !HCplayer.HCCompleted;
            //
            //     // Check if any current group member has incompatible HC status
            //     lock (_groupMembersLock)
            //     {
            //         foreach (GameLiving member in _groupMembers)
            //         {
            //             if (member is GamePlayer groupPlayer)
            //             {
            //                 bool memberIsHardcore = groupPlayer.HCFlag && !groupPlayer.HCCompleted;
            //
            //                 if (isHardcore != memberIsHardcore)
            //                 {
            //                     if (isHardcore)
            //                         HCplayer.Out.SendMessage("You cannot join a group with non-hardcore players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //                     else
            //                         HCplayer.Out.SendMessage("You cannot join a group with hardcore players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //
            //                     return false;
            //                 }
            //             }
            //         }
            //     }
            // }

            lock (_groupMembersLock)
            {
                if (_groupMembers.Count >= Properties.GROUP_MAX_MEMBER || living.Group != null)
                    return false;

                _groupMembers.Add(living);
                memberCount = _groupMembers.Count;
                living.Group = this;
                living.GroupIndex = (byte) (memberCount - 1);
                SetStandingMemberJoinedAt(living);
            }

            // Update the group size cache first so the listed size is accurate for the messages below.
            // If the joining player carries a higher cached size from a previous group, all current
            // members are raised to that size. The timer from the original group is preserved.
            UpdateScoutingGroupSizeCache();
            BTPlayer btJoiner = living as BTPlayer;
            int listedSize = btJoiner?.HighestRecentGroupSize ?? memberCount;

            SendMessageToGroupMembers($"{living.Name} has joined the group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            if (listedSize > memberCount && memberCount > 1)
                SendMessageToGroupMembers($"Your group size is currently {memberCount}. This group is currently listed as a group of {listedSize} ({GroupSizeCache.GetRemainingSeconds(btJoiner)} seconds remaining).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else
                SendMessageToGroupMembers($"Your group size is currently {memberCount}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (living is GamePlayer player)
            {
                if (contenderUnitToJoin != null)
                    ContenderRoster.AddMemberToUnit(contenderUnitToJoin, player);

                LiveGroupFinderService.Instance.RemoveFlagsForGroupedPlayer(player);
                player.Duel?.Stop();
                ReadOnlySpan<GameLiving> membersInGroup = CollectionsMarshal.AsSpan(GetMembersInTheGroup());
                player.Out.SendGroupMembersUpdate(membersInGroup);
                player.Out.SendGroupMembersIconsUpdate(membersInGroup);
                AbstractMission groupMission = Mission;

                if (groupMission != null)
                {
                    // Quest list updates also carry task/mission text for newer clients.
                    player.Out.SendQuestListUpdate();
                    player.Out.SendMessage(groupMission.Description, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                // Part of the hack to make friendly pets untargetable (or targetable again) with TAB on a PvP server.
                // We could also check for non controlled pets (turrets for example) around the player, but it isn't very important.
                if (GameServer.Instance.Configuration.ServerType is EGameServerType.GST_PvP)
                {
                    IControlledBrain controlledBrain = player.ControlledBrain;
                    Guild playerGuild = player.Guild;
                    bool updateOneself = false;

                    // Update how the added player sees their pet and themself.
                    if (controlledBrain != null)
                    {
                        SendControlledBodyGuildID(player, playerGuild, controlledBrain.Body);
                        updateOneself = true;
                    }

                    // Let's all be friends.
                    foreach (GamePlayer groupMember in GetPlayersInTheGroup())
                    {
                        if (groupMember == living)
                            continue;

                        Guild groupMemberGuild = groupMember.Guild;

                        if (controlledBrain != null)
                        {
                            // Update how the group member sees the added player's pet and themself.
                            SendControlledBodyGuildID(groupMember, groupMemberGuild, controlledBrain.Body);
                            groupMember.Out.SendObjectGuildID(groupMember, groupMemberGuild ?? GuildMgr.DummyGuild);
                        }

                        IControlledBrain groupMemberControlledBrain = groupMember.ControlledBrain;

                        if (groupMemberControlledBrain != null)
                        {
                            // Update how the added player sees the group member's pet and themself.
                            SendControlledBodyGuildID(player, playerGuild, groupMemberControlledBrain.Body);
                            updateOneself = true;
                        }
                    }

                    if (updateOneself)
                        player.Out.SendObjectGuildID(player, playerGuild ?? GuildMgr.DummyGuild);
                }
            }

            // [BT] Groups that contain a downleveled player cannot keep XP off enabled.
            if (HasActiveDownlevelMember())
            {
                foreach (GamePlayer groupMember in GetPlayersInTheGroup())
                {
                    if (!groupMember.GainXPPreference)
                        groupMember.Out.SendMessage("XP gain is enabled while a group member is using /downlevel. Your /xp off setting will apply again afterwards.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                }
            }

            UpdateMember(living, true);
            UpdateMemberIcons(living, true);
            UpdateGroupWindow();
            GameEventMgr.Notify(GroupEvent.MemberJoined, this, new MemberJoinedEventArgs(living));

            // [BT] Cancel any manual downlevel the joining member had active, so a subsequent sync recompute treats them as a fresh activation.
            if (living is GamePlayer downlevelJoiner)
            {
                ECSGameEffect manualDownLevelEffect = EffectListService.GetEffectOnTarget(downlevelJoiner, eEffect.DownLevel);

                // Not mid fight though: joining a group must not lift a nearly dead player to full level.
                if (manualDownLevelEffect != null && DownLevelExitGuard.EndWhenDisengaged(downlevelJoiner))
                    downlevelJoiner.Out.SendMessage("Your manual downlevel has been removed upon joining a group.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }

            // [BT] Bring the joining member in line with the group's synced level.
            if (LevelSyncEnabled)
            {
                if (living is GamePlayer joiningSyncedPlayer)
                    joiningSyncedPlayer.Out.SendMessage("Group level sync is active in this group. Your level will be synced to the group's lowest member.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);

                _levelSync.Recompute();
            }

            // [BT] Update LFG posting if group leader has one
            LFGPostingService.Instance?.HandleGroupMembershipChange(this);

			_ = AccountFriendService.TrackRecentGroupMembersAsync(GetPlayersInTheGroup());
            RealmStandingService.TrackSocialContacts(GetPlayersInTheGroup(), GetStandingMemberJoinedAtSnapshot());

            return true;
        }

        public bool RemoveMember(GameLiving living)
        {
            List<GamePlayer> recentGroupMembers;
            AbstractMission groupMission;
            ContenderBounty contenderUnitToLeave = living is GamePlayer contenderLeaver ? ContenderHuntState.GetBountyForContender(contenderLeaver) : null;

            // Loot rolls and paused drops can outlive the group member's world object.
            // Remove the player while Group is still available to the cleanup routine.
            if (living is GamePlayer lootLeavingPlayer)
                GroupLootRollService.RemovePlayer(lootLeavingPlayer);

            lock (_groupMembersLock)
            {
                if (!_groupMembers.Remove(living))
                    return false;

                groupMission = Mission;
                living.Group = null;
                living.GroupIndex = 0xFF;

                if (_groupMembers.Count < 1)
                    DisbandGroup();

                recentGroupMembers = _groupMembers.OfType<GamePlayer>().ToList();
            }

            if (living is GamePlayer leavingPlayer)
            {
                recentGroupMembers.Add(leavingPlayer);
            }

            _ = AccountFriendService.TrackRecentGroupMembersAsync(recentGroupMembers);
            RealmStandingService.TrackSocialContacts(recentGroupMembers, GetStandingMemberJoinedAtSnapshot());
            RemoveStandingMemberJoinedAt(living);

            SendMessageToGroupMembers($"{living.Name} has left the group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Start the group size memory countdown from the exact moment the player leaves.
            if (living is BTPlayer leavingBtPlayer)
                GroupSizeCache.StartCountdown(leavingBtPlayer);

            UpdateScoutingGroupSizeCache();

            if (contenderUnitToLeave != null)
                ContenderRoster.RemoveMemberFromUnit(contenderUnitToLeave, living as GamePlayer, true);

            // Update Player.
            if (living is GamePlayer player)
            {
                player.Out.SendGroupWindowUpdate();

                if (groupMission != null)
                {
                    // Quest list updates also carry task/mission text for newer clients.
                    player.Out.SendQuestListUpdate();
                }

                List<ECSGameAbilityEffect> abilityEffects = player.effectListComponent.GetAbilityEffects();

                // Cancel ability effects.
                foreach (ECSGameAbilityEffect abilityEffect in abilityEffects)
                {
                    switch (abilityEffect.EffectType)
                    {
                        case eEffect.Guard:
                        {
                            if (abilityEffect is GuardECSGameEffect guard)
                            {
                                if (guard.Source is GamePlayer && guard.Target is GamePlayer)
                                    _ = guard.End();
                            }

                            continue;
                        }
                        case eEffect.Protect:
                        {
                            if (abilityEffect is ProtectECSGameEffect protect)
                            {
                                if (protect.Source is GamePlayer && protect.Target is GamePlayer)
                                    _ = protect.End();
                            }

                            continue;
                        }
                        case eEffect.Intercept:
                        {
                            if (abilityEffect is InterceptECSGameEffect intercept)
                            {
                                if (intercept.Source is GamePlayer && intercept.Target is GamePlayer)
                                    _ = intercept.End();
                            }

                            continue;
                        }
                        case eEffect.DownLevel:
                        {
                            // Leaving a synced group mid fight must not lift the player to full level.
                            DownLevelExitGuard.EndWhenDisengaged(player);

                            continue;
                        }
                    }
                }

                List<ECSGameSpellEffect> resistBuffs = new();

                foreach (ECSGameSpellEffect spellEffect in player.effectListComponent.GetSpellEffects())
                {
                    if (spellEffect.SpellHandler is not (DOL.GS.Spells.AbstractResistBuff or DOL.GS.Spells.BaseProcSpellHandler))
                        continue;

                    if (!ServerRules.AbstractServerRules.TryGetPlayerOwner(spellEffect.SpellHandler.Caster, out GamePlayer buffCaster) || buffCaster == player)
                        continue;

                    resistBuffs.Add(spellEffect);
                }

                foreach (ECSGameSpellEffect resistBuff in resistBuffs)
                    _ = resistBuff.End();

                // Part of the hack to make friendly pets untargetable (or targetable again) with TAB on a PvP server.
                // We could also check for non controlled pets (turrets for example) around the player, but it isn't very important.
                if (GameServer.Instance.Configuration.ServerType is EGameServerType.GST_PvP)
                {
                    IControlledBrain controlledBrain = player.ControlledBrain;
                    Guild playerGuild = player.Guild;
                    bool updateOneself = false;

                    // Update how the removed player sees their pet and themself.
                    if (controlledBrain != null)
                    {
                        SendControlledBodyGuildID(player, playerGuild, controlledBrain.Body);
                        updateOneself = true;
                    }

                    foreach (GamePlayer groupMember in GetPlayersInTheGroup())
                    {
                        if (groupMember == living)
                            continue;

                        Guild groupMemberGuild = groupMember.Guild;

                        if (playerGuild == null || groupMemberGuild == null || playerGuild != groupMemberGuild)
                        {
                            // Update how the group member sees the removed player's pet.
                            // There shouldn't be any need to update them.
                            if (controlledBrain != null)
                                SendControlledBodyGuildID(groupMember, playerGuild, controlledBrain.Body);

                            IControlledBrain groupMemberControlledBrain = groupMember.ControlledBrain;

                            // Update how the removed player sees the group member's pet and themself.
                            if (groupMemberControlledBrain != null)
                            {
                                SendControlledBodyGuildID(player, groupMemberGuild, groupMemberControlledBrain.Body);
                                updateOneself = true;
                            }
                        }
                    }

                    if (updateOneself)
                        player.Out.SendObjectGuildID(player, playerGuild ?? GuildMgr.DummyGuild);
                }

                player.Out.SendMessage("You leave your group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (player is BTPlayer btLeaver)
                {
                    int effectiveSize = GroupSizeCache.GetEffectiveSize(btLeaver);
                    int remainingSeconds = GroupSizeCache.GetRemainingSeconds(btLeaver);

                    if (effectiveSize > 1 && remainingSeconds > 0)
                        player.Out.SendMessage($"Your group size is currently {effectiveSize} ({remainingSeconds} seconds remaining).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                player.Notify(GamePlayerEvent.LeaveGroup, player);
            }

            lock (_groupMembersLock)
            {
                int memberCount = _groupMembers.Count;

                if (memberCount == 1)
                {
                    // Disband the group.
                    _ = RemoveMember(_groupMembers[0]);
                }
                else if (memberCount > 1 && LivingLeader == living)
                {
                    // Assign a new leader.
                    LivingLeader = _groupMembers.OfType<GamePlayer>().First() ?? _groupMembers[0];
                    SendMessageToGroupMembers($"{Leader.Name} is the new group leader.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            UpdateGroupIndexes();
            UpdateGroupWindow();
            GameEventMgr.Notify(GroupEvent.MemberDisbanded, this, new MemberDisbandedEventArgs(living));

            // [BT] The remaining members may now sync to a different level.
            if (LevelSyncEnabled)
                _levelSync.Recompute();

            // [BT] Update LFG posting if group leader has one
            LFGPostingService.Instance?.HandleGroupMembershipChange(this);

            return true;
        }

        // Part of the hack to make friendly pets untargetable (or targetable again) with TAB on a PvP server.
        // Calls 'SendObjectGuildID' on the player and looks for all controlled NPCs controlled by 'controlledBody' recursively.
        private static void SendControlledBodyGuildID(GamePlayer player, Guild playerGuild, GameNPC controlledBody)
        {
            IControlledBrain[] npcControlledBrains = controlledBody.ControlledNpcList;

            if (npcControlledBrains != null)
            {
                foreach (IControlledBrain npcControlledBrain in npcControlledBrains.Where(x => x != null))
                    SendControlledBodyGuildID(player, playerGuild, npcControlledBrain.Body);
            }

            player.Out.SendObjectGuildID(controlledBody, playerGuild ?? GuildMgr.DummyGuild);
        }

        public void DisbandGroup()
        {
            _ = GroupMgr.RemoveGroup(this);
            Mission?.ExpireMission();

            // Drop any Raid loot held while paused back to the ground so it isn't lost with the group.
            GroupLootRollService.ReleaseHeldDropsToGround(this);

            if (_memberPositionUpdateTimer != null)
            {
                _memberPositionUpdateTimer.Stop();
                _memberPositionUpdateTimer = null;
            }

            _levelSync?.Stop();

            lock (_groupMembersLock)
            {
                LivingLeader = null;
                _groupMembers.Clear();
                _standingMemberJoinedAt.Clear();
            }
        }

        private void SetStandingMemberJoinedAt(GameLiving living)
        {
            string accountName = GetStandingGroupMemberKey(living);
            if (accountName == null)
                return;

            _standingMemberJoinedAt[accountName] = DateTime.UtcNow;
        }

        private void RemoveStandingMemberJoinedAt(GameLiving living)
        {
            string accountName = GetStandingGroupMemberKey(living);
            if (accountName == null)
                return;

            _standingMemberJoinedAt.Remove(accountName);
        }

        private IReadOnlyDictionary<string, DateTime> GetStandingMemberJoinedAtSnapshot()
        {
            lock (_groupMembersLock)
            {
                return new Dictionary<string, DateTime>(_standingMemberJoinedAt, StringComparer.OrdinalIgnoreCase);
            }
        }

        private static string GetStandingGroupMemberKey(GameLiving living)
        {
            if (living is not GamePlayer player || string.IsNullOrWhiteSpace(player.Client?.Account?.Name))
                return null;

            return player.Client.Account.Name.Trim().ToLowerInvariant();
        }

        private void UpdateGroupIndexes()
        {
            var shiftedMembers = GameLoop.GetListForTick<GameLiving>();

            lock (_groupMembersLock)
            {
                for (int i = 0; i < _groupMembers.Count; i++)
                {
                    if (_groupMembers[i].GroupIndex == (byte) i)
                        continue;

                    _groupMembers[i].GroupIndex = (byte) i;
                    shiftedMembers.Add(_groupMembers[i]);
                }
            }

            if (shiftedMembers.Count > 0)
            {
                ReadOnlySpan<GameLiving> shiftedMembersSpan = CollectionsMarshal.AsSpan(shiftedMembers);
                UpdateMembers(shiftedMembersSpan, true);
                UpdateMembersIcons(shiftedMembersSpan, true);
            }
        }

        /// <summary>
        /// Propagates the highest cached group size to all members.
        /// See <see cref="GroupSizeCache.PropagateToGroup"/> for full documentation.
        /// </summary>
        private void UpdateScoutingGroupSizeCache()
        {
            lock (_groupMembersLock)
            {
                GroupSizeCache.PropagateToGroup(_groupMembers);
            }
        }

        public bool MakeLeader(GameLiving living)
        {
            GameLiving oldLeader;

            lock (_groupMembersLock)
            {
                if (LivingLeader == living || living == null || living.Group != this)
                    return false;

                byte index = living.GroupIndex;

                oldLeader = _groupMembers[0];
                _groupMembers[index] = oldLeader;
                _groupMembers[0] = living;
                LivingLeader = living;
                living.GroupIndex = 0;
                oldLeader.GroupIndex = index;
            }

            UpdateMembers([oldLeader, living], true);
            UpdateMembersIcons([oldLeader, living], true);
            UpdateGroupWindow();
            SendMessageToGroupMembers($"{Leader.Name} is the new group leader.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }

        public bool SwitchPlayers(GameLiving source, GameLiving target)
        {
            lock (_groupMembersLock)
            {
                if (source == target || !_groupMembers.Contains(source) || !_groupMembers.Contains(target))
                    return false;

                byte sourceIndex = source.GroupIndex;
                byte targetIndex = target.GroupIndex;

                source.GroupIndex = targetIndex;
                _groupMembers[targetIndex] = source;
                target.GroupIndex = sourceIndex;
                _groupMembers[sourceIndex] = target;
            }

            UpdateMembers([source, target], true);
            UpdateMembersIcons([source, target], true);
            UpdateGroupWindow();
            SendMessageToGroupMembers($"Switched group member {source.Name} with {target.Name}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }

        public GamePlayer GetMemberByIndex(byte index)
        {
            GamePlayer player = null;

            lock (_groupMembersLock)
            {
                player = _groupMembers.Count > index ? _groupMembers[index] as GamePlayer : null;
            }

            return player;
        }

        public virtual void SendMessageToGroupMembers(GameLiving from, string msg, eChatType type, eChatLoc loc)
        {
            string message = from != null ? $"[Party] {from.GetName(0, true)}: \"{msg}\"" : $"[Party] {msg}";
            SendMessageToGroupMembers(message, type, loc);
        }

        public virtual void SendMessageToGroupMembers(string msg, eChatType type, eChatLoc loc)
        {
            foreach (GamePlayer player in GetPlayersInTheGroup())
                player.Out.SendMessage(msg, type, loc);
        }

        public void UpdateMember(GameLiving living, bool updateOtherRegions)
        {
            UpdateMembers([living], updateOtherRegions);
        }

        public void UpdateMembers(ReadOnlySpan<GameLiving> livings, bool updateOtherRegions)
        {
            foreach (GamePlayer player in GetPlayersInTheGroup())
            {
                List<GameLiving> updatesForPlayer = GameLoop.GetListForTick<GameLiving>();

                foreach (GameLiving living in livings)
                {
                    if (living.Group != this)
                        continue;

                    if (updateOtherRegions || player.CurrentRegion == living.CurrentRegion)
                        updatesForPlayer.Add(living);
                }

                if (updatesForPlayer.Count > 0)
                    player.Out.SendGroupMembersUpdate(CollectionsMarshal.AsSpan(updatesForPlayer));
            }
        }

        public void UpdateAllToMember(GamePlayer player, bool updateOtherRegions)
        {
            if (player.Group != this)
                return;

            List<GameLiving> updatesForPlayer = GameLoop.GetListForTick<GameLiving>();

            foreach (GameLiving living in GetMembersInTheGroup())
            {
                if (updateOtherRegions || living.CurrentRegion == player.CurrentRegion)
                    updatesForPlayer.Add(living);
            }

            if (updatesForPlayer.Count > 0)
                player.Out.SendGroupMembersUpdate(CollectionsMarshal.AsSpan(updatesForPlayer));
        }

        public void UpdateMemberIcons(GameLiving living, bool updateOtherRegions)
        {
            UpdateMembersIcons([living], updateOtherRegions);
        }

        public void UpdateMembersIcons(ReadOnlySpan<GameLiving> livings, bool updateOtherRegions)
        {
            foreach (GamePlayer player in GetPlayersInTheGroup())
            {
                List<GameLiving> updatesForPlayer = GameLoop.GetListForTick<GameLiving>();

                foreach (GameLiving living in livings)
                {
                    if (living.Group != this)
                        continue;

                    if (updateOtherRegions || player.CurrentRegion == living.CurrentRegion)
                        updatesForPlayer.Add(living);
                }

                if (updatesForPlayer.Count > 0)
                    player.Out.SendGroupMembersIconsUpdate(CollectionsMarshal.AsSpan(updatesForPlayer));
            }
        }

        public void UpdateAllToMemberIcons(GamePlayer player, bool updateOtherRegions)
        {
            if (player.Group != this)
                return;

            List<GameLiving> updatesForPlayer = GameLoop.GetListForTick<GameLiving>();

            foreach (GameLiving living in GetMembersInTheGroup())
            {
                if (updateOtherRegions || living.CurrentRegion == player.CurrentRegion)
                    updatesForPlayer.Add(living);
            }

            if (updatesForPlayer.Count > 0)
                player.Out.SendGroupMembersIconsUpdate(CollectionsMarshal.AsSpan(updatesForPlayer));
        }

        public void UpdateGroupWindow()
        {
            foreach (GamePlayer player in GetPlayersInTheGroup())
                player.Out.SendGroupWindowUpdate();
        }

        public string Name => $"{(Leader == null || MemberCount <= 0 ? "leaderless" : $"{Leader.Name}'s")} group (size: {MemberCount})";

        public object GameStaticItemOwnerComparand => null;

        public TryPickUpResult TryAutoPickUpMoney(GameMoney money)
        {
            return TryPickUpMoney(Leader, money);
        }

        public TryPickUpResult TryAutoPickUpItem(WorldInventoryItem inventoryItem)
        {
            // We don't care if players have auto loot enabled, or if they can see the item (the item isn't added to the world yet anyway), or who attacked last, etc.
            return TryPickUpItem(Leader, inventoryItem);
        }

        public TryPickUpResult TryPickUpMoney(GamePlayer source, GameMoney money)
        {
            money.AssertLockAcquisition();

            if (!AutosplitCoins)
                return TryPickUpResult.DoesNotWant;

            List<GamePlayer> eligibleMembers = new(8);

            // Members must be in visible range.
            foreach (GamePlayer member in GetPlayersInTheGroup())
            {
                // Ignores `GamePlayer.AutoSplitLoot`.
                if (member.ObjectState is eObjectState.Active && member.CanSeeObject(money))
                    eligibleMembers.Add(member);
            }

            if (eligibleMembers.Count == 0)
            {
                source.Out.SendMessage(LanguageMgr.GetTranslation(source.Client.Account.Language, "GamePlayer.PickupObject.NoOneGroupWantsMoney"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return TryPickUpResult.Blocked;
            }

            SplitMoneyBetweenEligibleMembers(eligibleMembers, money);
            _ = money.RemoveFromWorld();
            return TryPickUpResult.Success;

            static void SplitMoneyBetweenEligibleMembers(List<GamePlayer> eligibleMembers, GameMoney money)
            {
                long splitMoney = (long) Math.Ceiling((double) money.Value / eligibleMembers.Count);
                long moneyToPlayer;

                foreach (GamePlayer eligibleMember in eligibleMembers)
                {
                    moneyToPlayer = eligibleMember.ApplyGuildDues(splitMoney);

                    if (moneyToPlayer > 0)
                    {
                        eligibleMember.AddMoney(EMoneySource.MobKill, moneyToPlayer, LanguageMgr.GetTranslation(eligibleMember.Client.Account.Language, eligibleMembers.Count > 1 ? "GamePlayer.PickupObject.YourLootShare" : "GamePlayer.PickupObject.YouPickUp", Money.GetString(splitMoney)));
                        InventoryLogging.LogInventoryAction("(ground)", eligibleMember, eInventoryActionType.Loot, splitMoney);
                    }
                }
            }
        }

        public TryPickUpResult TryPickUpItem(GamePlayer source, WorldInventoryItem item)
        {
            item.AssertLockAcquisition();

            // A group is only able to pick up items if auto split is enabled. Otherwise, solo logic should apply.
            // Group members are filtered to exclude far away players or players with auto split solo enabled.
            // A player with enough room in his inventory is chosen randomly.
            // If there is none, the item should simply stays on the ground.
            // Items discarded by players can only be picked up by those same players.
            if (!AutosplitLoot || item.IsPlayerDiscarded)
                return TryPickUpResult.DoesNotWant;

            List<GamePlayer> eligibleMembers = new(8);

            // Members must be in visible range.
            foreach (GamePlayer member in GetPlayersInTheGroup())
            {
                if (member.ObjectState is eObjectState.Active && member.AutoSplitLoot && member.CanSeeObject(item))
                    eligibleMembers.Add(member);
            }

            if (eligibleMembers.Count == 0)
            {
                source.Out.SendMessage(LanguageMgr.GetTranslation(source.Client.Account.Language, "GamePlayer.PickupObject.NoOneWantsThis", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return TryPickUpResult.Blocked;
            }

            if (!GiveItemToRandomEligibleMember(eligibleMembers, item.Item, out GamePlayer eligibleMember))
                return TryPickUpResult.Blocked;

            // Only trigger for items that came from mobs
            if (eligibleMember is BTPlayer btPlayer && !string.IsNullOrEmpty(item.Item.Creator) && !item.Item.IsCrafted)
            {
                btPlayer.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(item.Item));
            }

            Message.SystemToOthers(source, LanguageMgr.GetTranslation(source.Client.Account.Language, "GamePlayer.PickupObject.GroupMemberPicksUp", Name, item.Item.GetName(1, false)), eChatType.CT_System);
            SendMessageToGroupMembers(LanguageMgr.GetTranslation(source.Client.Account.Language, "GamePlayer.PickupObject.Autosplit", item.Item.GetName(1, true), eligibleMember.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            InventoryLogging.LogInventoryAction("(ground)", eligibleMember, eInventoryActionType.Loot, item.Item.Template, item.Item.IsStackable ? item.Item.Count : 1);
            _ = item.RemoveFromWorld();
            return TryPickUpResult.Success;

            static bool GiveItemToRandomEligibleMember(List<GamePlayer> eligibleMembers, DbInventoryItem item, out GamePlayer eligibleMember)
            {
                int randomIndex;
                int lastIndex;

                do
                {
                    lastIndex = eligibleMembers.Count - 1;
                    randomIndex = Util.Random(0, lastIndex);
                    eligibleMember = eligibleMembers[randomIndex];

                    if (GiveItem(eligibleMember, item))
                        return true;

                    eligibleMember.Out.SendMessage(LanguageMgr.GetTranslation(eligibleMember.Client.Account.Language, "GamePlayer.PickupObject.BackpackFull"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    eligibleMembers.SwapRemoveAt(randomIndex);
                } while (eligibleMembers.Count > 0);

                return false;

                static bool GiveItem(GamePlayer player, DbInventoryItem item)
                {
                    return item.IsStackable ?
                        player.Inventory.AddTemplate(item, item.Count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) :
                        player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item);
                }
            }
        }

        public bool IsGroupInCombat()
        {
            lock (_groupMembers)
            {
                return _groupMembers.Any(static m => m.InCombat);
            }
        }

        public bool IsInTheGroup(GameLiving living)
        {
            lock (_groupMembers)
            {
                return _groupMembers.Contains(living);
            }
        }

        public string GroupMemberString(GamePlayer player)
        {
            StringBuilder text = new(64);
            BattleGroup battlegroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            bool isFirstMember = true;

            foreach (GamePlayer groupMember in GetPlayersInTheGroup())
            {
                if (battlegroup.IsInTheBattleGroup(groupMember))
                {
                    // Only show <Leader> tag for the actual group leader
                    if (groupMember == this.Leader)
                        _ = text.Append("<Leader> ");

                    _ = text.Append("(I)");
                }

                _ = text.Append($"{groupMember.Name}");

                // Add semicolon after leader, space after other members
                if (isFirstMember && groupMember == this.Leader)
                {
                    _ = text.Append(" ; ");
                    isFirstMember = false;
                }
                else
                {
                    _ = text.Append(" ");
                }
            }

            return text.ToString();
        }

        public string GroupMemberClassString()
        {
            StringBuilder text = new(64);

            foreach (GamePlayer groupMember in GetPlayersInTheGroup())
                _ = text.Append($"{groupMember.Name} ({groupMember.CharacterClass.Name}) ");

            return text.ToString();
        }

        private class GroupMemberPositionUpdateTimer : ECSGameTimerWrapperBase
        {
            public const int POSITION_UPDATE_INTERVAL = 2500;

            private readonly Group _group;

            public GroupMemberPositionUpdateTimer(Group group) : base(null)
            {
                _group = group;
                Start(POSITION_UPDATE_INTERVAL);
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (_group.LivingLeader == null)
                    return 0;

                var playersInGroup = _group.GetPlayersInTheGroup();

                foreach (GamePlayer player in playersInGroup)
                    player.Out.SendGroupMembersMapUpdate(CollectionsMarshal.AsSpan(playersInGroup));

                return POSITION_UPDATE_INTERVAL;
            }
        }
    }
}
