using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DOL.Events;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.Language;
using DOL.Logging;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.PlayerInitRequest, "Region Entering Init Request", eClientStatus.PlayerInGame)]
    public class PlayerInitRequestHandler : PacketHandler
    {
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            GamePlayer player = client.Player;
            player.Out.SendUpdatePoints();
            player.TargetObject = null;
            player.Out.SendRegionColorScheme(); // Update the region color scheme which may be wrong due to ALLOW_ALL_REALMS support.

            if (player.CurrentRegion != null)
            {
                player.CurrentRegion.Notify(RegionEvent.PlayerEnter, player.CurrentRegion, new RegionPlayerEventArgs(player));
                if (player.IsAlive)
                    player.Out.SendPlayerRevive(player);
            }

            player.Out.SendTime();
            bool checkInstanceLogin = false;
            bool updateTempProperties = false;

            // If player is entering the game on this PlayerInit.
            if (!player.EnteredGame)
            {
                updateTempProperties = true;
                player.EnteredGame = true;
                player.Notify(GamePlayerEvent.GameEntered, player);
                EffectHelper.RestoreAllEffects(player);
                checkInstanceLogin = true;
            }
            else
            {
                player.Notify(GamePlayerEvent.RegionChanged, player);

                if (player.isInBG)
                {
                    BattleGroup bg = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                    bg?.OnMemberEnteredRegion(player);
                }
            }

            if (player.TempProperties.GetProperty<bool>(GamePlayer.RELEASING_PROPERTY))
            {
                player.TempProperties.RemoveProperty(GamePlayer.RELEASING_PROPERTY);
                player.Notify(GamePlayerEvent.Revive, player);
                player.Notify(GamePlayerEvent.Released, player);
            }

            if (player.Group != null)
            {
                player.Group.UpdateGroupWindow();
                player.Group.UpdateAllToMember(player, true);
                player.Group.UpdateAllToMemberIcons(player, true);
                player.Group.UpdateMember(player, true);
                player.Group.UpdateMemberIcons(player, true);
            }

            player.Out.SendPlayerInitFinished(0);
            player.TargetObject = null;
            player.StartHealthRegeneration();
            player.StartPowerRegeneration();
            player.StartEnduranceRegeneration();

            if (player.Guild != null)
                SendGuildMessagesToPlayer(player);

            SendHouseRentRemindersToPlayer(player);

            if (player.Level > 1 && ServerProperties.Properties.MOTD != string.Empty)
                player.Out.SendMessage(ServerProperties.Properties.MOTD, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else if (player.Level == 1)
                player.Out.SendStarterHelp();

            // Temporary pre-launch notice: show on login, rather than on every region change.
            if (checkInstanceLogin)
            {
                player.Out.SendMessage("Over the next few days we'll be unleashing a lot of bots into the world, they'll play the game as normal; please note:", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("these bots are ONLY for load testing purposes, we're using them to optimise the performance of the server; they will not exist on/after launch", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("If they kill your mobs over the next few days; sorry, feel free to slap them in-game", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            if (ServerProperties.Properties.ENABLE_DEBUG)
                player.Out.SendMessage("Server is running in DEBUG mode!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if ((ePrivLevel) player.Client.Account.PrivLevel < ePrivLevel.GM)
            {
                if (player.PreviousLoginDate.AddMinutes(ServerProperties.Properties.NEAR_KEEP_RELOG_GRACE_PERIOD) < DateTime.Now)
                    CheckNearbyKeepAndMoveIfUnsafe(player);

                if (ServerProperties.Properties.TELEPORT_LOGIN_BG_LEVEL_EXCEEDED)
                    CheckBGLevelCapForPlayerAndMoveIfNecessary(player);
            }

            //[BT]
            // Check the client patch gate independently of the realm switching timer.
            bool inBorderKeepSafeArea = player.CurrentZone != null && BorderKeeps.IsInBorderKeepSafeArea(player.CurrentZone.ID, player.Y);

            if (player.CurrentZone?.IsRvR == true && !inBorderKeepSafeArea && !RealmSwitchingTimer.HasMinimumBtClientRvrVersion(player))
            {
                RealmSwitchingTimer.SendBtClientVersionDeniedMessage(player);
                player.MoveToBind();
            }
            // Check realm switching timer for RvR zone access
            else if (ServerProperties.Properties.REALM_SWITCHING_ENABLED)
            {
                // Check if player is logging into an RvR zone with active timer
                if (player.CurrentZone?.IsRvR == true && !inBorderKeepSafeArea && !RealmSwitchingTimer.CanAccessRvR(player))
                {
                    double timeLeft = RealmSwitchingTimer.GetTimeLeftOnTimer(player);
                    string message = string.Format(ServerProperties.Properties.REALM_SWITCH_RVR_DENIED_MESSAGE, Math.Ceiling(timeLeft));

                    player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage("You have been moved to your bind point due to realm switching restrictions.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    if (ServerProperties.Properties.LOG_REALM_SWITCHING)
                    {
                        Log.Info($"Player {player.Name} ({player.Client.Account.Name}) attempted to login to RvR zone with active realm switching timer, moving to bind point");
                    }

                    // Set a temporary property to prevent duplicate messages during the move
                    player.TempProperties.SetProperty("MOVED_BY_REALM_TIMER", true);
                    player.MoveToBind();
                }
            }

            if (checkInstanceLogin)
            {
                if (WorldMgr.Regions[player.CurrentRegionID] == null || player.CurrentRegion == null || player.CurrentRegion.IsInstance)
                {
                    Log.WarnFormat($"{player.Name}:{player.Client.Account.Name} logging into instance or CurrentRegion is null, moving to bind!");
                    player.MoveToBind();
                }
            }

            if (player.IsUnderwater)
                player.IsDiving = true;

            if (updateTempProperties)
            {
                if (ServerProperties.Properties.ACTIVATE_TEMP_PROPERTIES_MANAGER_CHECKUP)
                {
                    try
                    {
                        IList<TempPropertiesManager.TempPropContainer> TempPropContainerList = TempPropertiesManager.TempPropContainerList.Where(item => item.OwnerID == player.DBCharacter.ObjectId).ToList();

                        foreach (TempPropertiesManager.TempPropContainer container in TempPropContainerList)
                        {
                            if (long.TryParse(container.Value, out long result))
                            {
                                player.TempProperties.SetProperty(container.TempPropString, result);

                                if (ServerProperties.Properties.ACTIVATE_TEMP_PROPERTIES_MANAGER_CHECKUP_DEBUG)
                                    Log.Debug($"Container {container.TempPropString} with value {container.Value} for player {player.Name} was removed from container list, TempProperties added");
                            }

                            TempPropertiesManager.TempPropContainerList.TryRemove(container);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Debug($"Error in TempPropertiesManager when searching TempProperties to apply: {e}");
                    }
                }
            }

            static void CheckNearbyKeepAndMoveIfUnsafe(GamePlayer player)
            {
                if (player.Client.Account.PrivLevel > (uint)ePrivLevel.Player)
                    return;
                
                AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(player.CurrentRegionID, player, WorldMgr.VISIBILITY_DISTANCE);

                if (keep == null)
                    return;

                if (GameServer.KeepManager.IsEnemy(keep, player) || keep.InCombat)
                {
                    player.Out.SendMessage("This area isn't currently secure and you are being transported to a safer location.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.MoveToBind();
                }
            }

            static void CheckBGLevelCapForPlayerAndMoveIfNecessary(GamePlayer player)
            {
                // [BT] Disabled
                /*if (player.Client.Account.PrivLevel == 1 && player.CurrentRegion.IsRvR && player.CurrentRegionID != 163)
                {
                    ICollection<AbstractGameKeep> list = GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID);

                    foreach (AbstractGameKeep k in list)
                    {
                        if (k.BaseLevel >= 50)
                            continue;

                        if (player.Level > k.BaseLevel)
                        {
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerInitRequestHandler.LevelCap"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            player.MoveTo((ushort) player.BindRegion, player.BindXpos, player.BindYpos, player.BindZpos, (ushort) player.BindHeading);
                            break;
                        }
                    }
                }*/
            }

            static void SendHouseRentRemindersToPlayer(GamePlayer player)
            {
                House house = HouseMgr.GetHouseByPlayer(player);

                if (house != null)
                {
                    TimeSpan due = house.LastPaid.AddDays(ServerProperties.Properties.RENT_DUE_DAYS).AddHours(1) - DateTime.Now;

                    if ((due.Days <= 0 || due.Days < ServerProperties.Properties.RENT_DUE_DAYS) && house.KeptMoney < HouseMgr.GetRentByModel(house.Model))
                    {
                        // Sending reminder as text window as the help window wasn't properly popping up on the client.
                        List<string> message = [$"Rent for personal house {house.HouseNumber} due in {due.Days} days!"];
                        player.Out.SendCustomTextWindow("Personal House Rent Reminder", message);
                    }
                }

                if (player.Guild != null)
                {
                    House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);

                    if (guildHouse != null)
                    {
                        TimeSpan due = guildHouse.LastPaid.AddDays(ServerProperties.Properties.RENT_DUE_DAYS).AddHours(1) - DateTime.Now;

                        if ((due.Days <= 0 || due.Days < ServerProperties.Properties.RENT_DUE_DAYS) && guildHouse.KeptMoney < HouseMgr.GetRentByModel(guildHouse.Model))
                        {
                            // Sending reminder as text window as the help window wasn't properly popping up on the client.
                            List<string> message = [$"Rent for guild house {guildHouse.HouseNumber} due in {due.Days} days!"];
                            player.Out.SendCustomTextWindow("Guild House Rent Reminder", message);
                        }
                    }
                }
            }

            static void SendGuildMessagesToPlayer(GamePlayer player)
            {
                try
                {
                    if (player.GuildRank.GcHear && player.Guild.Motd != string.Empty)
                    {
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerInitRequestHandler.GuildMessage"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        player.Out.SendMessage(player.Guild.Motd, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }

                    if (player.GuildRank.OcHear && player.Guild.Omotd != string.Empty)
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerInitRequestHandler.OfficerMessage", player.Guild.Omotd), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (player.Guild.alliance != null && player.GuildRank.AcHear && player.Guild.alliance.DbAlliance.Motd != string.Empty)
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerInitRequestHandler.AllianceMessage", player.Guild.alliance.DbAlliance.Motd), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (player.GuildRank != null && (player.GuildRank.RankLevel == 0 || player.GuildRank.Invite))
                    {
                        var pending = DOL.GS.Scripts.StartDbCache.GetPendingGuildFinderApplications(player.GuildID);

                        if (pending.Count > 0)
                            player.Out.SendMessage($"Your guild has {pending.Count} pending application{(pending.Count == 1 ? string.Empty : "s")} in the Guild Finder.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"{nameof(SendGuildMessagesToPlayer)} exception, missing guild ranks for guild: {player.Guild.Name}?", ex);
                    player.Out.SendMessage("There was an error sending motd for your guild. Guild ranks may be missing or corrupted.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
        }
    }
}
