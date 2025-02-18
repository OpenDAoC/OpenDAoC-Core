using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using ECS.Debug;
using log4net;

namespace DOL.GS
{
    public class AutoGroupService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = "AutoGroupService";
        private static long LastGroupTick = 0;
        private static long LastPurgeTick = 0;
        
        public static List<int> PrimarySpeedClassIDs = [4, 24, 48];
        public static List<int> SecondarySpeedClassIDs = [5, 8, 26, 29, 41, 46];
        public static List<int> StealthClassIDs = [3, 4, 9, 23, 25, 49, 50];
        public static List<int> SupportClassIDs = [48, 6, 47, 10, 26, 28, 46];
        
        private static Dictionary<GamePlayer, bool> PlayerQueue = new(); //bool represents if player is willing to lead or not
        private static Dictionary<GamePlayer, long> PlayerMessagingCooldown = new();
        
        private static string LeaderWaitMessage = "You are currently flagged as a willing group leader. Please wait for a group to form around you.";
        private static string LeadershipEncouragementMessage = "There are currently no open groups and no willing group leaders in the autogroup queue. Please wait for a group to form or type `/autogroup leader on` to have a group form around you.";

        public static void Tick(bool isDebugging = false)
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);
            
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
                                && SupportClassIDs.Contains(x.Key.CharacterClass.ID) 
                                && (autogroup.WantsLowbies ? x.Key.Level >= 35 && x.Key.Level <= 50 : x.Key.Level == 50));
                            if (supportPlayer.Key != null)
                            {
                                autogroup.AddMember(supportPlayer.Key);
                                addedSomeone = true;
                                PlayerQueue.Remove(supportPlayer.Key);
                            }
                        }

                        //try to populate a primary speed class if needed
                        if (!addedSomeone && autogroup.NeedsSpeed())
                        {
                            var speedPlayer = PlayerQueue.FirstOrDefault(x =>
                                x.Key.Realm == autogroup.Leader.Realm 
                                && x.Key.Group == null
                                && PrimarySpeedClassIDs.Contains(x.Key.CharacterClass.ID) 
                                && (autogroup.WantsLowbies ? x.Key.Level >= 35 && x.Key.Level <= 50 : x.Key.Level == 50));
                            if (speedPlayer.Key != null)
                            {
                                autogroup.AddMember(speedPlayer.Key);
                                addedSomeone = true;
                                PlayerQueue.Remove(speedPlayer.Key);
                            }
                        }

                        //if we still need speed and we have a secondary speed class, add them
                        if (!addedSomeone && autogroup.NeedsSpeed() && !autogroup.GetPlayersInTheGroup().Any(x => SecondarySpeedClassIDs.Contains(x.CharacterClass.ID)))
                        {
                            var speedPlayer = PlayerQueue.FirstOrDefault(x =>
                                x.Key.Realm == autogroup.Leader.Realm 
                                && x.Key.Group == null
                                && SecondarySpeedClassIDs.Contains(x.Key.CharacterClass.ID) 
                                && (autogroup.WantsLowbies ? x.Key.Level >= 35 && x.Key.Level <= 50 : x.Key.Level == 50));
                            if (speedPlayer.Key != null)
                            {
                                autogroup.AddMember(speedPlayer.Key);
                                addedSomeone = true;
                                PlayerQueue.Remove(speedPlayer.Key);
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
                                    && ((autogroup.WantsStealthers && autogroup.NeedsStealth()) || !StealthClassIDs.Contains(x.Key.CharacterClass.ID)) 
                                    && (autogroup.WantsLowbies ? x.Key.Level >= 35 && x.Key.Level <= 50 : x.Key.Level == 50)
                                );

                                if (player.Key != null)
                                {
                                    autogroup.AddMember(player.Key);
                                    PlayerQueue.Remove(player.Key);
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
                                PlayerQueue.Add(player, false);

                            GroupMgr.RemoveGroup(autogroup);
                            player.Out.SendMessage($"There was an error during autogroup formation. You have been removed from the group and readded to the queue. Please file a bug report in discord with details on what happened.", eChatType.CT_YouDied, eChatLoc.CL_SystemWindow);
                        }
                    }
                }

                //requery GetAutoGroupsWithOpenSlots() to get updated values after adding players above
                var autoGroups = GroupMgr.GetAutoGroupsWithOpenSlots();

                if (autoGroups.All(group => group.GetPlayersInTheGroup().Count >= group.DesiredGroupSize - 2) || autoGroups.Count == 0)
                {
                    //find someone willing to be a leader
                    if (PlayerQueue.ContainsValue(true) && PlayerQueue.Count > 1)
                    {
                        try
                        {
                            var leader = PlayerQueue.FirstOrDefault(x => x.Value && x.Key.Group == null);
                            var secondMember = PlayerQueue.FirstOrDefault(x => x.Key.Realm == leader.Key.Realm && !x.Value && x.Key.Group == null);
                            if (leader.Key == null || secondMember.Key == null) return;
                            var group = new AutoGroup(leader.Key);
                            group.AddMember(leader.Key);
                            group.AddMember(secondMember.Key);
                            GroupMgr.AddGroup(group);
                            PlayerQueue.Remove(leader.Key);
                            PlayerQueue.Remove(secondMember.Key);
                        }
                        catch (Exception e)
                        {
                            log.Error($"Error during autogroup creation. {e}");
                        }
                    }
                    else
                    {
                        foreach (var pair in PlayerQueue)
                        {
                            try
                            {
                                var player = pair.Key;

                                if (!PlayerMessagingCooldown.ContainsKey(player))
                                {
                                    if(PlayerQueue[player]) player.Client.Out.SendMessage(LeaderWaitMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    else player.Client.Out.SendMessage(LeadershipEncouragementMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    
                                    PlayerMessagingCooldown.Add(player, GameLoop.GameLoopTime);
                                }
                                else if (PlayerMessagingCooldown[player] + (ServerProperties.Properties.AUTOGROUP_FORMATION_INTERVAL * 5000) <= GameLoop.GameLoopTime)
                                {
                                    if(PlayerQueue[player]) player.Client.Out.SendMessage(LeaderWaitMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    else player.Client.Out.SendMessage(LeadershipEncouragementMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    
                                    PlayerMessagingCooldown[player] = GameLoop.GameLoopTime;
                                }
                            }
                            catch (Exception e)
                            {
                                log.Error($"Error while messaging players in the autogroup queue. {e}");
                                ServiceUtils.HandleServiceException(e, SERVICE_NAME, pair.Key.Client, pair.Key);
                            }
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
                }
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }

        private static readonly Lock QueueLock = new ();

        public static void QueuePlayer(GamePlayer player)
        {
            if (player == null) return;

            lock (QueueLock)
            {
                if (PlayerQueue.ContainsKey(player))
                {
                    player.Client.Out.SendMessage("You are already in the autogroup queue!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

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

                PlayerQueue.Add(player, leaderChoice.Value == "1");
                player.Out.SendMessage($"You have been added to the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                if (leaderChoice.Value == "1") player.Out.SendMessage($"You are currently being considered for a group leader.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        
        public static void DequeuePlayer(GamePlayer player)
        {
            if(player == null || !PlayerQueue.ContainsKey(player)) return;
            PlayerQueue.Remove(player);
            player.Out.SendMessage($"You have been removed from the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        
        public static void UpdateLeaderChoice(GamePlayer player, bool isLeader)
        {
            if(player == null || !PlayerQueue.ContainsKey(player)) return;
            PlayerQueue[player] = isLeader;
            player.Out.SendMessage($"You have updated your autogroup leader candidacy to {isLeader}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static void QueueGroup(Group group)
        {
            if(group is not AutoGroup)
                group = GroupMgr.ConvertToAutoGroup(group);
            ((AutoGroup) group).WantsAutofill = true;
            group.Leader.Out.SendMessage($"You have added your group to the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        
        public static void DequeueGroup(AutoGroup group)
        {
            group.WantsAutofill = false;
            group.Leader.Out.SendMessage($"You have removed your group from the autogroup queue.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}