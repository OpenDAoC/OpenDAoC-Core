using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class AutoGroupService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static long LastGroupTick = 0;
        private static long LastPurgeTick = 0;
        
        public static List<int> PrimarySpeedClassIDs = [4, 24, 48];
        public static List<int> SecondarySpeedClassIDs = [5, 8, 26, 29, 41, 46];
        public static List<int> StealthClassIDs = [3, 4, 9, 23, 25, 49, 50];
        public static List<int> SupportClassIDs = [48, 6, 47, 10, 26, 28, 46];
        public static List<int> TankClassIDs = [1, 2, 11, 19, 21, 22, 43, 44, 45]; // Paladin, Armsman, Mercenary, Reaver, Thane, Warrior, Blademaster, Hero, Champion
        
        private static Dictionary<GamePlayer, (bool isLeader, eAutoGroupType groupType)> PlayerQueue = new(); // isLeader and groupType
        private static Dictionary<GamePlayer, long> PlayerMessagingCooldown = new();
        
        private static string LeaderWaitMessage = "You are currently flagged as a willing group leader. Please wait for a group to form around you.";
        private static string LeadershipEncouragementMessage = "There are currently no open groups and no willing group leaders in the autogroup queue. Please wait for a group to form or type `/autogroup leader on` to have a group form around you.";
        private static string StandardWaitMessage = "There are currently no open groups in the autogroup queue. Please wait and a group will form soon.";

        public static AutoGroupService Instance { get; }

        static AutoGroupService()
        {
            Instance = new();

            // Hook player disconnect to immediately clean up queue
            GameEventMgr.AddHandler(GameClientEvent.Disconnected, OnClientDisconnected);
        }

        private static void OnClientDisconnected(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GameClient client && client.Player != null)
            {
                lock (QueueLock)
                {
                    if (PlayerQueue.Remove(client.Player))
                    {
                        PlayerMessagingCooldown.Remove(client.Player);
                        log.Debug($"Removed {client.Player.Name} from autogroup queue on disconnect");
                    }
                }
            }
        }

        public override void Tick()
        {
            if (LastGroupTick + (ServerProperties.Properties.AUTOGROUP_FORMATION_INTERVAL * 1000) <= GameLoop.GameLoopTime)
            {
                LastGroupTick = GameLoop.GameLoopTime;
                //don't parallelize this service to make sure we don't double dip from the player queue
                foreach (var autogroup in GroupMgr.GetAutoGroupsWithOpenSlots())
                {
                    try
                    {
                        if (PlayerQueue.Count == 0) break;

                        //try to grab a random leader, or disband if no players
                        if (autogroup.Leader == null)
                        {
                            var leader = autogroup.GetPlayersInTheGroup().FirstOrDefault();
                            if (leader != null) autogroup.MakeLeader(leader);
                            else autogroup.DisbandGroup();
                        }

                        bool addedSomeone = false;
                        //try to populate a support class if needed
                        if (autogroup.NeedsSupport())
                        {
                            var supportPlayer = PlayerQueue.FirstOrDefault(x =>
                                x.Key.Realm == autogroup.Leader.Realm
                                && x.Key.Group == null
                                && x.Value.groupType == autogroup.GroupType
                                && autogroup.IsEligibleForGroup(x.Key)
                                && SupportClassIDs.Contains(x.Key.CharacterClass.ID));
                            if (supportPlayer.Key != null)
                            {
                                SendAutogroupInvite(autogroup.Leader, supportPlayer.Key);
                                addedSomeone = true;
                                PlayerQueue.Remove(supportPlayer.Key);
                                PlayerMessagingCooldown.Remove(supportPlayer.Key); // Clean up cooldown dictionary
                            }
                        }

                        //try to populate a tank class if needed (PvE only)
                        if (!addedSomeone && autogroup.GroupType == eAutoGroupType.PvE && autogroup.NeedsTank())
                        {
                            var tankPlayer = PlayerQueue.FirstOrDefault(x =>
                                x.Key.Realm == autogroup.Leader.Realm
                                && x.Key.Group == null
                                && x.Value.groupType == autogroup.GroupType
                                && autogroup.IsEligibleForGroup(x.Key)
                                && TankClassIDs.Contains(x.Key.CharacterClass.ID));
                            if (tankPlayer.Key != null)
                            {
                                SendAutogroupInvite(autogroup.Leader, tankPlayer.Key);
                                addedSomeone = true;
                                PlayerQueue.Remove(tankPlayer.Key);
                                PlayerMessagingCooldown.Remove(tankPlayer.Key); // Clean up cooldown dictionary
                            }
                        }

                        //try to populate a primary speed class if needed (RvR/Thid only)
                        if (!addedSomeone && autogroup.GroupType != eAutoGroupType.PvE && autogroup.NeedsSpeed())
                        {
                            var speedPlayer = PlayerQueue.FirstOrDefault(x =>
                                x.Key.Realm == autogroup.Leader.Realm
                                && x.Key.Group == null
                                && x.Value.groupType == autogroup.GroupType
                                && autogroup.IsEligibleForGroup(x.Key)
                                && PrimarySpeedClassIDs.Contains(x.Key.CharacterClass.ID));
                            if (speedPlayer.Key != null)
                            {
                                SendAutogroupInvite(autogroup.Leader, speedPlayer.Key);
                                addedSomeone = true;
                                PlayerQueue.Remove(speedPlayer.Key);
                                PlayerMessagingCooldown.Remove(speedPlayer.Key); // Clean up cooldown dictionary
                            }
                        }

                        //if we still need speed and we have a secondary speed class, add them (RvR/Thid only)
                        if (!addedSomeone && autogroup.GroupType != eAutoGroupType.PvE && autogroup.NeedsSpeed() && !autogroup.GetPlayersInTheGroup().Any(x => SecondarySpeedClassIDs.Contains(x.CharacterClass.ID)))
                        {
                            var speedPlayer = PlayerQueue.FirstOrDefault(x =>
                                x.Key.Realm == autogroup.Leader.Realm
                                && x.Key.Group == null
                                && x.Value.groupType == autogroup.GroupType
                                && autogroup.IsEligibleForGroup(x.Key)
                                && SecondarySpeedClassIDs.Contains(x.Key.CharacterClass.ID));
                            if (speedPlayer.Key != null)
                            {
                                SendAutogroupInvite(autogroup.Leader, speedPlayer.Key);
                                addedSomeone = true;
                                PlayerQueue.Remove(speedPlayer.Key);
                                PlayerMessagingCooldown.Remove(speedPlayer.Key); // Clean up cooldown dictionary
                            }
                        }

                        //add anyone else
                        if (!addedSomeone)
                        {
                            bool needsBoth = autogroup.NeedsSpeed() && autogroup.NeedsSupport();
                            bool needsOne = autogroup.NeedsSpeed() ^ autogroup.NeedsSupport();
                            bool groupAlmostFull = autogroup.MemberCount >= autogroup.DesiredGroupSize - (needsBoth ? 2 : 1);

                            if (!groupAlmostFull)
                            {
                                var player = PlayerQueue.FirstOrDefault(x =>
                                    x.Key.Realm == autogroup.Leader.Realm
                                    && x.Key.Group == null
                                    && x.Value.groupType == autogroup.GroupType
                                    && autogroup.IsEligibleForGroup(x.Key)
                                    && (autogroup.GroupType == eAutoGroupType.PvE || // PvE: accept all classes including stealthers
                                        ((autogroup.WantsStealthers && autogroup.NeedsStealth()) || !StealthClassIDs.Contains(x.Key.CharacterClass.ID)))
                                );

                                if (player.Key != null)
                                {
                                    SendAutogroupInvite(autogroup.Leader, player.Key);
                                    PlayerQueue.Remove(player.Key);
                                    PlayerMessagingCooldown.Remove(player.Key); // Clean up cooldown dictionary
                                }
                            }
                        }
                    } catch (Exception e)
                    {
                        log.Error($"Error during autogroup formation. {e}");
                        foreach (var player in autogroup.GetPlayersInTheGroup())
                        {
                            autogroup.RemoveMember(player);
                            if (!PlayerQueue.ContainsKey(player))
                                PlayerQueue.Add(player, (false, autogroup.GroupType));

                            GroupMgr.RemoveGroup(autogroup);
                            player.Out.SendMessage($"There was an error during autogroup formation. You have been removed from the group and readded to the queue. Please file a bug report in discord with details on what happened.", eChatType.CT_YourDeath, eChatLoc.CL_SystemWindow);
                        }
                    }
                }

                //requery GetAutoGroupsWithOpenSlots() to get updated values after adding players above
                var autoGroups = GroupMgr.GetAutoGroupsWithOpenSlots();

                if (autoGroups.All(group => group.GetPlayersInTheGroup().Count >= group.DesiredGroupSize - 2) || autoGroups.Count == 0)
                {
                    //find someone willing to be a leader for each group type
                    foreach (eAutoGroupType groupType in Enum.GetValues<eAutoGroupType>())
                    {
                        // For PvE and Thid, everyone is a potential leader. For RvR, respect leadership toggles
                        bool requireLeaderFlag = groupType == eAutoGroupType.RvR;

                        if ((requireLeaderFlag ? PlayerQueue.Any(x => x.Value.isLeader && x.Value.groupType == groupType) : true) &&
                            PlayerQueue.Count(x => x.Value.groupType == groupType) > 1)
                        {
                            try
                            {
                                var leader = requireLeaderFlag
                                    ? PlayerQueue.FirstOrDefault(x => x.Value.isLeader && x.Value.groupType == groupType && x.Key.Group == null)
                                    : PlayerQueue.FirstOrDefault(x => x.Value.groupType == groupType && x.Key.Group == null);
                                var secondMember = PlayerQueue.FirstOrDefault(x => x.Key.Realm == leader.Key.Realm && x.Key != leader.Key && x.Value.groupType == groupType && x.Key.Group == null);
                                if (leader.Key == null || secondMember.Key == null) continue;

                                // Don't create the group yet - let DialogResponseHandler create it when the invite is accepted
                                PlayerQueue.Remove(secondMember.Key);
                                PlayerMessagingCooldown.Remove(secondMember.Key); // Clean up cooldown dictionary
                                SendAutogroupInvite(leader.Key, secondMember.Key);
                            }
                            catch (Exception e)
                            {
                                log.Error($"Error during autogroup creation. {e}");
                            }
                        }
                    }

                    // Send messages to players in queue if no groups can be formed
                    foreach (var pair in PlayerQueue.Where(x => x.Key.Group == null))
                    {
                        try
                        {
                            var player = pair.Key;
                            var (isLeader, groupType) = pair.Value;

                           if (!PlayerMessagingCooldown.TryGetValue(player, out var lastMessageTime) || 
                                lastMessageTime + (ServerProperties.Properties.AUTOGROUP_FORMATION_INTERVAL * 5000) <= GameLoop.GameLoopTime)
                            {
                                string message = groupType == eAutoGroupType.RvR
                                    ? (isLeader ? LeaderWaitMessage : LeadershipEncouragementMessage)
                                    : StandardWaitMessage;
                            
                                player.Client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                PlayerMessagingCooldown[player] = GameLoop.GameLoopTime;
                            }
                        }
                        catch (Exception e)
                        {
                            log.Error($"Error while messaging players in the autogroup queue. {e}");
                            GameServiceUtils.HandleServiceException(e, ServiceName, pair.Key.Client, pair.Key);
                        }
                    }
                }
            }
            
            if(LastPurgeTick + Properties.AUTOGROUP_FORMATION_INTERVAL * 1000 <= GameLoop.GameLoopTime)
            {
                LastPurgeTick = GameLoop.GameLoopTime;
                var playersToRemove = PlayerQueue.Where(x => x.Key.Client == null || x.Key.Client.Account == null || x.Key.Group != null).ToList();
                foreach (var player in playersToRemove)
                {
                    PlayerQueue.Remove(player.Key);
                    PlayerMessagingCooldown.Remove(player.Key); // Clean up cooldown dictionary to prevent memory leak
                }
            }
        }

        private static readonly Lock QueueLock = new ();

        public static void QueuePlayer(GamePlayer player, eAutoGroupType groupType = eAutoGroupType.RvR)
        {
            if (player == null) return;

            lock (QueueLock)
            {
                // Hardcore players cannot join autogroups
                if (player.HCFlag && !player.HCCompleted)
                {
                    player.Out.SendMessage("Hardcore players cannot join autogroups.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (PlayerQueue.ContainsKey(player))
                {
                    player.Client.Out.SendMessage("You are already in the autogroup queue!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (log.IsWarnEnabled)
                    log.Warn($"[DBTRACE_CONTEXT] Autogroup queue: querying DOLCharactersXCustomParam for autogroup_leader. character={player.Name} objectId={player.ObjectId}");

                var leaderChoice = DOLDB<DbCoreCharacterXCustomParam>.SelectObject(DB.Column("DOLCharactersObjectId").IsEqualTo(player.ObjectId).And(DB.Column("KeyName").IsEqualTo("autogroup_leader")));
                if (leaderChoice == null)
                {
                    leaderChoice = new DbCoreCharacterXCustomParam
                    {
                        DOLCharactersObjectId = player.ObjectId,
                        KeyName = "autogroup_leader",
                        Value = "0"
                    };
                    GameServer.Database.AddObject(leaderChoice);
                }

                PlayerQueue.Add(player, (leaderChoice.Value == "1", groupType));
                player.Out.SendMessage($"You have been added to the {groupType} autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                if (leaderChoice.Value == "1" && groupType == eAutoGroupType.RvR) player.Out.SendMessage($"You are currently being considered for a group leader.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        
        public static void DequeuePlayer(GamePlayer player)
        {
            if(player == null || !PlayerQueue.ContainsKey(player)) return;

            lock (QueueLock)
            {
                PlayerQueue.Remove(player);
                PlayerMessagingCooldown.Remove(player); // Clean up cooldown dictionary to prevent memory leak
            }

            player.Out.SendMessage($"You have been removed from the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        
        public static void UpdateLeaderChoice(GamePlayer player, bool isLeader)
        {
            if(player == null || !PlayerQueue.ContainsKey(player)) return;

            lock (QueueLock)
            {
                var (_, groupType) = PlayerQueue[player];
                PlayerQueue[player] = (isLeader, groupType);
            }

            player.Out.SendMessage($"You have updated your autogroup leader candidacy to {isLeader}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static void QueueGroup(Group group, eAutoGroupType groupType = eAutoGroupType.RvR)
        {
            if(group is not AutoGroup)
                group = GroupMgr.ConvertToAutoGroup(group, groupType);
            var autoGroup = (AutoGroup)group;
            autoGroup.WantsAutofill = true;
            autoGroup.GroupType = groupType;
            group.Leader.Out.SendMessage($"You have added your group to the {groupType} autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        
        public static void DequeueGroup(AutoGroup group)
        {
            group.WantsAutofill = false;
            group.Leader.Out.SendMessage($"You have removed your group from the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void ApplyDownlevelingToPlayer(GamePlayer player, int targetLevel)
        {
            if (player.Level <= targetLevel)
                return;

            // Remove any existing downlevel effect first
            var existingEffect = EffectListService.GetEffectOnTarget(player, eEffect.DownLevel);
            if (existingEffect != null)
                existingEffect.End();

            // Apply new downlevel effect with PvE autogroup flag
            player.DownLevelTo = (byte) targetLevel;
            var effect = new DownLevelECSEffect(new ECSGameEffectInitParams(player, 0, 1, null), isPvEAutoGroupEffect: true);
            effect.Start();

            // Send message explaining the downlevel effect
            player.Out.SendMessage($"You have been downleveled from level {player.Level} to level {targetLevel} to match your PvE group leader.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Your stats and abilities have been adjusted. This effect will be removed when you leave the group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void RemoveDownlevelingEffect(GamePlayer player)
        {
            var effect = EffectListService.GetEffectOnTarget(player, eEffect.DownLevel);
            if (effect != null)
                effect.End();
        }

        private static void SendAutogroupInvite(GamePlayer leader, GamePlayer target)
        {
            if (leader == null || target == null)
                return;

            // Store the autogroup type on the leader so DialogResponseHandler knows to create an AutoGroup
            if (leader.Group is AutoGroup existingAutoGroup)
            {
                leader.TempProperties.SetProperty("autogroup_type", existingAutoGroup.GroupType);
            }
            else
            {
                // For new group formation, check if the leader is still in queue to get their group type
                if (PlayerQueue.TryGetValue(leader, out var queueData))
                {
                    leader.TempProperties.SetProperty("autogroup_type", queueData.groupType);
                }
            }

            target.Out.SendGroupInviteCommand(leader, $"{leader.Name} has invited you to join a group.\nDo you wish to join?");
            target.Out.SendMessage($"{leader.Name} has invited you to join a group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
