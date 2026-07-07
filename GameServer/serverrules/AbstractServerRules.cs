using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Commands;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts.discord;
using DOL.GS.ServerProperties;
using DOL.Language;
using DOL.Logging;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using OpenTelemetry.Logs;
using static DOL.GS.IGameStaticItemOwner;
using static DOL.GS.ServerRules.IServerRules;
using Blackthorn.GS.Tasks;

namespace DOL.GS.ServerRules
{
    public abstract class AbstractServerRules : IServerRules
    {
        private const int ThidrankiZoneId = 299;
        private const double ThidrankiPvpRewardMultiplier = 0.4;
        private const string DownlevelMobKillTrackerProperty = "Blackthorn.DownlevelMobKillTracker";

        List<int> AlbionIDs = new List<int> { 1, 239 }; // Albion frontier zone IDs
        List<int> MidgardIDs = new List<int> { 100, 240 }; // Midgard frontier zone IDs  
        List<int> HiberniaIDs = new List<int> { 200, 241 }; // Hibernia frontier zone IDs

        /// <summary>
        /// Defines a logger for this class.
        /// </summary>
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// This is called after the rules are created to do any event binding or other tasks
        /// </summary>
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        public virtual void Initialize()
        {
            GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(OnGameEntered));
            GameEventMgr.AddHandler(GamePlayerEvent.RegionChanged, new DOLEventHandler(OnRegionChanged));
            GameEventMgr.AddHandler(GamePlayerEvent.Released, new DOLEventHandler(OnReleased));
            m_invExpiredCallback = new GamePlayer.InvulnerabilityExpiredCallback(ImmunityExpiredCallback);
        }

        public virtual int GetGroupCap(GameLiving leader, GameLiving playerToInvite)
        {
            if (leader != null && leader.CurrentRegionID == 238)
                return Properties.GROUP_MAX_MEMBER_THIDRANKI;
            if (playerToInvite != null && playerToInvite.CurrentRegionID == 238)
                return Properties.GROUP_MAX_MEMBER_THIDRANKI;

            return Properties.GROUP_MAX_MEMBER;
        }

        /// <summary>
        /// Allows or denies a client from connecting to the server ...
        /// NOTE: The client has not been fully initialized when this method is called.
        /// For example, no account or character data has been loaded yet.
        /// </summary>
        /// <param name="client">The client that sent the login request</param>
        /// <param name="username">The username of the client wanting to connect</param>
        /// <returns>true if connection allowed, false if connection should be terminated</returns>
        /// <remarks>You can only send ONE packet to the client and this is the
        /// LoginDenied packet before returning false. Trying to send any other packet
        /// might result in unexpected behaviour on server and client!</remarks>
        public virtual bool IsAllowedToConnect(GameClient client, string username)
        {
            if (!client.Socket.Connected)
                return false;

            // Ban account
            IList<DbBans> objs;
            objs = DOLDB<DbBans>.SelectObjects(DB.Column("Type").IsEqualTo("A").Or(DB.Column("Type").IsEqualTo("B")).And(DB.Column("Account").IsEqualTo(username)));
            if (objs.Count > 0)
            {
                client.Out.SendLoginDenied(eLoginError.BannedAccount);

                if (log.IsDebugEnabled)
                    log.Debug("IsAllowedToConnect deny access to username " + username);

                return false;
            }

            // Ban IP Address or range (example: 5.5.5.%)
            string accip = client.TcpEndpointAddress;
            objs = DOLDB<DbBans>.SelectObjects(DB.Column("Type").IsEqualTo("I").Or(DB.Column("Type").IsEqualTo("B")).And(DB.Column("Ip").IsLike(accip)));
            if (objs.Count > 0)
            {
                client.Out.SendLoginDenied(eLoginError.BannedAccount);

                if (log.IsDebugEnabled)
                    log.Debug("IsAllowedToConnect deny access to IP " + accip);

                return false;
            }

            GameClient.eClientVersion min = (GameClient.eClientVersion)Properties.CLIENT_VERSION_MIN;
            if (min != GameClient.eClientVersion.VersionNotChecked && client.Version < min)
            {
                client.Out.SendLoginDenied(eLoginError.IncorrectClientVersion);

                if (log.IsDebugEnabled)
                    log.Debug("IsAllowedToConnect deny access to client version (too low) " + client.Version);

                return false;
            }

            GameClient.eClientVersion max = (GameClient.eClientVersion)Properties.CLIENT_VERSION_MAX;
            if (max != GameClient.eClientVersion.VersionNotChecked && client.Version > max)
            {
                client.Out.SendLoginDenied(eLoginError.IncorrectClientVersion);

                if (log.IsDebugEnabled)
                    log.Debug("IsAllowedToConnect deny access to client version (too high) " + client.Version);

                return false;
            }

            if (Properties.CLIENT_TYPE_MAX > -1)
            {
                GameClient.eClientType type = (GameClient.eClientType)Properties.CLIENT_TYPE_MAX;
                if ((int)client.ClientType > (int)type)
                {
                    client.Out.SendLoginDenied(eLoginError.NotAuthorizedToUseExpansionVersion);

                    if (log.IsDebugEnabled)
                        log.Debug("IsAllowedToConnect deny access to expansion pack.");

                    return false;
                }
            }

            /* Example to limit the connections from a certain IP range!
            if(client.Socket.RemoteEndPoint.ToString().StartsWith("192.168.0."))
            {
                client.Out.SendLoginDenied(eLoginError.AccountNoAccessAnyGame);
                return false;
            }
             */


            /* Example to deny new connections on saturdays
            if(DateTime.Now.DayOfWeek == DayOfWeek.Saturday)
            {
                client.Out.SendLoginDenied(eLoginError.GameCurrentlyClosed);
                return false;
            }
             */

            /* Example to deny new connections between 10am and 12am
            if(DateTime.Now.Hour >= 10 && DateTime.Now.Hour <= 12)
            {
                client.Out.SendLoginDenied(eLoginError.GameCurrentlyClosed);
                return false;
            }
             */

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(username);

            bool bypassQueue = account != null && (account.PrivLevel > 1);
            if (Properties.MAX_PLAYERS >= 0)
            {
                if (!LauncherQueueService.Instance.CanAttemptLogin(username, bypassQueue))
                {
                    client.Out.SendLoginDenied(eLoginError.TooManyPlayersLoggedIn);

                    if (log.IsDebugEnabled)
                        log.Debug("IsAllowedToConnect deny access due to queue/capacity gate.");

                    return false;
                }
            }

            if (Properties.STAFF_LOGIN)
            {
                if ((account == null || account.PrivLevel == 1))
                {
                    if (account == null || account.DiscordID != "BlackthornSimulator")
                    {
                        // GMs are still allowed to enter server
                        // Normal Players will not be allowed to Log in
                        client.Out.SendLoginDenied(eLoginError.GameCurrentlyClosed);

                        if (log.IsDebugEnabled)
                            log.Debug("IsAllowedToConnect deny access; staff only login");

                        return false;
                    }
                }
            }

            if (Properties.TESTER_LOGIN)
            {
                if (account == null || !account.IsTester && account.PrivLevel == 1)
                {
                    // Admins and Testers are still allowed to enter server
                    // Normal Players will not be allowed to Log in
                    client.Out.SendLoginDenied(eLoginError.GameCurrentlyClosed);

                    if (log.IsDebugEnabled)
                        log.Debug("IsAllowedToConnect deny access; tester and staff only login");

                    return false;
                }
            }

            if (Properties.FORCE_DISCORD_LINK)
            {
                if (account == null || account.PrivLevel == 1 && account.DiscordID is (null or ""))
                {
                    // GMs are still allowed to enter server
                    // Normal Players will not be allowed to Log in unless they have linked their Discord
                    client.Out.SendLoginDenied(eLoginError.AccountNoAccessThisGame);

                    if (log.IsDebugEnabled)
                        log.Debug("Denied access, account is not linked to Discord");

                    return false;
                }
            }

            if (!Properties.ALLOW_DUAL_LOGINS)
            {
                if ((account == null || account.PrivLevel == 1) && client.Socket?.RemoteEndPoint != null)
                {
                    GameClient otherClient = ClientService.Instance.GetClientWithSameIp(client);
                    
                    if (otherClient != null)
                    {
                        client.Out.SendLoginDenied(eLoginError.ServiceNotAvailable);

                        if (log.IsDebugEnabled)
                            log.Debug("IsAllowedToConnect deny access; dual login not allowed");

                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Called when player enters the game for first time
        /// </summary>
        /// <param name="e">event</param>
        /// <param name="sender">GamePlayer object that has entered the game</param>
        /// <param name="args"></param>
        public virtual void OnGameEntered(DOLEvent e, object sender, EventArgs args)
        {
            GamePlayer player = (GamePlayer)sender;
            StartImmunityTimer(player, ServerProperties.Properties.TIMER_GAME_ENTERED * 1000);
            AccountFriendService.NotifyPendingRequests(player);
            AccountFriendService.TrackGameEntered(player);
        }

        /// <summary>
        /// Called when player has changed the region
        /// </summary>
        /// <param name="e">event</param>
        /// <param name="sender">GamePlayer object that has changed the region</param>
        /// <param name="args"></param>
        public virtual void OnRegionChanged(DOLEvent e, object sender, EventArgs args)
        {
            StartImmunityTimer((GamePlayer)sender, ServerProperties.Properties.TIMER_REGION_CHANGED * 1000);
        }

        /// <summary>
        /// Called after player has released
        /// </summary>
        /// <param name="e">event</param>
        /// <param name="sender">GamePlayer that has released</param>
        /// <param name="args"></param>
        public virtual void OnReleased(DOLEvent e, object sender, EventArgs args)
        {
            GamePlayer player = (GamePlayer)sender;
            StartImmunityTimer(player, ServerProperties.Properties.TIMER_KILLED_BY_MOB * 1000);//When Killed by a Mob
        }

        /// <summary>
        /// Should be called whenever a player teleports to a new location
        /// </summary>
        /// <param name="player"></param>
        /// <param name="source"></param>
        /// <param name="destination"></param>
        public virtual void OnPlayerTeleport(GamePlayer player, GameLocation source, DbTeleport destination)
        {
            // override this in order to do something, like set immunity, when a player teleports
        }

        /// <summary>
        /// Starts the immunity timer for a player
        /// </summary>
        /// <param name="player">player that gets immunity</param>
        /// <param name="duration">amount of milliseconds when immunity ends</param>
        public virtual void StartImmunityTimer(GamePlayer player, int duration)
        {
            if (duration > 0)
            {
                player.StartInvulnerabilityTimer(duration, m_invExpiredCallback);
            }
        }

        /// <summary>
        /// Holds the delegate called when PvP invulnerability is expired
        /// </summary>
        protected GamePlayer.InvulnerabilityExpiredCallback m_invExpiredCallback;

        /// <summary>
        /// Removes immunity from the players
        /// </summary>
        /// <player></player>
        public virtual void ImmunityExpiredCallback(GamePlayer player)
        {
            if (player.ObjectState != GameObject.eObjectState.Active) return;
            if (player.Client.IsPlaying == false) return;

            player.Out.SendMessage("Your temporary invulnerability timer has expired.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return;
        }


        public abstract bool IsSameRealm(GameLiving source, GameLiving target, bool quiet);
        public abstract bool IsAllowedCharsInAllRealms(GameClient client);
        public abstract bool IsAllowedToGroup(GamePlayer source, GamePlayer target, bool quiet);
        public abstract bool IsAllowedToJoinGuild(GamePlayer source, Guild guild);
        public abstract bool IsAllowedToTrade(GameLiving source, GameLiving target, bool quiet);
        public abstract bool IsAllowedToUnderstand(GameLiving source, GamePlayer target);
        public abstract string RulesDescription();

        public virtual bool IsAllowedToMoveToBind(GamePlayer player)
        {
            return true;
        }

        public virtual bool CountsTowardsSlashLevel(DbCoreCharacter player)
        {
            return true;
        }

        /// <summary>
        /// Is attacker allowed to attack defender.
        /// </summary>
        /// <param name="attacker">living that makes attack</param>
        /// <param name="defender">attacker's target</param>
        /// <param name="quiet">should messages be sent</param>
        /// <returns>true if attack is allowed</returns>
        public virtual bool IsAllowedToAttack(GameLiving attacker, GameLiving defender, bool quiet)
        {
            if (attacker == null || defender == null)
                return false;

            //dead things can't attack
            if (!defender.IsAlive || !attacker.IsAlive)
                return false;

            GamePlayer playerAttacker = attacker as GamePlayer;
            GamePlayer playerDefender = defender as GamePlayer;

            if (defender is EchoCampNPC || attacker is EchoCampNPC)
            {
                return false;
            }

            //if (defender is GameNPC ff && ff.EchoCamp != null)
            //{
            //    var conDifference = ConLevels.GetConColor(attacker.GetCharacterConLevel(defender));
            //    if (conDifference <= ConColor.GREY)
            //    {
            //        if (playerAttacker != null)
            //        {
            //            playerAttacker.Out.SendMessage($"This monster echoes your powerful attack", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //        }
            //        return false;
            //    }
            //
            //}

            // if Pet, let's define the controller once
            if (defender is GameNPC)
                if ((defender as GameNPC).Brain is IControlledBrain)
                    playerDefender = ((defender as GameNPC).Brain as IControlledBrain).GetPlayerOwner();

            if (attacker is GameNPC)
                if ((attacker as GameNPC).Brain is IControlledBrain)
                    playerAttacker = ((attacker as GameNPC).Brain as IControlledBrain).GetPlayerOwner();

            if (defender is GameNPC defenderNpc && defenderNpc.IsImmuneWalkingBack)
            {
                if (quiet == false)
                    MessageToLiving(attacker, $"{defender.Name} is immune while walking back!");

                foreach (GamePlayer player in defenderNpc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendSpellEffectAnimation(defenderNpc, defenderNpc, 11306, 0, false, 1);

                return false;
            }

            if (playerDefender != null && (playerDefender.Client.ClientState == GameClient.eClientState.WorldEnter || playerDefender.IsInvulnerableToAttack))
            {
                if (!quiet)
                    MessageToLiving(attacker, defender.Name + " is entering the game and is temporarily immune to PvP attacks!");
                return false;
            }

            if (playerAttacker != null && playerDefender != null)
            {
                // Attacker immunity
                if (playerAttacker.IsInvulnerableToAttack)
                {
                    if (quiet == false) MessageToLiving(attacker, "You can't attack players until your PvP invulnerability timer wears off!");
                    return false;
                }

                // Defender immunity
                if (playerDefender.IsInvulnerableToAttack)
                {
                    if (quiet == false) MessageToLiving(attacker, defender.Name + " is temporarily immune to PvP attacks!");
                    return false;
                }
            }

            // PEACE NPCs can't be attacked/attack
            if (attacker is GameNPC)
                if ((((GameNPC)attacker).Flags & GameNPC.eFlags.PEACE) != 0)
                    return false;
            if (defender is GameNPC)
                if ((((GameNPC)defender).Flags & GameNPC.eFlags.PEACE) != 0)
                    return false;
            // Players can't attack mobs while they have immunity
            if (playerAttacker != null && defender != null)
            {
                if ((defender is GameNPC) && (playerAttacker.IsInvulnerableToAttack))
                {
                    if (quiet == false) MessageToLiving(attacker, "You can't attack until your PvP invulnerability timer wears off!");
                    return false;
                }
            }

            if (attacker is BattleGuardianNPC)
            {
                if (defender is GamePlayer)
                    return false; //cant attack players

                if (defender is GameNPC)
                    return true; //can attack gamenpcs
            }
            if (defender is BattleGuardianNPC)
            {
                if (attacker is GamePlayer)
                    return false; //cant attack players

                if (attacker is GameNPC)
                    return true; //can attack gamenpcs
            }
            if (attacker is BattleGuardianNPC && defender is GameNPC)
            {
                return true;
            }


            // GMs can't be attacked
            if (playerDefender != null && playerDefender.Client.Account.PrivLevel > 1)
                return false;

            //flame - Commenting out Safe Area check as it was causing lots of lock contention in the GetAreasOfSpot() code. We currently dont have safe-areas so this doesnt affect anything

            // // Safe area support for defender
            // if (defender.CurrentAreas is not null)
            // {
            // 	var defenderAreas = defender.CurrentAreas.ToList();
            // 	foreach (AbstractArea area in defenderAreas)
            // 	{
            // 		if (area is null) continue;

            // 		if (!area.IsSafeArea)
            // 			continue;

            // 		if (defender is not GamePlayer) continue;
            // 		if (quiet == false) MessageToLiving(attacker, "You can't attack someone in a safe area!");
            // 		return false;
            // 	}
            // }		

            // //safe area support for attacker
            // var attackerAreas = attacker.CurrentAreas.ToList();
            // foreach (AbstractArea area in attackerAreas)
            // {
            // 	if ((area.IsSafeArea) && (defender is GamePlayer) && (attacker is GamePlayer))
            // 	{
            // 		if (quiet == false) MessageToLiving(attacker, "You can't attack someone in a safe area!");
            // 		return false;
            // 	}

            // 	if ((area.IsSafeArea) && (attacker is GamePlayer))
            // 	{
            // 		if (quiet == false) MessageToLiving(attacker, "You can't attack someone in a safe area!");
            // 		return false;
            // 	}
            // }

            if (attacker is GameNPC npcAttacker && defender is GameNPC npcDefender)
            {
                // Mobs can't attack keep guards or training dummies.
                if (npcAttacker.Realm is eRealm.None && npcDefender is GameKeepGuard or GameTrainingDummy)
                    return false;

                // Town guards however can attack mobs, but not training dummies.
                if (npcDefender.Realm is eRealm.None && npcAttacker is GameGuard && npcDefender is not GameTrainingDummy)
                    return true;


                //blackthorn
                if (npcAttacker.Realm is eRealm.None && npcDefender.Realm is not eRealm.None)
                    return true;

                if (npcDefender.Realm is eRealm.None && npcAttacker.Realm is not eRealm.None)
                    return true;

                // Anything can attack pets.
                if (npcDefender is GameSummonedPet || npcDefender.Brain is ControlledMobBrain)
                    return true;

                // Pets can attack everything.
                if (npcAttacker is GameSummonedPet || npcAttacker.Brain is ControlledMobBrain)
                    return true;

                // Mobs can attack mobs only if they both have a faction or if any is confused.
                if ((npcDefender.Faction == null || npcAttacker.Faction == null) && !npcDefender.IsConfused && !npcAttacker.IsConfused)
                    return false;
            }

            // Checking for shadowed necromancer, can't be attacked.
            if (defender.ControlledBrain?.Body is NecromancerPet)
            {
                if (!quiet)
                    MessageToLiving(attacker, "You can't attack a shadowed necromancer!");
                return false;
            }

            return true;
        }

        public virtual bool IsAllowedToSpeak(GamePlayer source, string communicationType)
        {
            if (source.IsAlive == false)
            {
                MessageToLiving(source, "Hmmmm...you can't " + communicationType + " while dead!");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Is player allowed to bind
        /// </summary>
        /// <param name="player"></param>
        /// <param name="point"></param>
        /// <returns></returns>
        public virtual bool IsAllowedToBind(GamePlayer player, DbBindPoint point)
        {
            return true;
        }

        /// <summary>
        /// Is player allowed to make the item
        /// </summary>
        /// <param name="player"></param>
        /// <param name="item"></param>
        /// <returns></returns>
        public virtual bool IsAllowedToCraft(GamePlayer player, DbItemTemplate item)
        {
            return true;
        }

        /// <summary>
        /// Is player allowed to claim in this region
        /// </summary>
        /// <param name="player"></param>
        /// <param name="region"></param>
        /// <returns></returns>
        public virtual bool IsAllowedToClaim(GamePlayer player, Region region)
        {
            if (region.IsInstance)
            {
                return false;
            }

            return true;
        }

        public virtual bool IsAllowedToZone(GamePlayer player, Region region)
        {
            return true;
        }

        /// <summary>
        /// is player allowed to ride his personal mount ?
        /// </summary>
        /// <param name="player"></param>
        /// <returns>string representing why player is not allowed to mount, else empty string</returns>
        public virtual string ReasonForDisallowMounting(GamePlayer player)
        {
            // pre conditions
            if (!player.IsAlive) return "GamePlayer.UseSlot.CantMountWhileDead";
            if (player.Steed != null) return "GamePlayer.UseSlot.MustDismountBefore";

            // gm/admin overrides the other checks
            if (player.Client.Account.PrivLevel != (uint)ePrivLevel.Player) return string.Empty;

            // player restrictions
            if (player.IsMoving) return "GamePlayer.UseSlot.CantMountMoving";
            if (player.InCombat) return "GamePlayer.UseSlot.CantMountCombat";
            if (player.IsSitting) return "GamePlayer.UseSlot.CantCallMountSeated";
            if (player.IsStealthed) return "GamePlayer.UseSlot.CantMountStealthed";

            // You are carrying a relic ? You can't use a mount !
            if (GameRelic.IsPlayerCarryingRelic(player))
                return "GamePlayer.UseSlot.CantMountRelicCarrier";

            // zones checks:
            // white list: always allows
            string currentRegion = player.CurrentRegion.ID.ToString();
            if (ServerProperties.Properties.ALLOW_PERSONNAL_MOUNT_IN_REGIONS.Contains(currentRegion))
            {
                var regions = ServerProperties.Properties.ALLOW_PERSONNAL_MOUNT_IN_REGIONS.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var region in regions)
                    if (region == currentRegion)
                        return string.Empty;
            }

            // restrictions: dungeons, instances, capitals, rvr horses
            if (player.CurrentRegion.IsDungeon ||
                player.CurrentRegion.IsInstance ||
                player.CurrentRegion.IsCapitalCity)
                return "GamePlayer.UseSlot.CantMountHere";
            // perhaps need to be tweaked for PvPServerRules
            if (player.CurrentRegion.IsRvR && !player.ActiveHorse.IsSummonRvR)
                return "GamePlayer.UseSlot.CantSummonRvR";

            // sounds good !
            return string.Empty;

        }

        public virtual bool CanTakeFallDamage(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel > 1)
                return false;

            if (player.IsInvulnerableToAttack)
                return false;

            if (player.CurrentRegion.IsHousing)
                return false; // Workaround: falling from houses should not produce damage

            return true;
        }

        public virtual long GetExperienceForLiving(int level)
        {
            level = (level < 0) ? 0 : level;

            // use exp table
            if (level < GameLiving.XPForLiving.Length)
                return GameLiving.XPForLiving[level];

            // use formula if level is not in exp table
            // long can hold values up to level 238
            if (level > 238)
                level = 238;

            double k1, k1_inc, k1_lvl;

            // noret: using these rules i was able to reproduce table from
            // http://www.daocweave.com/daoc/general/experience_table.htm
            if (level >= 35)
            {
                k1_lvl = 35;
                k1_inc = 0.2;
                k1 = 20;
            }
            else if (level >= 20)
            {
                k1_lvl = 20;
                k1_inc = 0.3334;
                k1 = 15;
            }
            else if (level >= 10)
            {
                k1_lvl = 10;
                k1_inc = 0.5;
                k1 = 10;
            }
            else
            {
                k1_lvl = 0;
                k1_inc = 1;
                k1 = 0;
            }

            long exp = (long)(Math.Pow(2, k1 + (level - k1_lvl) * k1_inc) * 5);
            if (exp < 0)
            {
                exp = 0;
            }

            return exp;
        }

        // Can a character use this item?
        public virtual bool CheckAbilityToUseItem(GameLiving living, DbItemTemplate item)
        {
            if (living == null || item == null)
                return false;

            GamePlayer player = living as GamePlayer;

            // GMs can equip everything
            if (player != null && player.Client.Account.PrivLevel > (uint)ePrivLevel.Player)
                return true;
            
            if ((eObjectType)item.Object_Type != eObjectType.Thrown && (eObjectType)item.Object_Type != eObjectType.Arrow)
            {
                bool isPattern = !string.IsNullOrEmpty(item.ClassType) && item.ClassType.Contains("Pattern");
                if ((item.SPD_ABS <= 20 || item.SPD_ABS >= 62) && item.Object_Type >= (int)eObjectType._FirstWeapon && item.Object_Type <= (int)eObjectType._LastWeapon)
                {
                    if (isPattern == false)
                    {
                       // WebhookMessage.LogDebug($"{living.Name} trying to equip broken item {item.Name}");
                        if (player != null)
                        {
                            player.Out.SendMessage($"${item.Name} is broken and not equipable!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        }

                        return false;
                    }
                }
            }

            // allow usage of all house items
            if ((item.Object_Type == 0 || item.Object_Type >= (int)eObjectType._FirstHouse) && item.Object_Type <= (int)eObjectType._LastHouse)
                return true;

            // on some servers we may wish for dropped items to be used by all realms regardless of what is set in the db
            if (!ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
            {
                if (item.Realm != 0 && item.Realm != (int)living.Realm)
                    return false;
            }

            // classes restriction.
            if (player != null && !string.IsNullOrEmpty(item.AllowedClasses))
            {
                if (!Util.SplitCSV(item.AllowedClasses, true).Contains(player.CharacterClass.ID.ToString()))
                    return false;
            }

            if (item.PackageID.Equals("BTPatterns")) return true;

            //armor
            if (item.Object_Type >= (int)eObjectType._FirstArmor && item.Object_Type <= (int)eObjectType._LastArmor)
            {
                int armorAbility = -1;

                if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS && item.Item_Type != (int)eEquipmentItems.HEAD)
                { 
                    switch (player.Realm) // Choose based on player rather than item region
                    {
                        case eRealm.Albion: armorAbility = living.GetAbilityLevel(Abilities.AlbArmor); break;
                        case eRealm.Hibernia: armorAbility = living.GetAbilityLevel(Abilities.HibArmor); break;
                        case eRealm.Midgard: armorAbility =  living.GetAbilityLevel(Abilities.MidArmor); break;
                        default: break;
                    }
                }
                else
                {
                    switch ((eRealm)item.Realm)
                    {
                        case eRealm.Albion: armorAbility = living.GetAbilityLevel(Abilities.AlbArmor); break;
                        case eRealm.Hibernia: armorAbility = living.GetAbilityLevel(Abilities.HibArmor); break;
                        case eRealm.Midgard: armorAbility = living.GetAbilityLevel(Abilities.MidArmor); break;
                        default: // use old system
                            armorAbility = Math.Max(armorAbility, living.GetAbilityLevel(Abilities.AlbArmor));
                            armorAbility = Math.Max(armorAbility, living.GetAbilityLevel(Abilities.HibArmor));
                            armorAbility = Math.Max(armorAbility, living.GetAbilityLevel(Abilities.MidArmor));
                            break;
                    }
                }
                switch ((eObjectType)item.Object_Type)
                {
                    case eObjectType.GenericArmor: return armorAbility >= ArmorLevel.GenericArmor;
                    case eObjectType.Cloth: return armorAbility >= ArmorLevel.Cloth;
                    case eObjectType.Leather: return armorAbility >= ArmorLevel.Leather;
                    case eObjectType.Reinforced:
                    case eObjectType.Studded: return armorAbility >= ArmorLevel.Studded;
                    case eObjectType.Scale:
                    case eObjectType.Chain: return armorAbility >= ArmorLevel.Chain;
                    case eObjectType.Plate: return armorAbility >= ArmorLevel.Plate;
                    default: return false;
                }
            }

            // non-armors
            string abilityCheck = null;
            string[] otherCheck = new string[0];

            //http://dol.kitchenhost.de/files/dol/Info/itemtable.txt
            switch ((eObjectType)item.Object_Type)
            {
                case eObjectType.GenericItem: return true;
                case eObjectType.GenericArmor: return true;
                case eObjectType.GenericWeapon: return true;
                case eObjectType.Staff: abilityCheck = Abilities.Weapon_Staves; break;
                case eObjectType.Fired: abilityCheck = Abilities.Weapon_Shortbows; break;
                case eObjectType.FistWraps: abilityCheck = Abilities.Weapon_FistWraps; break;
                case eObjectType.MaulerStaff: abilityCheck = Abilities.Weapon_MaulerStaff; break;

                //alb
                case eObjectType.CrushingWeapon:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Crushing; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_Blunt; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Hammers; break;
                            default: break;
                        } 
                    else abilityCheck = Abilities.Weapon_Crushing;
                    break;
                case eObjectType.SlashingWeapon:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Slashing; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_Blades; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Swords; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Slashing;
                    break;
                case eObjectType.ThrustWeapon:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS && living.Realm == eRealm.Hibernia)
                        abilityCheck = Abilities.Weapon_Piercing;
                    else
                        abilityCheck = Abilities.Weapon_Thrusting;
                    break;
                case eObjectType.TwoHandedWeapon:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS && living.Realm == eRealm.Hibernia)
                        abilityCheck = Abilities.Weapon_LargeWeapons;
                    else abilityCheck = Abilities.Weapon_TwoHanded;
                    break;
                case eObjectType.PolearmWeapon:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Polearms; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_CelticSpear; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Spears; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Polearms;
                    break;
                case eObjectType.Longbow:
                    otherCheck = new string[] { Abilities.Weapon_Longbows, Abilities.Weapon_Archery };
                    break;
                case eObjectType.Crossbow: abilityCheck = Abilities.Weapon_Crossbow; break;
                case eObjectType.Flexible: abilityCheck = Abilities.Weapon_Flexible; break;
                //TODO: case 5: abilityCheck = Abilities.Weapon_Thrown;break;

                //mid
                case eObjectType.Sword:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Slashing; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_Blades; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Swords; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Swords; 
                    break;
                case eObjectType.Hammer:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Crushing; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Hammers; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_Blunt; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Hammers; 
                    break;
                case eObjectType.LeftAxe:
                case eObjectType.Axe:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Slashing; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_Blades; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Axes; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Axes; 
                    break;
                case eObjectType.Spear:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Polearms; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_CelticSpear; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Spears; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Spears; 
                    break;
                case eObjectType.CompositeBow:
                    otherCheck = new string[] { Abilities.Weapon_CompositeBows, Abilities.Weapon_Archery };
                    break;
                case eObjectType.Thrown: abilityCheck = Abilities.Weapon_Thrown; break;
                case eObjectType.HandToHand: abilityCheck = Abilities.Weapon_HandToHand; break;

                //hib
                case eObjectType.RecurveBow:
                    otherCheck = new string[] { Abilities.Weapon_RecurveBows, Abilities.Weapon_Archery };
                    break;
                case eObjectType.Blades:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Slashing; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_Blades; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Swords; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Blades; 
                    break;
                case eObjectType.Blunt:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Crushing; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_Blunt; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Hammers; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_Blunt;
                    break;
                case eObjectType.Piercing:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS && living.Realm == eRealm.Albion)
                        abilityCheck = Abilities.Weapon_Thrusting;
                    else abilityCheck = Abilities.Weapon_Piercing;
                    break;
                case eObjectType.LargeWeapons:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS && living.Realm == eRealm.Albion)
                        abilityCheck = Abilities.Weapon_TwoHanded;
                    else abilityCheck = Abilities.Weapon_LargeWeapons; break;
                case eObjectType.CelticSpear:
                    if (ServerProperties.Properties.ALLOW_CROSS_REALM_ITEMS)
                        switch (living.Realm)
                        {
                            case eRealm.Albion: abilityCheck = Abilities.Weapon_Polearms; break;
                            case eRealm.Hibernia: abilityCheck = Abilities.Weapon_CelticSpear; break;
                            case eRealm.Midgard: abilityCheck = Abilities.Weapon_Spears; break;
                            default: break;
                        }
                    else abilityCheck = Abilities.Weapon_CelticSpear;
                    break;
                case eObjectType.Scythe: abilityCheck = Abilities.Weapon_Scythe; break;

                //misc
                case eObjectType.Magical: return true;
                case eObjectType.Shield: return living.GetAbilityLevel(Abilities.Shield) >= item.Type_Damage;
                case eObjectType.Bolt: abilityCheck = Abilities.Weapon_Crossbow; break;
                case eObjectType.Arrow: otherCheck = new string[] { Abilities.Weapon_CompositeBows, Abilities.Weapon_Longbows, Abilities.Weapon_RecurveBows, Abilities.Weapon_Shortbows }; break;
                case eObjectType.Poison: return living.GetModifiedSpecLevel(Specs.Envenom) > 0;
                case eObjectType.Instrument: return living.HasAbility(Abilities.Weapon_Instruments);
                //TODO: different shield sizes
            }

            if (abilityCheck != null && living.HasAbility(abilityCheck))
                return true;

            foreach (string str in otherCheck)
                if (living.HasAbility(str))
                    return true;

            return false;
        }

        /// <summary>
        /// Get object specialization level based on server type
        /// </summary>
        /// <param name="player">player whom specializations are checked</param>
        /// <param name="objectType">object type</param>
        /// <returns>specialization in object or 0</returns>
        public virtual int GetObjectSpecLevel(GamePlayer player, eObjectType objectType)
        {
            int res = 0;

            foreach (eObjectType obj in GetCompatibleObjectTypes(objectType))
            {
                int spec = player.GetModifiedSpecLevel(SkillBase.ObjectTypeToSpec(obj));
                if (res < spec)
                    res = spec;
            }
            return res;
        }

        /// <summary>
        /// Get object specialization level based on server type
        /// </summary>
        /// <param name="player">player whom specializations are checked</param>
        /// <param name="objectType">object type</param>
        /// <returns>specialization in object or 0</returns>
        public virtual int GetObjectBaseSpecLevel(GamePlayer player, eObjectType objectType)
        {
            int res = 0;

            foreach (eObjectType obj in GetCompatibleObjectTypes(objectType))
            {
                int spec = player.GetBaseSpecLevel(SkillBase.ObjectTypeToSpec(obj));
                if (res < spec)
                    res = spec;
            }
            return res;
        }

        /// <summary>
        /// Checks whether one object type is equal to another
        /// based on server type
        /// </summary>
        /// <param name="type1"></param>
        /// <param name="type2"></param>
        /// <returns>true if equals</returns>
        public virtual bool IsObjectTypesEqual(eObjectType type1, eObjectType type2)
        {
            foreach (eObjectType obj in GetCompatibleObjectTypes(type1))
            {
                if (obj == type2)
                    return true;
            }
            return false;
        }

        #region GetCompatibleObjectTypes

        /// <summary>
        /// Holds arrays of compatible object types
        /// </summary>
        protected Hashtable m_compatibleObjectTypes = null;

        /// <summary>
        /// Translates object type to compatible object types based on server type
        /// </summary>
        /// <param name="objectType">The object type</param>
        /// <returns>An array of compatible object types</returns>
        protected virtual eObjectType[] GetCompatibleObjectTypes(eObjectType objectType)
        {
            if (m_compatibleObjectTypes == null)
            {
                m_compatibleObjectTypes = new Hashtable();
                m_compatibleObjectTypes[(int)eObjectType.Staff] = new eObjectType[] { eObjectType.Staff };
                m_compatibleObjectTypes[(int)eObjectType.Fired] = new eObjectType[] { eObjectType.Fired };

                m_compatibleObjectTypes[(int)eObjectType.FistWraps] = new eObjectType[] { eObjectType.FistWraps };
                m_compatibleObjectTypes[(int)eObjectType.MaulerStaff] = new eObjectType[] { eObjectType.MaulerStaff };

                //alb
                m_compatibleObjectTypes[(int)eObjectType.CrushingWeapon] = new eObjectType[] { eObjectType.CrushingWeapon, eObjectType.Blunt, eObjectType.Hammer };
                m_compatibleObjectTypes[(int)eObjectType.SlashingWeapon] = new eObjectType[] { eObjectType.SlashingWeapon, eObjectType.Blades, eObjectType.Sword, eObjectType.Axe };
                m_compatibleObjectTypes[(int)eObjectType.ThrustWeapon] = new eObjectType[] { eObjectType.ThrustWeapon, eObjectType.Piercing };
                m_compatibleObjectTypes[(int)eObjectType.TwoHandedWeapon] = new eObjectType[] { eObjectType.TwoHandedWeapon, eObjectType.LargeWeapons };
                m_compatibleObjectTypes[(int)eObjectType.PolearmWeapon] = new eObjectType[] { eObjectType.PolearmWeapon, eObjectType.CelticSpear, eObjectType.Spear };
                m_compatibleObjectTypes[(int)eObjectType.Flexible] = new eObjectType[] { eObjectType.Flexible };
                m_compatibleObjectTypes[(int)eObjectType.Longbow] = new eObjectType[] { eObjectType.Longbow };
                m_compatibleObjectTypes[(int)eObjectType.Crossbow] = new eObjectType[] { eObjectType.Crossbow };
                //TODO: case 5: abilityCheck = Abilities.Weapon_Thrown; break;

                //mid
                m_compatibleObjectTypes[(int)eObjectType.Hammer] = new eObjectType[] { eObjectType.Hammer, eObjectType.CrushingWeapon, eObjectType.Blunt };
                m_compatibleObjectTypes[(int)eObjectType.Sword] = new eObjectType[] { eObjectType.Sword, eObjectType.SlashingWeapon, eObjectType.Blades };
                m_compatibleObjectTypes[(int)eObjectType.LeftAxe] = new eObjectType[] { eObjectType.LeftAxe };
                m_compatibleObjectTypes[(int)eObjectType.Axe] = new eObjectType[] { eObjectType.Axe, eObjectType.SlashingWeapon, eObjectType.Blades };
                m_compatibleObjectTypes[(int)eObjectType.HandToHand] = new eObjectType[] { eObjectType.HandToHand };
                m_compatibleObjectTypes[(int)eObjectType.Spear] = new eObjectType[] { eObjectType.Spear, eObjectType.CelticSpear, eObjectType.PolearmWeapon };
                m_compatibleObjectTypes[(int)eObjectType.CompositeBow] = new eObjectType[] { eObjectType.CompositeBow };
                m_compatibleObjectTypes[(int)eObjectType.Thrown] = new eObjectType[] { eObjectType.Thrown };

                //hib
                m_compatibleObjectTypes[(int)eObjectType.Blunt] = new eObjectType[] { eObjectType.Blunt, eObjectType.CrushingWeapon, eObjectType.Hammer };
                m_compatibleObjectTypes[(int)eObjectType.Blades] = new eObjectType[] { eObjectType.Blades, eObjectType.SlashingWeapon, eObjectType.Sword, eObjectType.Axe };
                m_compatibleObjectTypes[(int)eObjectType.Piercing] = new eObjectType[] { eObjectType.Piercing, eObjectType.ThrustWeapon };
                m_compatibleObjectTypes[(int)eObjectType.LargeWeapons] = new eObjectType[] { eObjectType.LargeWeapons, eObjectType.TwoHandedWeapon };
                m_compatibleObjectTypes[(int)eObjectType.CelticSpear] = new eObjectType[] { eObjectType.CelticSpear, eObjectType.Spear, eObjectType.PolearmWeapon };
                m_compatibleObjectTypes[(int)eObjectType.Scythe] = new eObjectType[] { eObjectType.Scythe };
                m_compatibleObjectTypes[(int)eObjectType.RecurveBow] = new eObjectType[] { eObjectType.RecurveBow };

                m_compatibleObjectTypes[(int)eObjectType.Shield] = new eObjectType[] { eObjectType.Shield };
                m_compatibleObjectTypes[(int)eObjectType.Poison] = new eObjectType[] { eObjectType.Poison };
                //TODO: case 45: abilityCheck = Abilities.instruments; break;
            }

            eObjectType[] res = (eObjectType[])m_compatibleObjectTypes[(int)objectType];
            if (res == null)
                return new eObjectType[0];
            return res;
        }

        #endregion

        private class GameStaticItemOwnerDamageComparer : IComparer<ItemOwnerTotalDamagePair>
        {
            public int Compare(ItemOwnerTotalDamagePair x, ItemOwnerTotalDamagePair y)
            {
                return x.Damage > y.Damage ? -1 : 1;
            }
        }

        private static GameStaticItemOwnerDamageComparer _gameStaticItemOwnerDamageComparer = new();

        public virtual void OnNpcKilled(GameNPC killedNpc, GameObject killer, PerformanceMeasurer measure = null)
        {
            GameNPC.RewardEligibility rewardEligibility = killedNpc.RewardStatus;

            if (rewardEligibility is not GameNPC.RewardEligibility.Eligible)
            {
                SendNotWorthRewardMessage(killedNpc, rewardEligibility);
                return;
            }

            ECS.Debug.Diagnostics.RecordMonsterKilled();

            ProcessBtQuestCredit(killedNpc);

            measure?.Start("ProcessXpGainers");
            if (!ProcessXpGainers(killedNpc,
                out double totalDamage,
                out Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingPlayer,
                out Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingGroup,
                out Dictionary<BattleGroup, EntityCountTotalDamagePair> battlegroupCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingBattlegroup))
            {
                SendNotWorthRewardMessage(killedNpc, GameNPC.RewardEligibility.DeniedInvalid);
                return;
            }
            measure?.End("ProcessXpGainers");

            if (playerCountAndDamage.Count == 0)
                return;

            TrackDownlevelRepeatKillPenalty(killedNpc, playerCountAndDamage, groupCountAndDamage);

            string killCredit = null;

            if (killedNpc.CanAwardKillCredit)
                killCredit = $"{Regex.Replace(killedNpc.Name, @"\s+", string.Empty)}-Credit";

            // Award experience, faction change, and kill credit to every player involved.
            // Let `AwardExperience` fetch players that are in a group or a BG but didn't attack the target, and decide how experience should be shared.
            measure?.Start($"playerCountAndDamage_{playerCountAndDamage.Count}");
            foreach (var pair in playerCountAndDamage)
            {
                measure?.Start("playerCountAndDamage_inner1");
                GamePlayer player = pair.Key;

                lock (player.AwardLock)
                {
                    AwardPlayerOnNpcKill(player, totalDamage, killedNpc, playerCountAndDamage, groupCountAndDamage, battlegroupCountAndDamage);
                }

                measure?.End("playerCountAndDamage_inner1");
                measure?.Start("playerCountAndDamage_inner2");
                killedNpc.Faction?.OnMemberKilled(player);

                if (!string.IsNullOrEmpty(killCredit))
                    player.Achieve(killCredit);

                // Set the temp property for the dig command feature
                string lootListId = killedNpc.LootListID;
                if (!string.IsNullOrEmpty(lootListId))
                {
                    player.TempProperties.SetProperty("last_mob_kill", lootListId);
                    player.TempProperties.SetProperty("last_mob_kill_name", killedNpc.Name);
                    player.TempProperties.SetProperty($"last_mob_kill_location", new Point3D(killedNpc.X, killedNpc.Y, killedNpc.Z));
                }
                measure?.End("playerCountAndDamage_inner2");
            }
            measure?.End($"playerCountAndDamage_{playerCountAndDamage.Count}");
            // Camp bonus drops by 2% per kill.
            if (killedNpc.CampBonus > 0)
                killedNpc.CampBonus -= 0.02;

            measure?.Start("loot");
            if (killedNpc.CanDropLoot)
            {
                // The set contains potential item owners (entities able to pick the item up). They are the battlegroup, group, and player that did the most damage.
                // The set is ordered from the highest damaging entity to the lowest. If two entities did the same amount of damage, the first that's added to the set is prioritized.
                // The item will typically go to the first entity in the set, but if it can't pick it up, the next one will be tried.
                SortedSet<ItemOwnerTotalDamagePair> itemOwners = new(_gameStaticItemOwnerDamageComparer);

                if (mostDamagingBattlegroup != null)
                    itemOwners.Add(mostDamagingBattlegroup);

                if (mostDamagingGroup != null)
                    itemOwners.Add(mostDamagingGroup);

                if (mostDamagingPlayer != null)
                    itemOwners.Add(mostDamagingPlayer);

                measure?.Start("droploot");
                List<DbItemTemplate> uniqueItemsForChests = DropLoot(killedNpc, killer, itemOwners, measure);
                measure?.End("droploot");

                // Spawn exploration chest if eligible (now with unique items)
                SpawnExplorationChest(killedNpc, killer, uniqueItemsForChests, rewardEligibility);
            }
            measure?.End("loot");

            static void ProcessBtQuestCredit(GameNPC killedNpc)
            {
                foreach (var pair in killedNpc.XPGainers)
                {
                    if (pair.Key is not BTPlayer btPlayer ||
                        btPlayer.ObjectState is not GameObject.eObjectState.Active ||
                        !btPlayer.IsWithinRadius(killedNpc, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                    {
                        continue;
                    }

                    if (btPlayer.Group != null && btPlayer.Group.Leader == btPlayer)
                    {
                        btPlayer.OnDoAction(EPlayerAction.GroupLeaderKillMob, new EnemyKilledEventArgs(killedNpc));
                    }

                    GameInventoryItem.ApplyMobKillSalvageWear(btPlayer);
                    btPlayer.OnDoAction(EPlayerAction.KillMob, new EnemyKilledEventArgs(killedNpc));
                    QualityAssessmentService.HandleMobKill(btPlayer, killedNpc);
                }
            }

            static void SendNotWorthRewardMessage(GameNPC killedNpc, GameNPC.RewardEligibility rewardEligibility)
            {
                string message;

                if (rewardEligibility is GameNPC.RewardEligibility.DeniedRecentlyCharmed)
                    message = "This monster has been charmed recently and is worth no experience.";
                else
                    message = "You gain no experience from this kill!";

                foreach (var pair in killedNpc.XPGainers)
                {
                    if (pair.Key is GamePlayer player)
                        player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            static bool ProcessXpGainers(GameNPC killedNpc,
                out double totalDamage,
                out Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingPlayer,
                out Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingGroup,
                out Dictionary<BattleGroup, EntityCountTotalDamagePair> battlegroupCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingBattlegroup)
            {
                totalDamage = 0;

                playerCountAndDamage = new();
                mostDamagingPlayer = new();

                groupCountAndDamage = null;
                mostDamagingGroup = null;

                battlegroupCountAndDamage = null;
                mostDamagingBattlegroup = null;
                bool hasRaceTo50Contributor = false;
                bool hasNonRaceTo50Contributor = false;

                foreach (var pair in killedNpc.XPGainers)
                {
                    totalDamage += pair.Value; // Should be done before excluding players.

                    // If the killed NPC is gray to any of the entities, or if a guard is involved, don't give any XP, drop any loot, change faction relations, etc.
                    // Check for GameGuard class or any NPC with GuardBrain (includes supply camp guards)
                    bool isGuardInvolved = pair.Key is GameGuard ||
                                          (pair.Key is GameNPC npc && npc.Brain is GuardBrain);

                    if (pair.Key.IsObjectGreyCon(killedNpc) || isGuardInvolved)
                        return false;

                    // We only care about players in range.
                    if (pair.Key is not GamePlayer player || player.ObjectState is not GameObject.eObjectState.Active || !player.IsWithinRadius(killedNpc, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                        continue;

                    if (CharacterModeRules.IsRaceTo50(player))
                        hasRaceTo50Contributor = true;
                    else
                        hasNonRaceTo50Contributor = true;

                    ProcessDamage(player, pair.Value, player, mostDamagingPlayer, playerCountAndDamage);

                    Group group = player.Group;

                    if (group != null)
                    {
                        groupCountAndDamage ??= new();
                        mostDamagingGroup ??= new();
                        ProcessDamage(player, pair.Value, group, mostDamagingGroup, groupCountAndDamage);
                    }

                    BattleGroup battlegroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

                    if (battlegroup != null)
                    {
                        battlegroupCountAndDamage ??= new();
                        mostDamagingBattlegroup ??= new();
                        ProcessDamage(player, pair.Value, battlegroup, mostDamagingBattlegroup, battlegroupCountAndDamage);
                    }
                }

                if (hasRaceTo50Contributor && hasNonRaceTo50Contributor)
                    return false;

                return true;

                static void ProcessDamage<T>(GamePlayer player, double damage, T entity, ItemOwnerTotalDamagePair mostDamagingEntity, Dictionary<T, EntityCountTotalDamagePair> entityDamage) where T : class, IGameStaticItemOwner
                {
                    double totalDamage;

                    if (entityDamage.TryGetValue(entity, out EntityCountTotalDamagePair value))
                    {
                        value.Count++;
                        value.Damage += damage;
                        totalDamage = value.Damage;
                        int level = player.LevelToUse;

                        if (value.HighestLevelPlayer.LevelToUse < level)
                            value.HighestLevelPlayer = player;
                    }
                    else
                    {
                        totalDamage = damage;
                        entityDamage[entity] = new(1, totalDamage, player);
                    }

                    if (mostDamagingEntity.Damage == 0 || totalDamage > mostDamagingEntity.Damage)
                    {
                        if (entity != mostDamagingEntity.Owner)
                            mostDamagingEntity.Owner = entity;

                        mostDamagingEntity.Damage = totalDamage;
                    }
                }
            }
        }

        private static void TrackDownlevelRepeatKillPenalty(GameNPC killedNpc,
            Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
            Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage)
        {
            string mobTypeKey = null;

            if (groupCountAndDamage != null)
            {
                foreach (KeyValuePair<Group, EntityCountTotalDamagePair> pair in groupCountAndDamage)
                {
                    Group group = pair.Key;

                    if (group == null || !group.HasActiveDownlevelMember())
                        continue;

                    mobTypeKey ??= DownlevelMobKillTracker.GetMobTypeKey(killedNpc);
                    pair.Value.DownlevelXpPenaltyPercent = group.DownlevelMobKillTracker.RecordKillAndGetPenaltyPercent(mobTypeKey);
                }
            }

            foreach (KeyValuePair<GamePlayer, EntityCountTotalDamagePair> pair in playerCountAndDamage)
            {
                GamePlayer player = pair.Key;

                if (player?.Group != null || !DownlevelMobKillTracker.IsPlayerActivelyDownleveled(player))
                    continue;

                mobTypeKey ??= DownlevelMobKillTracker.GetMobTypeKey(killedNpc);
                pair.Value.DownlevelXpPenaltyPercent = GetOrCreateDownlevelMobKillTracker(player).RecordKillAndGetPenaltyPercent(mobTypeKey);
            }
        }

        private static DownlevelMobKillTracker GetOrCreateDownlevelMobKillTracker(GamePlayer player)
        {
            DownlevelMobKillTracker tracker = player.TempProperties.GetProperty<DownlevelMobKillTracker>(DownlevelMobKillTrackerProperty);

            if (tracker != null)
                return tracker;

            tracker = new DownlevelMobKillTracker();

            if (player.TempProperties.TrySetProperty(DownlevelMobKillTrackerProperty, tracker))
                return tracker;

            return player.TempProperties.GetProperty(DownlevelMobKillTrackerProperty, tracker);
        }

        /// <summary>
        /// Spawns exploration chests for eligible players with unique items
        /// </summary>
        /// <param name="killedNpc">The killed NPC</param>
        /// <param name="killer">The killer (player or pet)</param>
        /// <param name="uniqueItems">List of unique items to distribute through chests</param>
        protected virtual void SpawnExplorationChest(GameNPC killedNpc, GameObject killer, List<DbItemTemplate> uniqueItems, GameNPC.RewardEligibility rewardEligibility)
        {
            // Check if this NPC should spawn an exploration chest
            if (!killedNpc.ShouldSpawnExplorationChest)
                return;

            // Don't spawn chests for NPCs that aren't worth rewards
            if (rewardEligibility is not GameNPC.RewardEligibility.Eligible)
                return;

            // Get all eligible players from XPGainers (same eligibility as loot/XP)
            Dictionary<GamePlayer, ConColor> playerConMap = GetAttackersConColorToMob(killedNpc);

            bool anyPurple = false;
            foreach (var kvp in playerConMap)
            {
                if (kvp.Value >= ConColor.PURPLE)
                {
                    anyPurple = true;
                    break;
                }
            } 
            if (!anyPurple)
                return;

            // Filter to only players who haven't received a chest from this mob today
            List<GamePlayer> eligiblePlayers = playerConMap.Keys
                .Where(p => !ExplorationChest.HasPlayerReceivedRewardToday(p, killedNpc.Name))
                .ToList();

            if (eligiblePlayers.Count == 0)
                return;

            // Determine how many unique chests to create: min(eligible players, unique items)
            int uniqueItemCount = uniqueItems?.Count ?? 0;
            int chestsToCreate = Math.Min(eligiblePlayers.Count, uniqueItemCount);

            // Create chests for winners with their assigned unique item
            HashSet<GamePlayer> uniqueChestRecipients = new();

            if (chestsToCreate > 0)
            {
                // Randomly select winners from eligible players
                List<GamePlayer> winners = eligiblePlayers
                    .OrderBy(x => Util.Random(1000000))
                    .Take(chestsToCreate)
                    .ToList();

                // Shuffle unique items for random distribution
                List<DbItemTemplate> shuffledItems = uniqueItems
                    .OrderBy(x => Util.Random(1000000))
                    .Take(chestsToCreate)
                    .ToList();
                for (int i = 0; i < winners.Count; i++)
                {
                    GamePlayer winner = winners[i];
                    DbItemTemplate uniqueItem = shuffledItems[i];

                    // Create a chest with the predetermined unique item
                    ExplorationChest chest = ExplorationChest.CreateForPlayer(killedNpc, killer, winner, uniqueItem);
                    if (chest != null)
                    {
                        chest.AddToWorld();
                        uniqueChestRecipients.Add(winner);

                        // Notify the player about their personal chest
                        string message = killedNpc.IsNamed
                            ? $"A treasure chest materializes near {killedNpc.Name}'s remains!"
                            : "A treasure chest materializes near the fallen creature!";

                        winner.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }
            }

            // Create consolation prize chests for eligible players who didn't win a unique item
            List<GamePlayer> consolationPlayers = eligiblePlayers.Except(uniqueChestRecipients).ToList();
            HashSet<GamePlayer> consolationChestRecipients = new();

            foreach (GamePlayer player in consolationPlayers)
            {
                // Create a chest with just a consolation prize (no predetermined item)
                ExplorationChest consolationChest = ExplorationChest.CreateForPlayer(killedNpc, killer, player, null);
                if (consolationChest != null)
                {
                    consolationChest.AddToWorld();
                    consolationChestRecipients.Add(player);

                    // Notify the player about their consolation chest
                    string message = killedNpc.IsNamed
                        ? $"A small treasure chest materializes near {killedNpc.Name}'s remains!"
                        : "A small treasure chest materializes near the fallen creature!";

                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            // Log for debugging purposes
            if (uniqueChestRecipients.Count > 0)
            {
                string recipientNames = string.Join(", ", uniqueChestRecipients.Select(p => p.Name));

                // Log discarded items if any
                int discarded = uniqueItems.Count - chestsToCreate;
                if (discarded > 0)
                {
                }
            }

            if (consolationChestRecipients.Count > 0)
            {
            }
        }

        private static void AwardPlayerOnNpcKill(GamePlayer playerToAward,
            double npcTotalDamageReceived,
            GameNPC killedNpc,
            Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
            Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage,
            Dictionary<BattleGroup, EntityCountTotalDamagePair> battlegroupCountAndDamage)
        {
            // Modify rewards (base XP, RP, BP) based on damage percent inflicted by the battlegroup, group, or player.
            EntityCountTotalDamagePair entityCountTotalDamagePair;
            BattleGroup battlegroup = playerToAward.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            long baseXpReward;

            if (playerToAward.Group != null)
            {
                groupCountAndDamage.TryGetValue(playerToAward.Group, out entityCountTotalDamagePair);

                if (entityCountTotalDamagePair == null)
                    return;

                baseXpReward = CalculateNpcExperienceModifiedByGroupOrBattlegroup(entityCountTotalDamagePair);
            }
            else
            {
                playerCountAndDamage.TryGetValue(playerToAward, out entityCountTotalDamagePair);

                if (entityCountTotalDamagePair == null)
                    return;

                baseXpReward = CalculateNpcExperience();
            }

            if (playerToAward.CurrentZone is {IsBG: true})
            {
                // Only award mob participation if this isn't a guard (guards have their own participation system)
                if (!(killedNpc is GameKeepGuard))
                {
                    ThidrankiParticipationService.PlayerKillsMob(playerToAward as BTPlayer); //register participation
                }
            }
            double damagePercent = CalculateDamagePercent();
            bool modifiedByDamage = damagePercent < 1.0;

            RewardRealmPoints();
            RewardBountyPoints();

            long xpCap = CalculateXpCap();
            baseXpReward = Math.Min(baseXpReward, xpCap);

            if (baseXpReward <= 0)
                return;

            // This has to be done after capping xp, otherwise a very low level player could simply tag any high level mob and hit the cap.
            baseXpReward = (long) (baseXpReward * damagePercent);

            int downlevelXpPenaltyPercent = entityCountTotalDamagePair.DownlevelXpPenaltyPercent;
            if (downlevelXpPenaltyPercent > 0)
            {
                baseXpReward = DownlevelMobKillTracker.ApplyPenalty(baseXpReward, downlevelXpPenaltyPercent);

                if (baseXpReward <= 0)
                    return;
            }

            // No clue if this is actually used
            long xpBonus = playerToAward.GetModified(eProperty.XpPoints);
            if (xpBonus != 0)
                baseXpReward += baseXpReward * xpBonus / 100;

            // RVR vs PVE overall XP rate. SHOULD NOT BE USED ANYWHERE ELSE
            if (playerToAward.Level > 4)
            {
                if (playerToAward.CurrentRegion.IsRvR || playerToAward.CurrentZone.IsRvR)
                    baseXpReward = (long)(baseXpReward * Properties.RvR_XP_RATE);
                else
                    baseXpReward = (long)(baseXpReward * Properties.XP_RATE);
            }

            long campBonus = CalculateCampBonus(out var campBonusPercent);
            long groupBonus = CalculateGroupBonus(out var groupBonusPercent);
            long guildBonus = CalculateGuildBonus(out var guildBonusPercent);
            long bafBonus = CalculateBafBonus(out var bafBonusPercent);
            long outpostBonus = CalculateOutpostExperienceBonus(playerToAward, baseXpReward, out var outpostBonusPercent);
            long lfgBufferBonus = CalculateLfgBufferBonus(out var lfgBufferBonusPercent);
            GainedExperienceEventArgs arguments = new(killedNpc, baseXpReward, campBonus, groupBonus, guildBonus, bafBonus, outpostBonus, true, true, eXPSource.NPC, campBonusPercent, groupBonusPercent, guildBonusPercent, bafBonusPercent, outpostBonusPercent, lfgBufferBonus, lfgBufferBonusPercent, downlevelXpPenaltyPercent);
            long totalReward = arguments.ExpTotal;

            ShowXpStatsToPlayer();
            playerToAward.GainExperience(arguments);

            double CalculateDamagePercent()
            {
                double damagePercent = entityCountTotalDamagePair.Damage / npcTotalDamageReceived;

                if (damagePercent > 1.0)
                {
                    if (log.IsErrorEnabled)
                        log.Error($"{nameof(damagePercent)} in {nameof(AwardPlayerOnNpcKill)} was superior to 1 ({entityCountTotalDamagePair.Damage} / {npcTotalDamageReceived})");

                    damagePercent = 1.0;
                }

                return damagePercent;
            }

            void RewardRealmPoints()
            {
                int npcRpValue = killedNpc.RealmPointsValue;
                int realmPoints;

                // Keeps and tower captures reward full RP and BP.
                if (killedNpc is GuardLord)
                    realmPoints = npcRpValue;
                else
                {
                    int rpCap = playerToAward.RealmPointsValue * 2;
                    realmPoints = Math.Min(rpCap, (int) (npcRpValue * damagePercent));
                }

                if (realmPoints > 0)
                    playerToAward.GainRealmPoints(realmPoints);
            }

            int CalculateFrontierMobBPValue(GameNPC killedNpc)
            {
                int bpValue = killedNpc.BountyPointsValue;
                if (bpValue == 0)
                {
                    var playerToUseForCalc = playerToAward;
                    if (playerToAward.Group != null)
                        playerToUseForCalc = playerToAward.Group.GetPlayersInTheGroup().OrderByDescending(p => p.Level).FirstOrDefault(); //get highest level member in group
                    if (playerToUseForCalc == null) 
                        return bpValue;
                    
                    if (playerToUseForCalc.Level < 35)
                        bpValue = 25 + (killedNpc.Level - playerToUseForCalc.Level);
                    else if (playerToUseForCalc.Level is >= 35 and < 50)
                        bpValue = 55 + (killedNpc.Level > playerToUseForCalc.Level ? 2 * (killedNpc.Level - playerToUseForCalc.Level) : (killedNpc.Level - playerToUseForCalc.Level));
                    else
                        bpValue = 40 + (killedNpc.Level - playerToUseForCalc.Level);
                    
                    var conDifference = ConLevels.GetConColor(playerToAward.GetCharacterConLevel(killedNpc));
                    if (conDifference == ConColor.BLUE)
                        bpValue = (int)(bpValue * 0.6);
                    else if (conDifference == ConColor.GREEN)
                        bpValue = (int)(bpValue * 0.8);
                }
                
                return bpValue / 3;
            }

            void RewardBountyPoints()
            {
                int npcBpValue = killedNpc.BountyPointsValue;

                // [BT]
                if (npcBpValue == 0 && (killedNpc.CurrentZone.IsRvR || killedNpc.CurrentZone.ID == 249))
                    npcBpValue = CalculateFrontierMobBPValue(killedNpc);

                int bpCap = playerToAward.BountyPointsValue * 2;
                int bountyPoints;

                // [BT]
                if (killedNpc is GuardLord)
                {
                    npcBpValue *= 25;
                    bpCap *= 25;
                }
                else if (killedNpc is GameKeepGuard)
                    npcBpValue *= 2;
                else if (killedNpc is FrontierNamedMob)
                    npcBpValue = (int) (npcBpValue * 7.5);

                // Keep and Tower captures reward full RP and BP value to each player.
                if (killedNpc is GuardLord)
                    bountyPoints = npcBpValue;
                else
                {
                    bountyPoints = Math.Min(bpCap, (int) (npcBpValue * damagePercent));
                }

                // [BT]
                if (bountyPoints > 0)
                {
                    if(playerToAward.Group != null)
                    {
                        var splitValue = bountyPoints / playerToAward.Group.MemberCount;
                        playerToAward.GainBountyPoints(splitValue);
                    }
                    else
                        playerToAward.GainBountyPoints(bountyPoints);
                }
            }

            long CalculateNpcExperience()
            {
                // [BT] Stuff - IF you're bolstered (real level 10, bolstered to a 35) and kill a blue in Thid, you should be rewarded as if you killed a blue outside of thid
                if (playerToAward != null && UsesBolsteredExperienceScaling(playerToAward) && (playerToAward.Group == null || playerToAward.Group.MemberCount == 1))
                {
                    int conLevel = GameObject.GetCharacterConLevel(playerToAward.LevelToUse, killedNpc.Level);
                    double doo = ConLevels.GetLevelFromCharacterConLevel(playerToAward.Level, conLevel);
                    return playerToAward.GetExperienceValueForLevel((int)doo);
                }
                return killedNpc.ExperienceValue;
            }

            long CalculateNpcExperienceModifiedByGroupOrBattlegroup(EntityCountTotalDamagePair entityCountTotalDamagePair)
            {
                // [BT] Stuff - IF you're bolstered (real level 10, bolstered to a 35) and kill a blue in Thid, you should be rewarded as if you killed a blue outside of thid
                if (playerToAward != null && UsesBolsteredExperienceScaling(playerToAward) && (playerToAward.Group == null || playerToAward.Group.MemberCount == 1))
                {
                    int conLevel = GameObject.GetCharacterConLevel(playerToAward.LevelToUse, killedNpc.Level);
                    double doo = ConLevels.GetLevelFromCharacterConLevel(playerToAward.Level, conLevel);
                    return playerToAward.GetExperienceValueForLevel((int)doo);
                }

                int memberCount = entityCountTotalDamagePair.Count;

                if (memberCount <= 1)
                    return killedNpc.ExperienceValue;

                GamePlayer highestLevelPlayer = entityCountTotalDamagePair.HighestLevelPlayer;
                int highestLevelPlayerConLevelAgainstKilledNpc = entityCountTotalDamagePair.HighestLevelPlayerConLevelSnapshot ?? highestLevelPlayer.GetCharacterConLevel(killedNpc);
                int highestLevelPlayerLevelToUse = entityCountTotalDamagePair.HighestLevelPlayerLevelToUseSnapshot ?? highestLevelPlayer.LevelToUse;

                entityCountTotalDamagePair.HighestLevelPlayerConLevelSnapshot ??= highestLevelPlayerConLevelAgainstKilledNpc;
                entityCountTotalDamagePair.HighestLevelPlayerLevelToUseSnapshot ??= highestLevelPlayerLevelToUse;

                /*
                * http://www.camelotherald.com/more/110.shtml
                * 
                * All group experience is divided evenly amongst group members, if they are in the same level range. What's a level range? One color range.
                * If everyone in the group cons yellow to each other (or high blue, or low orange), experience will be shared out exactly evenly, with no leftover points.
                * How can you determine a color range? Simple - Level divided by ten plus one. So, to a level 40 player (40/10 + 1), 36-40 is yellow, 31-35 is blue,
                * 26-30 is green, and 25-less is gray. But for everyone in the group to get the maximum amount of experience possible, the encounter must be a challenge to
                * the group. If the group has two people, the monster must at least be (con) yellow to the highest level member. If the group has four people, the monster
                * must at least be orange. If the group has eight, the monster must at least be red.
                *
                * If "challenge code" has been activated, then the experience is divided roughly like so in a group of two (adjust the colors up if the group is bigger): If
                * the monster was blue to the highest level player, each lower level group member will ROUGHLY receive experience as if they soloed a blue monster.
                * Ditto for green. As everyone knows, a monster that cons gray to the highest level player will result in no exp for anyone. If the monster was high blue,
                * challenge code may not kick in. It could also kick in if the monster is low yellow to the high level player, depending on the group strength of the pair.
                */

                // [BT] Stuff
                //ConColor conColorForHighestLevelPlayerInGroup = ConLevels.GetConColor(highestLevelPlayer.GetCharacterConLevel(killedNpc));


                long mobExperienceValue = GetMobExperienceValueForGroupChallenge(
                    highestLevelPlayer,
                    playerToAward,
                    killedNpc,
                    highestLevelPlayerConLevelAgainstKilledNpc,
                    highestLevelPlayerLevelToUse,
                    out ConColor conColorForHighestLevelPlayerInGroup);


                if (conColorForHighestLevelPlayerInGroup is ConColor.GREY)
                    return 0;

                if (playerToAward.XPLogState is eXPLogState.Verbose && memberCount > 1)
                    playerToAward.Out.SendMessage($"Base XP divided among {memberCount} members", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                ConColor conColorThreshold;

                // Thresholds according to the comment above. We use the same one for battlegroups.
                if (memberCount >= 4)
                    conColorThreshold = ConColor.ORANGE;
                else
                    conColorThreshold = ConColor.YELLOW;

                // If the con color for the highest level player in the group is above the threshold for "challenge code" to be activated.
                if (conColorForHighestLevelPlayerInGroup >= conColorThreshold)
                    return (long)Math.Ceiling((double)mobExperienceValue / memberCount);

                // If we're checking the highest level player, or if the npc is of the same or higher con level for us.
                // We shouldn't try to treat the NPC as if it was of a different con color if it's already of that color to us (this could raise or lower the experience).
                if (highestLevelPlayer == playerToAward || ConLevels.GetConColor(playerToAward.GetCharacterConLevel(killedNpc)) <= conColorForHighestLevelPlayerInGroup)
                    return (long)Math.Ceiling((double)mobExperienceValue / memberCount);

                // Find an adequate NPC level so that its con color for the player being handled matches the con color of the highest level player in the group.
                // If it's below yellow, loop downwards; if it's above yellow, loop upwards; if it's yellow, use our own level.
                // We have to check every level starting from the player's. This isn't very efficient but there shouldn't be too many iterations.
                int level = 0;
                    
                if (conColorForHighestLevelPlayerInGroup < ConColor.YELLOW)
                {
                    // Downwards loop. Return the first level found.
                    for (int i = playerToAward.LevelToUse - 1; i > 1; i--)
                    {
                        if (ConLevels.GetConColor(ConLevels.GetCharacterConLevel(playerToAward.LevelToUse, i)) == conColorForHighestLevelPlayerInGroup)
                        {
                            level = i;
                            break;
                        }
                    }
                }
                else if (conColorForHighestLevelPlayerInGroup > ConColor.YELLOW)
                {
                    level = playerToAward.LevelToUse + 1;

                    for (int i = level; i < 51; i++)
                    {
                        // Upwards loop. Continue until we find the highest level matching this color.
                        ConColor color = ConLevels.GetConColor(ConLevels.GetCharacterConLevel(playerToAward.LevelToUse, i));

                        if (color == conColorForHighestLevelPlayerInGroup)
                            level = i;
                        else if (color > conColorForHighestLevelPlayerInGroup)
                            break;
                    }
                }
                else if (conColorForHighestLevelPlayerInGroup is ConColor.YELLOW)
                    level = playerToAward.LevelToUse;

                if (playerToAward.XPLogState is eXPLogState.Verbose)
                    playerToAward.Out.SendMessage($"Base XP set to match the one of a level {level} NPC", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (UsesBolsteredFallbackProtection(playerToAward))
                {
                    //We really shouldn't go lower than here when bolstered, I don't think we will - i';m returning 1 xp just incase.
                    string logMsg = $"AwardPlayerOnNPCKill bolstered returning 1 experience; fix me highestLevelPlayer: {highestLevelPlayer.Name} level {highestLevelPlayer.Level}\n";
                    if (playerToAward.Group == null)
                    {
                        logMsg += $"noGroup, realPlayer {playerToAward.Level} conColorForHighest{conColorForHighestLevelPlayerInGroup}";
                    } else
                    {
                        logMsg += $"groupMembers {playerToAward.Group.MemberCount}, conColorForHighest{conColorForHighestLevelPlayerInGroup}\n";
                        foreach (var member in playerToAward.Group.GetMembersInTheGroup())
                        {
                            logMsg += $"{member.Name} level {member.Level}";
                        }

                    }
                    log.Info(logMsg);
                    return 1;
                }
                // If level is still 0 here, something might have gone wrong or the player's level is very low.
                return (long) Math.Ceiling((double) killedNpc.GetExperienceValueForLevel(level) / memberCount);
            }

            long CalculateLfgBufferBonus(out double lfgBufferBonusPercent)
            {
                lfgBufferBonusPercent = 0;

                if (playerToAward.Group == null || playerToAward.Group.MemberCount <= 1)
                    return 0;

                lfgBufferBonusPercent = LiveGroupFinderService.Instance.GetLfgBufferExperienceBonusPercent(
                    playerToAward.Group.GetPlayersInTheGroup()
                        .OfType<GamePlayer>()
                        .Select(player => player.InternalID));

                return lfgBufferBonusPercent > 0
                    ? (long)(baseXpReward * lfgBufferBonusPercent)
                    : 0;
            }

            long CalculateXpCap()
            {
                /*
                    * http://support.darkageofcamelot.com/kb/article.php?id=438
                    * 
                    * Experience clamps have been raised from 1.1x a same level kill to 1.25x a same level kill.
                    * This change has two effects: it will allow lower level players in a group to gain more experience faster (15% faster),
                    * and it will also let higher level players (the 35-50s who tend to hit this clamp more often) to gain experience faster.
                    */

                long xpCap = GameServer.ServerRules.GetExperienceForLiving(playerToAward.Level);
                return (long) (xpCap * Properties.XP_CAP_PERCENT / 100.0 * killedNpc.ExceedXPCapAmount);
            }

            long CalculateCampBonus(out double campBonusPerc)
            {
                // 1.49 http://news-daoc.goa.com/view_patchnote_archive.php?id_article=2478
                // "Camp bonuses have been substantially upped in dungeons. Now camp bonuses in dungeons are, on average, 20% higher than outside camp bonuses."
                // Average outside max camp bonus is somewhere between 50 and 60%.
                double fullCampBonus = killedNpc.CurrentZone.IsDungeon ? Properties.MAX_DUNGEON_CAMP_BONUS : Properties.MAX_CAMP_BONUS;

                if (GameLoop.GameLoopTime - killedNpc.SpawnTick > 1800000) // Spawn of this NPC was more than 30 minutes ago -> full camp bonus.
                {
                    campBonusPerc = fullCampBonus;
                    killedNpc.CampBonus = 0.98;
                }
                else
                    campBonusPerc = fullCampBonus * killedNpc.CampBonus;

                return (long) (baseXpReward * Math.Max(0, campBonusPerc));
            }


            long CalculateGroupBonus(out double groupBonusPerc)
            {
                var groupBonusValues = Properties.GROUP_SIZE_XP_BONUS.Split(',').Select(double.Parse).ToArray();
                groupBonusPerc = 0;
                if (playerToAward.Group == null)
                {
                    groupBonusPerc = groupBonusValues[0];
                    return (long)(baseXpReward * groupBonusValues[0]);
                }

                if (!groupCountAndDamage.TryGetValue(playerToAward.Group, out EntityCountTotalDamagePair value))
                {
                    return 0;
                }

                var uniqueClassCount = playerToAward.Group.GetPlayersInTheGroup()
                    .Select(p => p.CharacterClass.ID)
                    .Distinct()
                    .Count();
                    
                var groupBase = playerToAward.Group.MemberCount > 1 && playerToAward.Group.MemberCount <= 8 
                    ? groupBonusValues[playerToAward.Group.MemberCount - 1] 
                    : 0.0;

                groupBonusPerc = uniqueClassCount * Properties.UNIQUE_CLASS_XP_BONUS + groupBase;

                var uniqueBonus = uniqueClassCount * Properties.UNIQUE_CLASS_XP_BONUS * baseXpReward;
                var countBonus = groupBase * baseXpReward;
                return (long) (uniqueBonus + countBonus);
            }

            long CalculateGuildBonus(out double guildBonusPerc)
            {
                guildBonusPerc = 0;
                if (playerToAward.Guild == null || playerToAward.Guild.BonusType is not Guild.eBonusType.Experience)
                    return 0;

                guildBonusPerc = Properties.GUILD_BUFF_XP * 0.01;
                return (long) (baseXpReward * guildBonusPerc);
            }

            long CalculateBafBonus(out double bafBonusPerc)
            {
                bafBonusPerc = 0;
                if (killedNpc.Brain is not StandardMobBrain brain)
                    return 0;

                bafBonusPerc = brain.BafAddCount * 0.075;
                return (long) (baseXpReward * bafBonusPerc);
            }
            
            void ShowXpStatsToPlayer()
            {
                if (playerToAward == null || (playerToAward.XPLogState is not eXPLogState.On && playerToAward.XPLogState is not eXPLogState.Verbose))
                    return;

                System.Globalization.NumberFormatInfo format = System.Globalization.NumberFormatInfo.InvariantInfo;

                playerToAward.Out.SendMessage($"Base XP: {baseXpReward.ToString("N0", format)} | Solo Cap : {xpCap.ToString("N0", format)} | %Cap: {(double) baseXpReward / xpCap * 100:0.##}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (playerToAward.XPLogState is eXPLogState.Verbose)
                {
                    long xpNeededForLevel = playerToAward.ExperienceForNextLevel - playerToAward.ExperienceForCurrentLevel;
                    double levelPercent = (double) (playerToAward.Experience + totalReward - playerToAward.ExperienceForCurrentLevel) / xpNeededForLevel * 100.0;
                    double campPercent = (double) campBonus / baseXpReward * 100.0;
                    double groupPercent = (double) groupBonus / baseXpReward * 100.0;
                    double guildPercent = (double) guildBonus / baseXpReward * 100.0;
                    double bafPercent = (double) bafBonus / baseXpReward * 100.0;
                    double outpostPercent = (double) outpostBonus / baseXpReward * 100.0;

                    playerToAward.Out.SendMessage($"XP needed: {xpNeededForLevel.ToString("N0", format)} | {levelPercent:0.##}% done with current level", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    playerToAward.Out.SendMessage($"# of kills needed to level at this rate: {(double) (playerToAward.ExperienceForNextLevel - playerToAward.Experience) / totalReward:0.##}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (modifiedByDamage && damagePercent < 1.0)
                        playerToAward.Out.SendMessage($"Damage inflicted: {damagePercent * 100:0.##}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (downlevelXpPenaltyPercent > 0)
                        playerToAward.Out.SendMessage($"Downlevel repeat-kill penalty: -{downlevelXpPenaltyPercent}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (campBonus > 0)
                        playerToAward.Out.SendMessage($"Camp: {campBonus.ToString("N0", format)} | {campPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (groupBonus > 0)
                        playerToAward.Out.SendMessage($"Group: {groupBonus.ToString("N0", format)} | {groupPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (guildBonus > 0)
                        playerToAward.Out.SendMessage($"Guild: {guildBonus.ToString("N0", format)} | {guildPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (bafPercent > 0)
                        playerToAward.Out.SendMessage($"BaF: {bafBonus.ToString("N0", format)} | {bafPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    if (outpostBonus > 0)
                        playerToAward.Out.SendMessage($"Outpost: {outpostBonus.ToString("N0", format)} | {outpostPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        public static long GetMobExperienceValueForGroupChallenge(GamePlayer highestLevelPlayer, GamePlayer playerToAward, GameNPC killedNpc, int highestLevelPlayerConLevelAgainstKilledNpc, int highestLevelPlayerLevelToUse, out ConColor conColorForHighestLevelPlayerInGroup)
        {
            conColorForHighestLevelPlayerInGroup = ConLevels.GetConColor(highestLevelPlayerConLevelAgainstKilledNpc);
            long mobExperienceValue = killedNpc.ExperienceValue;

            if (!UsesBolsteredExperienceScaling(highestLevelPlayer))
                return mobExperienceValue;

            if (highestLevelPlayer.BolsterType is EBolsterType.DownLevel)
            {
                int levelOffsetFromTemporaryLevel = killedNpc.LevelToUse - highestLevelPlayerLevelToUse;
                int scaledLevel = Math.Max(0, playerToAward.Level + levelOffsetFromTemporaryLevel);
                return killedNpc.GetExperienceValueForLevel(scaledLevel);
            }

            var highestConLvl = highestLevelPlayerConLevelAgainstKilledNpc;
            if (highestConLvl >= (int)ConColor.ORANGE)
            {
                highestConLvl = (int)ConColor.ORANGE;
            }

            int lvlFromCon = ConLevels.GetLevelFromCharacterConLevel(playerToAward.Level, highestConLvl);
            conColorForHighestLevelPlayerInGroup = ConLevels.GetConColor(highestConLvl);

            return killedNpc.GetExperienceValueForLevel(lvlFromCon);
        }

        public static bool UsesBolsteredExperienceScaling(GamePlayer player)
        {
            return player.BolsterType is EBolsterType.Thidranki or EBolsterType.DownLevel or EBolsterType.StaticEncounter;
        }

        public static bool UsesBolsteredFallbackProtection(GamePlayer player)
        {
            return player.BolsterType is EBolsterType.Thidranki or EBolsterType.StaticEncounter;
        }

        /// <summary>
        /// Determines if an item should go into exploration chests (equippable items or patterns)
        /// </summary>
        protected virtual bool IsEquippableOrPattern(DbItemTemplate item)
        {
            // Check if item is a pattern (crafting recipe)
            bool isPattern = !string.IsNullOrEmpty(item.ClassType) && item.ClassType.Contains("Pattern");
            if (isPattern)
                return true;

            if (item.Object_Type == 0) return false;
            // Check if item is equippable (weapons, armor, jewelry, etc.)
            // Items between MinEquipable (10) and MaxEquipable (37) are equippable
            int itemType = item.Item_Type;
            if (itemType >= (int)eInventorySlot.MinEquipable && itemType <= (int)eInventorySlot.MaxEquipable)
                return true;

            return false;
        }

        //IsDeadMonsterPurpleToKillers
        Dictionary<GamePlayer, ConColor> GetAttackersConColorToMob(GameNPC mob)
        {
            Dictionary<GamePlayer, ConColor> players = new Dictionary<GamePlayer, ConColor>();
            lock (mob.XpGainersLock)
            {
                foreach (var pair in mob.XPGainers)
                {
                    // Only include active players in range (same logic as ProcessXpGainers)
                    if (pair.Key is GamePlayer player &&
                        player.ObjectState == GameObject.eObjectState.Active &&
                        player.Client.Account.PrivLevel == (uint)ePrivLevel.Player &&
                        player.IsWithinRadius(mob, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                    {
                        var color = ConLevels.GetConColor(player.GetCharacterConLevel(mob)); 
                        players.Add(player, color);
                    }
                }
            }
            return players;
        }
        public virtual List<DbItemTemplate> DropLoot(GameNPC killedNpc, GameObject killer, SortedSet<ItemOwnerTotalDamagePair> itemOwners, PerformanceMeasurer performance)
        {
            performance?.Start($"DropLoot 1");
            List<GamePlayer> playersInRadius = killedNpc.GetPlayersInRadius(WorldMgr.INFO_DISTANCE);

            List<WorldInventoryItem> worldLootDrops = new List<WorldInventoryItem>();
            List<DbItemTemplate> uniqueItemsForChests = new List<DbItemTemplate>(); // Collect equippable items for chest distribution

            // Only route equippables to chests if this mob spawns exploration chests
            bool shouldRouteToChests = killedNpc.ShouldSpawnExplorationChest;
             
            Dictionary<GamePlayer, ConColor> playerConMap = GetAttackersConColorToMob(killedNpc);

            bool anyPurple = false;
            foreach (var kvp in playerConMap)
            {
                if (kvp.Value >= ConColor.PURPLE)
                {
                    anyPurple = true;
                    break;
                }
            }

            if (shouldRouteToChests && !anyPurple)
            {
                shouldRouteToChests = false;
            }

            performance?.Start($"getloot");
            //var lll = LootMgr.GetLoot(killedNpc, killer);
            performance?.End($"getloot");

            foreach (DbItemTemplate itemTemplate in LootMgr.GetLoot(killedNpc, killer, performance))
            {
                performance?.Start($"DropLoot loop");
                if (GameMoney.IsItemMoney(itemTemplate.Name))
                    CreateMoney(killedNpc, itemTemplate, itemOwners, playersInRadius);
                else if (shouldRouteToChests && IsEquippableOrPattern(itemTemplate))
                {
                    // For exploration chest mobs: save equippable items for chest distribution
                    uniqueItemsForChests.Add(itemTemplate);
                }
                else
                {
                    // For normal mobs OR non-equippable items: drop to ground as usual
                    performance?.Start($"DropLoot for item {itemTemplate.Id_nb}");
                    worldLootDrops.Add(CreateItem(killedNpc, itemTemplate, itemOwners, playersInRadius));
                    performance?.End($"DropLoot for item {itemTemplate.Id_nb}");
                }

                performance?.End($"DropLoot loop");
            }

            performance?.End($"DropLoot 1");
            performance?.Start($"DropLoot 2");
            foreach (var grp in worldLootDrops.GroupBy(a => a.Item.Id_nb))
            {

                int count = grp.ToList().Count;
                NotifyNearbyPlayersOfLootMultiple(killedNpc, count, grp.ToList().FirstOrDefault(), playersInRadius);
            }

            // Check for enemy frontier ROG loot generation
            TryGenerateEnemyFrontierROG(killedNpc, killer, itemOwners, playersInRadius);


            performance?.End($"DropLoot 2");

            return uniqueItemsForChests;
        

        static void CreateMoney(GameNPC killedNpc, DbItemTemplate itemTemplate, SortedSet<ItemOwnerTotalDamagePair> itemOwners, List<GamePlayer> playersInRadius)
            {
                GameMoney money = new(itemTemplate.Price, killedNpc)
                {
                    Name = itemTemplate.Name,
                    Model = (ushort) itemTemplate.Model
                };

                NotifyNearbyPlayers(killedNpc, money, playersInRadius);

                // Attempt auto pick up.
                foreach (ItemOwnerTotalDamagePair itemOwner in itemOwners)
                {
                    money.AddOwner(itemOwner.Owner);
                    TryPickUpResult result = money.TryAutoPickUp(itemOwner.Owner);

                    if (result is TryPickUpResult.Success)
                        return;
                    else if (result is TryPickUpResult.DoesNotWant)
                        continue;
                    else if (result is TryPickUpResult.Blocked)
                        break;
                }

                money.AddToWorld();
            }

            static WorldInventoryItem CreateItem(GameNPC killedNpc, DbItemTemplate itemTemplate, SortedSet<ItemOwnerTotalDamagePair> itemOwners, List<GamePlayer> nearbyPlayers)
            {
                GameInventoryItem inventoryItem;

                if (itemTemplate is DbItemUnique itemUnique)
                {
                    inventoryItem = GameInventoryItem.Create(itemUnique);

                    if (itemUnique is GeneratedUniqueItem)
                        inventoryItem.IsROG = true;
                }
                else
                    inventoryItem = GameInventoryItem.Create(itemTemplate);

                inventoryItem.IsCrafted = false;
                inventoryItem.Creator = killedNpc.Name;

                // This may seem like an odd place for this code, but loot-generating code further up the line
                // is dealing strictly with ItemTemplate objects, while you need the InventoryItem in order
                // to be able to set the Count property.
                // Converts single drops of loot with PackSize > 1 (and MaxCount >= PackSize) to stacks of Count = PackSize
                if (inventoryItem.PackSize > 1 && inventoryItem.MaxCount >= inventoryItem.PackSize)
                    inventoryItem.Count = inventoryItem.PackSize;

                WorldInventoryItem item = new(inventoryItem)
                {
                    X = killedNpc.X,
                    Y = killedNpc.Y,
                    Z = killedNpc.Z,
                    Heading = killedNpc.Heading,
                    CurrentRegion = killedNpc.CurrentRegion
                };

                // NotifyNearbyPlayersOfLoot(killedNpc, item, nearbyPlayers);

                // Attempt auto pick up.
                foreach (ItemOwnerTotalDamagePair itemOwner in itemOwners)
                {
                    item.AddOwner(itemOwner.Owner);
                    TryPickUpResult result = item.TryAutoPickUp(itemOwner.Owner);

                    if (result is TryPickUpResult.Success)
                    {
                        // [BT] Trigger LootItem action for auto-picked up items from mobs
                        if (itemOwner.Owner is GamePlayer player && player is BTPlayer btPlayer)
                            btPlayer.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(inventoryItem));

                        return item;
                    }
                    else if (result is TryPickUpResult.DoesNotWant)
                        continue;
                    else if (result is TryPickUpResult.Blocked)
                        break;
                }

                item.AddToWorld();
                return item;
            }

            static void NotifyNearbyPlayersOfLootMultiple(GameNPC killedNpc, int count, WorldInventoryItem item, List<GamePlayer> nearbyPlayers)
            {
                //GameNPC.DropLoot.Drops:						{0} drops {1}.

                string name = item.Name; //item.GetName(1, false);
                if (count > 1)
                {
                    name = $"{count} {name}s";
                }

                foreach (GamePlayer player in nearbyPlayers)
                {

                    player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.DropLoot.Drops", killedNpc.GetName(0, true, player.Client.Account.Language, killedNpc), name)), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                }
            }
            static void NotifyNearbyPlayersOfLoot(GameNPC killedNpc, WorldInventoryItem item, List<GamePlayer> nearbyPlayers)
            {
                //GameNPC.DropLoot.Drops:						{0} drops {1}.
                foreach (GamePlayer player in nearbyPlayers)
                    player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.DropLoot.Drops", killedNpc.GetName(0, true, player.Client.Account.Language, killedNpc), item.GetName(1, false))), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            static void NotifyNearbyPlayers(GameNPC killedNpc, GameStaticItemTimed item, List<GamePlayer> nearbyPlayers)
            {
                foreach (GamePlayer player in nearbyPlayers)
                    player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.DropLoot.Drops", killedNpc.GetName(0, true, player.Client.Account.Language, killedNpc), item.GetName(1, false))), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }

        public virtual void OnPlayerKilled(GamePlayer killedPlayer, GameObject killer)
        {
            if (Properties.ENABLE_WARMAPMGR && killer is GamePlayer && killer.CurrentRegion.ID == 163)
                WarMapMgr.AddFight((byte) killer.CurrentZone.ID, killer.X, killer.Y, (byte) killer.Realm, (byte) killedPlayer.Realm);

            killedPlayer.Statistics.AddToDeaths();
            killedPlayer.LastDeathRealmPoints = 0; // Reset first in case this is a PvE death for example.

            ProcessXpGainers(killedPlayer,
                out double totalDamage,
                out Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingPlayer,
                out Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage,
                out _);

            if (playerCountAndDamage.Count == 0)
                return;

            bool isWorthAnything = false;
            int deathBlowRpReward = 0;
            GamePlayer deathBlowPlayer = GetPlayerKiller(killer) ?? mostDamagingPlayer.Owner as GamePlayer;
            GroupBlackthornStuff(out long stolenBountyDividend);
            
            // Let `AwardExperience` fetch players that are in a group but didn't attack the target, and decide how things should be shared.
            foreach (var pair in playerCountAndDamage)
            {
                GamePlayer player = pair.Key;

                lock (player.AwardLock)
                {
                    AwardPlayerOnPlayerKill(pair.Key, killer, totalDamage, killedPlayer, playerCountAndDamage, groupCountAndDamage, out isWorthAnything, stolenBountyDividend, out int realmPointsEarned);

                    if (player == deathBlowPlayer)
                        deathBlowRpReward = realmPointsEarned;
                }
            }

            // Track player kills and assists for keep siege defender activity scoring
            foreach (var pair in playerCountAndDamage)
            {
                GamePlayer damager = pair.Key;

                // Track kill for the actual killer
                if (damager == killer)
                    KeepSiegeService.TrackPlayerKill(damager, killedPlayer);
                else
                    // Track assist for anyone who damaged but didn't get the killing blow
                    KeepSiegeService.TrackPlayerAssist(damager, killedPlayer);
            }

            killedPlayer.DeathsPvP++;

            // Track 1v1 fight metrics
            if (Properties.ENABLE_1V1_FIGHT_TRACKING && killer is GamePlayer killerPlayer)
            {
                // Check if this was a true 1v1 (includes healers/assisters, not just damage dealers)
                var involvedPlayers = new HashSet<string>();
                foreach (var participant in killedPlayer.GetCombatSessionParticipants())
                    involvedPlayers.Add(participant.Name);
                foreach (var participant in killerPlayer.GetCombatSessionParticipants())
                    involvedPlayers.Add(participant.Name);

                // Valid 1v1 means exactly 2 players involved
                if (involvedPlayers.Count == 2 && involvedPlayers.Contains(killerPlayer.Name) && involvedPlayers.Contains(killedPlayer.Name))
                {
                    // Build complete damage picture for both fighters
                    var fightDamage = new Dictionary<GamePlayer, double>();

                    // Collect damage TO the killed player
                    lock (killedPlayer.XpGainersLock)
                    {
                        foreach (var pair in killedPlayer.XPGainers)
                        {
                            if (pair.Key is GamePlayer attacker)
                                fightDamage[attacker] = pair.Value;
                        }
                    }

                    // Collect damage TO the killer
                    lock (killerPlayer.XpGainersLock)
                    {
                        foreach (var pair in killerPlayer.XPGainers)
                        {
                            if (pair.Key is GamePlayer attacker)
                                fightDamage[attacker] = pair.Value;
                        }
                    }

                    // Now symmetric access to both players' damage
                    double killerDamage = fightDamage.GetValueOrDefault(killerPlayer, 0);
                    double killedDamage = fightDamage.GetValueOrDefault(killedPlayer, 0);

                    Services.PvPFightTrackingService.RecordFightCompletion(killerPlayer, killedPlayer, killerDamage, killedDamage);
                }
            }

            if (Properties.ENABLE_GROUP_FIGHT_TRACKING)
            {
                Services.PvPFightTrackingService.OnGroupPlayerDeath(killedPlayer);
            }

            if (isWorthAnything)
                killedPlayer.LastDeathRealmPoints = killedPlayer.RealmPointsValue;

            if (deathBlowPlayer != null)
                Services.PvPKillLogService.RecordKill(killedPlayer, deathBlowPlayer, deathBlowRpReward);

            static GamePlayer GetPlayerKiller(GameObject killer)
            {
                if (killer is GamePlayer killerPlayer)
                    return killerPlayer;

                if (killer is GameNPC killerNpc && killerNpc.Brain is IControlledBrain controlledBrain)
                    return controlledBrain.GetPlayerOwner();

                return null;
            }

            static void ProcessXpGainers(GamePlayer killedPlayer,
                out double totalDamage,
                out Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingPlayer,
                out Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage,
                out ItemOwnerTotalDamagePair mostDamagingGroup)
            {
                totalDamage = 0;

                playerCountAndDamage = new();
                mostDamagingPlayer = new();

                groupCountAndDamage = null;
                mostDamagingGroup = null;

                foreach (var pair in killedPlayer.XPGainers)
                {
                    totalDamage += pair.Value; // Should be done before excluding players.

                    // We only care about players in range.
                    if (pair.Key is not GamePlayer player || player.ObjectState is not GameObject.eObjectState.Active || !player.IsWithinRadius(killedPlayer, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                        continue;

                    ProcessDamage(player, pair.Value, player, mostDamagingPlayer, playerCountAndDamage);

                    Group group = player.Group;

                    if (group != null)
                    {
                        groupCountAndDamage ??= new();
                        mostDamagingGroup ??= new();
                        ProcessDamage(player, pair.Value, group, mostDamagingGroup, groupCountAndDamage);
                    }
                }

                static void ProcessDamage<T>(GamePlayer player, double damage, T entity, ItemOwnerTotalDamagePair mostDamagingEntity, Dictionary<T, EntityCountTotalDamagePair> entityDamage) where T : class, IGameStaticItemOwner
                {
                    double totalDamage;

                    if (entityDamage.TryGetValue(entity, out EntityCountTotalDamagePair value))
                    {
                        value.Count++;
                        value.Damage += damage;
                        totalDamage = value.Damage;
                        int level = player.Level;

                        if (value.HighestLevelPlayer.Level < level)
                            value.HighestLevelPlayer = player;
                    }
                    else
                    {
                        totalDamage = damage;
                        entityDamage[entity] = new(1, totalDamage, player);
                    }

                    if (mostDamagingEntity.Damage == 0 || totalDamage > mostDamagingEntity.Damage)
                    {
                        if (entity != mostDamagingEntity.Owner)
                            mostDamagingEntity.Owner = entity;

                        mostDamagingEntity.Damage = totalDamage;
                    }
                }
            }

            void GroupBlackthornStuff(out long stolenBountyDividend)
            {
                stolenBountyDividend = 0;
                if (killedPlayer is BTPlayer deadguy
                    && deadguy.FrontierParticipant?.TryTakeHalfStealableBounty(out stolenBountyDividend, out long remainingStealableBounty) == true)
                {
                    if (deadguy.Settings != null)
                    {
                        deadguy.Settings.StealableBountyPool = remainingStealableBounty;
                        deadguy.Settings.LastBountyUpdate = DateTime.UtcNow;
                        deadguy.Settings.Dirty = true;
                    }
                }

                HandleSoloLoot();
                HandleGroupLoot();

                void HandleSoloLoot()
                {
                    if(playerCountAndDamage.Count == 0)
                        return;
                    
                    // foreach (var solo in playerCountAndDamage.Keys.Where(player => player.Group == null))
                    // {
                    //     List<DbItemTemplate> loot = new List<DbItemTemplate>();
                    //
                    //     foreach (var item in loot)
                    //     {
                    //         if (item is null)
                    //             continue;
                    //
                    //         solo.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, GameInventoryItem.Create(item));
                    //         solo.Out.SendMessage($"You find a {item.Name} amidst the loot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    //     }
                    // }
                }

                void HandleGroupLoot()
                {
                    // if(groupCountAndDamage == null || groupCountAndDamage.Count == 0)
                    //     return;
                    //
                    // foreach (var group in groupCountAndDamage.Keys)
                    // {
                    //     List<DbItemTemplate> loot = new List<DbItemTemplate>();
                    //
                    //     // Calculate total damage done by the group
                    //     double totalGroupDamage = groupCountAndDamage[group].Damage;
                    //     
                    //     foreach (var item in loot)
                    //     {
                    //         if (item is null)
                    //             continue;
                    //
                    //         double totalWeight = group.MemberCount;
                    //         double randomValue = Util.RandomDouble() * totalWeight;
                    //         double cumulativeWeight = 0.0;
                    //
                    //         //each member has a chance to get the pattern, but higher damage dealers get up to 5% better odds
                    //         //we shuffle the list each time to reduce win preference for the first player in the group
                    //         foreach (var member in group.GetPlayersInTheGroup().OrderBy(_ => Util.RandomDouble()).ToList())
                    //         {
                    //             double memberWeight = 1.0;
                    //             if (playerCountAndDamage.TryGetValue(member, out var damagePair))
                    //             {
                    //                 double damageSplit = damagePair.Damage / totalGroupDamage;
                    //                 memberWeight += Math.Min(0.1, damageSplit * 0.1);
                    //             }
                    //
                    //             cumulativeWeight += memberWeight;
                    //             if (randomValue <= cumulativeWeight)
                    //             {
                    //                 member.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, GameInventoryItem.Create(item));
                    //                 member.Out.SendMessage($"You find a {item.Name} amidst the loot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    //                 break;
                    //             }
                    //         }
                    //     }
                    // }
                }
            }
        }

        private static void AwardPlayerOnPlayerKill(GamePlayer playerToAward,
            GameObject killer,
            double playerTotalDamageReceived,
            GamePlayer killedPlayer,
            Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
            Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage,
            out bool isWorthAnything,
            long stolenBountyDividend,
            out int playerRealmPointsEarned)
        {
            playerRealmPointsEarned = 0;

            // Modify rewards (base XP, RP, BP) based on damage percent inflicted by the battlegroup, group, or player.
            EntityCountTotalDamagePair entityCountTotalDamagePair;

            if (playerToAward.Group != null)
                groupCountAndDamage.TryGetValue(playerToAward.Group, out entityCountTotalDamagePair);
            else
                playerCountAndDamage.TryGetValue(playerToAward, out entityCountTotalDamagePair);

            if (entityCountTotalDamagePair == null)
            {
                isWorthAnything = false;
                return;
            }

            isWorthAnything = killedPlayer.DeathTime + Properties.RP_WORTH_SECONDS <= killedPlayer.PlayedTime;

            // Check if the killed player cons grey to the attacker - grey cons award no realm points
            bool isGreyCon = false;
            if (playerToAward != null && killedPlayer != null)
            {
                int conLevel = ConLevels.GetCharacterConLevel(playerToAward.LevelToUse, killedPlayer.LevelToUse);
                isGreyCon = ConLevels.GetConColor(conLevel) == ConColor.GREY;
                if (isGreyCon)
                {
                    isWorthAnything = false;
                }
            }

            double damagePercent = CalculateDamagePercent();
            int baseRpReward;
            int baseBpReward;
            long baseXpReward;
            long baseMoneyReward;

            if (isWorthAnything)
            {
                PlayerBlackthornStuff();

                // Players don't drop bags of money, it's immediately split and awarded.
                CalculateRewardsModifiedByGroup(entityCountTotalDamagePair, out baseRpReward, out baseBpReward, out baseXpReward, out baseMoneyReward);

                // Keep siege pool contribution (before caps and bonuses)
                if (playerToAward is GamePlayer gp)
                    KeepSiegeService.OnPlayerKilled(gp, killedPlayer, baseRpReward);

                ApplyThidrankiPvpRewardReduction(ref baseRpReward, ref baseXpReward, ref baseMoneyReward);

                baseRpReward = Math.Min(baseRpReward, CalculateRpCap());
                baseBpReward = Math.Min(baseBpReward, CalculateBpCap());
                baseXpReward = Math.Min(baseXpReward, CalculateXpCap());
                baseMoneyReward = Math.Min(baseMoneyReward, CalculateMoneyCap());

                RewardRealmPoints(out playerRealmPointsEarned);
                RewardBountyPoints();
                RewardExperience();
                RewardMoney();
                ProcessPlayerToAwardStats(playerRealmPointsEarned);
            }
            else
                SendNotWorthRewardMessage();

            // BTPlayer-specific quest and enhancement handling
            if (playerToAward is BTPlayer btPlayer)
            {
                btPlayer.OnDoAction(EPlayerAction.KillPlayer, new EnemyKilledEventArgs(killedPlayer));
                
                // Track RvR task progress
                if (killer is GamePlayer killerPlayer)
                {
                    MobTypeTaskHandler.ProcessRvRTask(btPlayer, killedPlayer);
                }
                
                QualityAssessmentService.HandleMobKill(btPlayer, killedPlayer);
            }

            double CalculateDamagePercent()
            {
                double damagePercent = entityCountTotalDamagePair.Damage / playerTotalDamageReceived;

                if (damagePercent > 1.0)
                {
                    if (log.IsErrorEnabled)
                        log.Error($"{nameof(damagePercent)} in {nameof(AwardPlayerOnPlayerKill)} was superior to 1 ({entityCountTotalDamagePair.Damage} / {playerTotalDamageReceived})");

                    damagePercent = 1.0;
                }

                return damagePercent;
            }

            void CalculateRewardsModifiedByGroup(EntityCountTotalDamagePair entityCountTotalDamagePair, out int baseRpReward, out int baseBpReward, out long baseXpReward, out long baseMoneyReward)
            {
                int entityCount = entityCountTotalDamagePair.Count;

                // [BT] No fucking clue.
                if (killedPlayer.Bolstered && killer is GamePlayer kPlayer)
                {
                    baseXpReward = kPlayer.ExperienceValue / entityCount;
                }
                else
                    baseXpReward = killedPlayer.ExperienceValue / entityCount;

                baseRpReward = killedPlayer.RealmPointsValue / entityCount;
                baseBpReward = (!Properties.ALLOW_BPS_IN_BGS && killedPlayer.CurrentZone.IsBG ? 0 : killedPlayer.BountyPointsValue) / entityCount;
                if (killedPlayer is FakePlayer)
                {
                    baseRpReward = 0;
                    baseBpReward = 0;
                    baseXpReward = 0;
                }
                // [BT] Stuff
                var stolenBounty = (int)(stolenBountyDividend / playerCountAndDamage.Count * damagePercent );
                if (stolenBounty > 0)
                {
                    string message = stolenBountyDividend > 2500
                    ? $"You get an additional {stolenBounty} bounty points for killing notorious realm enemy {killedPlayer.Name}!"
                    : $"You get an additional {stolenBounty} bounty points for killing realm enemy {killedPlayer.Name}!";
                    playerToAward.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    baseBpReward += stolenBounty;
                }
                if (killer is BTPlayer btp && btp.Bolstered)
                {
                    baseMoneyReward = (GamePlayer.GetMoneyValue(Math.Min(35, btp.Level + 5))) / entityCount;
                }
                else
                {
                    baseMoneyReward = killedPlayer.MoneyValue / entityCount;
                }
            }

            void ApplyThidrankiPvpRewardReduction(ref int baseRpReward, ref long baseXpReward, ref long baseMoneyReward)
            {
                if (playerToAward.CurrentZone?.ID != ThidrankiZoneId && killedPlayer.CurrentZone?.ID != ThidrankiZoneId)
                    return;

                baseRpReward = (int)Math.Round(baseRpReward * ThidrankiPvpRewardMultiplier);
                baseXpReward = (long)Math.Round(baseXpReward * ThidrankiPvpRewardMultiplier);
                baseMoneyReward = (long)Math.Round(baseMoneyReward * ThidrankiPvpRewardMultiplier);
            }

            int CalculateRpCap()
            {
                return playerToAward.RealmPointsValue * 2;
            }

            int CalculateBpCap()
            {
                return playerToAward.BountyPointsValue * 2;
            }

            long CalculateXpCap()
            {
                return playerToAward.ExperienceValue * Properties.XP_PVP_CAP_PERCENT / 100;
            }

            long CalculateMoneyCap()
            {
                return playerToAward.MoneyValue * 2;
            }

            void RewardRealmPoints(out int realmPointsEarned)
            {
                int realmPoints = (int) (baseRpReward * damagePercent);
                DbBattleground battleground = GameServer.KeepManager.GetBattleground(playerToAward.CurrentRegionID);

                // Only award RPs if the player is under the battleground's cap.
                if (battleground == null || (playerToAward.RealmLevel < battleground.MaxRealmLevel))
                    realmPoints = (int) (realmPoints * (1.0 + 2.0 * (killedPlayer.RealmLevel - playerToAward.RealmLevel) / 900.0));

                realmPoints += CalculateGroupBonus();

                if (realmPoints > 0)
                    playerToAward.GainRealmPoints(realmPoints, true);

                realmPointsEarned = realmPoints;

                int CalculateGroupBonus()
                {
                    if (playerToAward.Group == null || !groupCountAndDamage.TryGetValue(playerToAward.Group, out EntityCountTotalDamagePair value))
                        return 0;

                    return (int) (realmPoints * (value.Count - 1) * 0.125);
                }
            }

            void RewardBountyPoints()
            {
                int bountyPoints = (int) (baseBpReward * damagePercent);
                bountyPoints += CalculateOutpostBonus();

                if (bountyPoints > 0)
                    playerToAward.GainBountyPoints(bountyPoints);

                int CalculateOutpostBonus()
                {
                    if (KeepBonusMgr.RealmHasBonus(eKeepBonusType.Bounty_Points_5, playerToAward.Realm))
                        return (int) (bountyPoints / 100.0 * 5);

                    if (KeepBonusMgr.RealmHasBonus(eKeepBonusType.Bounty_Points_3, playerToAward.Realm))
                        return (int) (bountyPoints / 100.0 * 3);

                    return 0;
                }
            }

            void RewardExperience()
            {
                long experience = (long) (baseXpReward * damagePercent);
                experience += CalculateOutpostExperienceBonus(playerToAward, baseXpReward, out var unused);

                if (experience > 0)
                    playerToAward.GainExperience(eXPSource.Player, experience);
            }

            void RewardMoney()
            {
                long money = (long) (baseMoneyReward * damagePercent);

                if (money > 0)
                {
                    playerToAward.AddMoney(EMoneySource.PlayerKill, money, "You receive {0}");
                    InventoryLogging.LogInventoryAction(killedPlayer, playerToAward, eInventoryActionType.Other, money);
                }
            }

            void ProcessPlayerToAwardStats(int realmPointsEarned)
            {
                GameObject killerToUse = killer is GameNPC petKiller && petKiller.Brain is IControlledBrain petKillerBrain ?  petKillerBrain.GetPlayerOwner() : killer;
                playerToAward.UpdateKillStatsOnPlayerKill(killedPlayer.Realm, playerToAward == killerToUse, damagePercent >= 1.0 && entityCountTotalDamagePair.Count == 1, realmPointsEarned);
            }

            void SendNotWorthRewardMessage()
            {
                playerToAward.Out.SendMessage($"{killedPlayer.Name} has been killed recently and is worth no realm points!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                playerToAward.Out.SendMessage($"{killedPlayer.Name} has been killed recently and is worth no experience!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            // [BT] Stuff
            void PlayerBlackthornStuff()
            {
                if (playerToAward is BTPlayer b)
                {
                    if (b.CurrentZone.ID == 299)
                        ThidrankiParticipationService.PlayerKillsPlayer(b); //register rvr participation
                    else if (b.CurrentZone.IsRvR && !b.CurrentZone.IsBG)
                        FrontierParticipationService.PlayerKillsPlayer(b, killedPlayer as BTPlayer); //register rvr participation
                }
                
                if (killer is GamePlayer p)
                {
                    // Check both normal and stealth bounties
                    var killerBounty = PredatorService.GetBountyForPredator(p);
                    var deadBounty = PredatorService.GetBountyForPredator(killedPlayer);

                    // Priority order:
                    // 1. If killer was hunting dead player -> PredatorKillsPrey (includes mutual hunt case)
                    // 2. Else if dead player was hunting killer -> PreyKillsPredator (pure prey defense)
                    // This ensures in mutual hunts, we only show the killer's victory message
                    if (killerBounty?.Prey == killedPlayer)
                    {
                        // Killer was hunting dead player - predator success
                        // This handles both regular hunts and mutual hunts (killer gets the victory message)
                        PredatorService.PredatorKillsPrey(killerBounty);
                    }
                    else if (deadBounty?.Prey == p)
                    {
                        // Dead player was hunting killer, but killer was NOT hunting dead player
                        // Pure prey defense scenario
                        PredatorService.PreyKillsPredator(deadBounty);
                    }
                }
            }
        }

        private static long CalculateOutpostExperienceBonus(GamePlayer playerToAward, long baseXpReward, out double outpostPercentBonus)
        {
            //outpost XP
            //1.54 http://www.camelotherald.com/more/567.shtml
            //- Players now receive an exp bonus when fighting within 16,000
            //units of a keep controlled by your realm or your guild.
            //You get 20% bonus if your guild owns the keep or a 10% bonus
            //if your realm owns the keep.

            const double GUILD_OUTPOST_PERCENT_BONUS = 0.2;
            const double REALM_OUTPOST_PERCENT_BONUS = 0.1;
            const int OUTPOST_RADIUS = 16000;

            // [BT] Out parameter
            outpostPercentBonus = 0.0;
            AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(playerToAward.CurrentRegionID, playerToAward, OUTPOST_RADIUS);

            if (keep != null)
            {
                if (keep.Guild != null && keep.Guild == playerToAward.Guild)
                    outpostPercentBonus = GUILD_OUTPOST_PERCENT_BONUS;
                else if (keep.Realm == playerToAward.Realm && GameServer.Instance.Configuration.ServerType is EGameServerType.GST_Normal)
                   outpostPercentBonus = REALM_OUTPOST_PERCENT_BONUS;
            }

            long outpostBonus = (long) (baseXpReward * outpostPercentBonus);

            // Merge global keep bonuses for simplicity's sake.
            if (KeepBonusMgr.RealmHasBonus(eKeepBonusType.Experience_5, playerToAward.Realm))
            {
                outpostBonus += (long) (baseXpReward / 100.0 * 5);
                outpostPercentBonus += 0.05;
            }
            else if (KeepBonusMgr.RealmHasBonus(eKeepBonusType.Experience_3, playerToAward.Realm))
            {
                outpostBonus += (long) (baseXpReward / 100.0 * 3);
                outpostPercentBonus += 0.03;
            }

            return outpostBonus;
        }

        /// <summary>
        /// Gets the Realm of an living for name text coloring
        /// </summary>
        /// <param name="player"></param>
        /// <param name="target"></param>
        /// <returns>byte code of realm</returns>
        public virtual byte GetLivingRealm(GamePlayer player, GameLiving target)
        {
            if (player == null || target == null) return 0;

            // clients with priv level > 1 are considered friendly by anyone
            GamePlayer playerTarget = target as GamePlayer;
            if (playerTarget != null && playerTarget.Client.Account.PrivLevel > 1) return (byte)player.Realm;

            return (byte)target.Realm;
        }

        /// <summary>
        /// Gets the player name based on server type
        /// </summary>
        /// <param name="source">The "looking" player</param>
        /// <param name="target">The considered player</param>
        /// <returns>The name of the target</returns>
        public virtual string GetPlayerName(GamePlayer source, GamePlayer target)
        {
            return target.Name;
        }

        /// <summary>
        /// Gets the player Realmrank 12 or 13 title
        /// </summary>
        /// <param name="source">The "looking" player</param>
        /// <param name="target">The considered player</param>
        /// <returns>The Realmranktitle of the target</returns>
        public virtual string GetPlayerPrefixName(GamePlayer source, GamePlayer target)
        {
            string language;

            try
            {
                language = source.Client.Account.Language;
            }
            catch
            {
                language = LanguageMgr.DefaultLanguage;
            }

            if (IsSameRealm(source, target, true) && target.RealmLevel >= 110)
                return target.RealmRankTitle(language);

            return string.Empty;
        }

        /// <summary>
        /// Gets the player last name based on server type
        /// </summary>
        /// <param name="source">The "looking" player</param>
        /// <param name="target">The considered player</param>
        /// <returns>The last name of the target</returns>
        public virtual string GetPlayerLastName(GamePlayer source, GamePlayer target)
        {
            return target.LastName;
        }

        /// <summary>
        /// Gets the player guild name based on server type
        /// </summary>
        /// <param name="source">The "looking" player</param>
        /// <param name="target">The considered player</param>
        /// <returns>The guild name of the target</returns>
        public virtual string GetPlayerGuildName(GamePlayer source, GamePlayer target)
        {
            return target.GuildName;
        }

        /// <summary>
        /// Gets the player's custom title based on server type
        /// </summary>
        /// <param name="source">The "looking" player</param>
        /// <param name="target">The considered player</param>
        /// <returns>The custom title of the target</returns>
        public virtual string GetPlayerTitle(GamePlayer source, GamePlayer target)
        {
            string title = target.CurrentTitle.GetValue(source, target);
            

            // Add "Hardcore" prefix for players who completed the hardcore challenge or are actively playing hardcore
            if (target.HCCompleted || target.HCFlag)
            {
                // If no title or if the title is explicitly the Hardcore title, just return "Hardcore"
                if (string.IsNullOrEmpty(title) || title.Equals("Hardcore", StringComparison.OrdinalIgnoreCase))
                    return "Hardcore";
                else
                    return "Hardcore " + title;
            }

            return title;
        }

        /// <summary>
        /// Gets the player's Total Amount of Realm Points Based on Level, Realm Level of other constraints.
        /// </summary>
        /// <param name="source">The player</param>
        /// <param name="target"></param>
        /// <returns>The total pool of realm points !</returns>
        public virtual int GetPlayerRealmPointsTotal(GamePlayer source)
        {
            return source.Level > 19 ? Math.Max(1, source.RealmLevel) : source.RealmLevel;
        }

        /// <summary>
        /// Gets the server type color handling scheme
        ///
        /// ColorHandling: this byte tells the client how to handle color for PC and NPC names (over the head)
        /// 0: standard way, other realm PC appear red, our realm NPC appear light green
        /// 1: standard PvP way, all PC appear red, all NPC appear with their level color
        /// 2: Same realm livings are friendly, other realm livings are enemy; nearest friend/enemy buttons work
        /// 3: standard PvE way, all PC friendly, realm 0 NPC enemy rest NPC appear light green
        /// 4: All NPC are enemy, all players are friendly; nearest friend button selects self, nearest enemy don't work at all
        /// </summary>
        /// <param name="client">The client asking for color handling</param>
        /// <returns>The color handling</returns>
        public virtual byte GetColorHandling(GameClient client)
        {
            return 0;
        }

        /// <summary>
        /// Formats player statistics.
        /// </summary>
        /// <param name="player">The player to read statistics from.</param>
        /// <returns>List of strings.</returns>
        public virtual IList<string> FormatPlayerStatistics(GamePlayer player)
        {
            List<string> stat = new List<string>();

            int total = 0;
            
            #region Players Killed
            //only show if there is a kill [by Suncheck]
            if ((player.KillsAlbionPlayers + player.KillsMidgardPlayers + player.KillsHiberniaPlayers) > 0)
            {
                stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.Title"));
                switch ((eRealm)player.Realm)
                {
                    case eRealm.Albion:
                        if (player.KillsMidgardPlayers > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.MidgardPlayer") + ": " + player.KillsMidgardPlayers.ToString("N0"));
                        if (player.KillsHiberniaPlayers > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.HiberniaPlayer") + ": " + player.KillsHiberniaPlayers.ToString("N0"));
                        total = player.KillsMidgardPlayers + player.KillsHiberniaPlayers;
                        break;
                    case eRealm.Midgard:
                        if (player.KillsAlbionPlayers > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.AlbionPlayer") + ": " + player.KillsAlbionPlayers.ToString("N0"));
                        if (player.KillsHiberniaPlayers > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.HiberniaPlayer") + ": " + player.KillsHiberniaPlayers.ToString("N0"));
                        total = player.KillsAlbionPlayers + player.KillsHiberniaPlayers;
                        break;
                    case eRealm.Hibernia:
                        if (player.KillsAlbionPlayers > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.AlbionPlayer") + ": " + player.KillsAlbionPlayers.ToString("N0"));
                        if (player.KillsMidgardPlayers > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.MidgardPlayer") + ": " + player.KillsMidgardPlayers.ToString("N0"));
                        total = player.KillsMidgardPlayers + player.KillsAlbionPlayers;
                        break;
                }
                if (total > 0)
                {
                    stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Kill.TotalPlayers") + ": " + total.ToString("N0"));
                    stat.Add(" ");
                }
                
                
            }
            #endregion
            
            #region Players Deathblows
            //only show if there is a kill [by Suncheck]
            if ((player.KillsAlbionDeathBlows + player.KillsMidgardDeathBlows + player.KillsHiberniaDeathBlows) > 0)
            {
                total = 0;
                switch ((eRealm)player.Realm)
                {
                    case eRealm.Albion:
                        if (player.KillsMidgardDeathBlows > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Deathblows.MidgardPlayer") + ": " + player.KillsMidgardDeathBlows.ToString("N0"));
                        if (player.KillsHiberniaDeathBlows > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Deathblows.HiberniaPlayer") + ": " + player.KillsHiberniaDeathBlows.ToString("N0"));
                        total = player.KillsMidgardDeathBlows + player.KillsHiberniaDeathBlows;
                        break;
                    case eRealm.Midgard:
                        if (player.KillsAlbionDeathBlows > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Deathblows.AlbionPlayer") + ": " + player.KillsAlbionDeathBlows.ToString("N0"));
                        if (player.KillsHiberniaDeathBlows > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Deathblows.HiberniaPlayer") + ": " + player.KillsHiberniaDeathBlows.ToString("N0"));
                        total = player.KillsAlbionDeathBlows + player.KillsHiberniaDeathBlows;
                        break;
                    case eRealm.Hibernia:
                        if (player.KillsAlbionDeathBlows > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Deathblows.AlbionPlayer") + ": " + player.KillsAlbionDeathBlows.ToString("N0"));
                        if (player.KillsMidgardDeathBlows > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Deathblows.MidgardPlayer") + ": " + player.KillsMidgardDeathBlows.ToString("N0"));
                        total = player.KillsMidgardDeathBlows + player.KillsAlbionDeathBlows;
                        break;
                }
                if (total > 0)
                {
                    stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language,
                        "PlayerStatistic.Deathblows.TotalPlayers") + ": " + total.ToString("N0"));
                }
            }
            #endregion
            stat.Add(" ");
            #region Players Solo Kills
            //only show if there is a kill [by Suncheck]
            if ((player.KillsAlbionSolo + player.KillsMidgardSolo + player.KillsHiberniaSolo) > 0)
            {
                total = 0;
                switch ((eRealm)player.Realm)
                {
                    case eRealm.Albion:
                        if (player.KillsMidgardSolo > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Solo.MidgardPlayer") + ": " + player.KillsMidgardSolo.ToString("N0"));
                        if (player.KillsHiberniaSolo > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Solo.HiberniaPlayer") + ": " + player.KillsHiberniaSolo.ToString("N0"));
                        total = player.KillsMidgardSolo + player.KillsHiberniaSolo;
                        break;
                    case eRealm.Midgard:
                        if (player.KillsAlbionSolo > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Solo.AlbionPlayer") + ": " + player.KillsAlbionSolo.ToString("N0"));
                        if (player.KillsHiberniaSolo > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Solo.HiberniaPlayer") + ": " + player.KillsHiberniaSolo.ToString("N0"));
                        total = player.KillsAlbionSolo + player.KillsHiberniaSolo;
                        break;
                    case eRealm.Hibernia:
                        if (player.KillsAlbionSolo > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Solo.AlbionPlayer") + ": " + player.KillsAlbionSolo.ToString("N0"));
                        if (player.KillsMidgardSolo > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Solo.MidgardPlayer") + ": " + player.KillsMidgardSolo.ToString("N0"));
                        total = player.KillsMidgardSolo + player.KillsAlbionSolo;
                        break;
                }

                if (total > 0)
                {
                    stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language,
                        "PlayerStatistic.Solo.TotalPlayers") + ": " + total.ToString("N0"));
                }
            }
            #endregion
            stat.Add(" ");
            #region Keeps
            //only show if there is a capture [by Suncheck]
            if ((player.CapturedKeeps + player.CapturedRelics) > 0)
            {
                stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Capture.Title"));
                //stat.Add("Relics Taken: " + player.RelicsTaken.ToString("N0"));
                //stat.Add("Albion Keeps Captured: " + player.CapturedAlbionKeeps.ToString("N0"));
                //stat.Add("Midgard Keeps Captured: " + player.CapturedMidgardKeeps.ToString("N0"));
                //stat.Add("Hibernia Keeps Captured: " + player.CapturedHiberniaKeeps.ToString("N0"));
                if (player.CapturedKeeps > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Capture.Keeps") + ": " + player.CapturedKeeps.ToString("N0"));
                //stat.Add("Keep Lords Slain: " + player.KeepLordsSlain.ToString("N0"));
                //stat.Add("Albion Towers Captured: " + player.CapturedAlbionTowers.ToString("N0"));
                //stat.Add("Midgard Towers Captured: " + player.CapturedMidgardTowers.ToString("N0"));
                //stat.Add("Hibernia Towers Captured: " + player.CapturedHiberniaTowers.ToString("N0"));
                if(player.CapturedRelics > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Capture.Relics") + ": " + player.CapturedRelics.ToString("N0"));
                //
                //if (player.CapturedTowers > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.Capture.Towers") + ": " + player.CapturedTowers.ToString("N0"));
                //
                //stat.Add("Tower Captains Slain: " + player.TowerCaptainsSlain.ToString("N0"));
                //stat.Add("Realm Guard Kills Albion: " + player.RealmGuardTotalKills.ToString("N0"));
                //stat.Add("Realm Guard Kills Midgard: " + player.RealmGuardTotalKills.ToString("N0"));
                //stat.Add("Realm Guard Kills Hibernia: " + player.RealmGuardTotalKills.ToString("N0"));
                //stat.Add("Total Realm Guard Kills: " + player.RealmGuardTotalKills.ToString("N0"));
            }
            #endregion
            stat.Add(" ");
            #region PvE
            //only show if there is a kill [by Suncheck]
            if ((player.KillsDragon + player.KillsEpicBoss + player.KillsLegion) > 0)
            {
                stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.PvE.Title"));
                if (player.KillsDragon > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.PvE.KillsDragon") + ": " + player.KillsDragon.ToString("N0"));
                if (player.KillsEpicBoss > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.PvE.KillsEpic") + ": " + player.KillsEpicBoss.ToString("N0"));
                if (player.KillsLegion > 0) stat.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerStatistic.PvE.KillsLegion") + ": " + player.KillsLegion.ToString("N0"));
            }
            #endregion

            return stat;
        }

        /// <summary>
        /// Reset the keep with special server rules handling
        /// </summary>
        /// <param name="lord">The lord that was killed</param>
        /// <param name="killer">The lord's killer</param>
        public virtual void ResetKeep(GuardLord lord, GameObject killer)
        {
            PlayerMgr.UpdateStats(lord);
        }

        /// <summary>
        /// Experience a keep is worth when captured
        /// </summary>
        /// <param name="keep"></param>
        /// <returns></returns>
        public virtual long GetExperienceForKeep(AbstractGameKeep keep)
        {
            return 0;
        }

        public virtual double GetExperienceCapForKeep(AbstractGameKeep keep)
        {
            return 1.0;
        }

        public virtual int GetRealmPointsForKeep(AbstractGameKeep keep)
        {
            int rpBase;
            int rpMultiplier;

            if (keep is GameKeep)
            {
                rpBase = Properties.KEEP_RP_BASE;
                rpMultiplier = Properties.KEEP_RP_MULTIPLIER;
            }
            else
            {
                rpBase = Properties.TOWER_RP_BASE;
                rpMultiplier = Properties.TOWER_RP_CLAIM_MULTIPLIER;
            }

            int value = rpBase + (keep.BaseLevel - 50) * rpMultiplier;
            value += (keep.Level - Properties.STARTING_KEEP_LEVEL) * Properties.UPGRADE_MULTIPLIER;
            return value;
        }

        /// <summary>
        /// Bounty points a keep is worth when captured
        /// </summary>
        /// <param name="keep"></param>
        /// <returns></returns>
        public virtual int GetBountyPointsForKeep(AbstractGameKeep keep)
        {
            return 0;
        }


        /// <summary>
        /// How much money does this keep reward when captured
        /// </summary>
        /// <param name="keep"></param>
        /// <returns></returns>
        public virtual long GetMoneyValueForKeep(AbstractGameKeep keep)
        {
            return 0;
        }


        /// <summary>
        /// Is the player allowed to generate news
        /// </summary>
        /// <param name="player">the player</param>
        /// <returns>true if the player is allowed to generate news</returns>
        public virtual bool CanGenerateNews(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel > 1)
                return false;

            return true;
        }

        /// <summary>
        /// Gets the NPC name based on server type
        /// </summary>
        /// <param name="source">The "looking" player</param>
        /// <param name="target">The considered NPC</param>
        /// <returns>The name of the target</returns>
        public virtual string GetNPCName(GamePlayer source, GameNPC target)
        {
            return target.Name;
        }

        /// <summary>
        /// Gets the NPC guild name based on server type
        /// </summary>
        /// <param name="source">The "looking" player</param>
        /// <param name="target">The considered NPC</param>
        /// <returns>The guild name of the target</returns>
        public virtual string GetNPCGuildName(GamePlayer source, GameNPC target)
        {
            return target.GuildName;
        }

        /// <summary>
        /// Get the items (merchant) list name for a lot marker in the specified region
        /// </summary>
        /// <param name="regionID"></param>
        /// <returns></returns>
        public virtual string GetLotMarkerListName(ushort regionID)
        {
            switch (regionID)
            {
                case 2:
                    return "housing_alb_lotmarker";
                case 102:
                    return "housing_mid_lotmarker";
                case 202:
                    return "housing_hib_lotmarker";
                default:
                    return "housing_custom_lotmarker";
            }
        }

        /// <summary>
        /// Send merchant window containing housing items that can be purchased by a player.  If this list is customized
        /// then the customized list must also be handled in BuyHousingItem
        /// </summary>
        public virtual void SendHousingMerchantWindow(GamePlayer player, eMerchantWindowType merchantType)
        {
            switch (merchantType)
            {
                case eMerchantWindowType.HousingInsideShop:
                {
                    player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorShopItems, merchantType);
                    break;
                }
                case eMerchantWindowType.HousingInsideMenu:
                {
                    player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorMenuItems, merchantType);
                    break;
                }
                case eMerchantWindowType.HousingOutsideShop:
                {
                    player.Out.SendMerchantWindow(HouseTemplateMgr.OutdoorShopItems, merchantType);
                    break;
                }
                case eMerchantWindowType.HousingOutsideMenu:
                {
                    player.Out.SendMerchantWindow(HouseTemplateMgr.OutdoorMenuItems, merchantType);
                    break;
                }
                case eMerchantWindowType.HousingBindstoneHookpoint:
                {
                    switch (player.Realm)
                    {
                        case eRealm.Albion:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorBindstoneShopItemsAlb, merchantType);
                            break;
                        }
                        case eRealm.Midgard:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorBindstoneShopItemsMid, merchantType);
                            break;
                        }
                        case eRealm.Hibernia:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorBindstoneShopItemsHib, merchantType);
                            break;
                        }
                        default:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorBindstoneShopItems, merchantType);
                            break;
                        }
                    }

                    break;
                }
                case eMerchantWindowType.HousingCraftingHookpoint:
                {
                    player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorCraftShopItems, merchantType);
                    break;
                }
                case eMerchantWindowType.HousingNPCHookpoint:
                {
                    player.Out.SendMerchantWindow(HouseTemplateMgr.GetNpcShopItems(player), merchantType);
                    break;
                }
                case eMerchantWindowType.HousingVaultHookpoint:
                {
                    switch (player.Realm)
                    {
                        case eRealm.Albion:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorVaultShopItemsAlb, merchantType);
                            break;
                        }
                        case eRealm.Midgard:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorVaultShopItemsMid, merchantType);
                            break;
                        }
                        case eRealm.Hibernia:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorVaultShopItemsHib, merchantType);
                            break;
                        }
                        default:
                        {
                            player.Out.SendMerchantWindow(HouseTemplateMgr.IndoorVaultShopItems, merchantType);
                            break;
                        }
                    }

                    break;
                }
                case eMerchantWindowType.HousingDeedMenu:
                {
                    player.Out.SendMerchantWindow(new MerchantTradeItems(GameServer.ServerRules.GetLotMarkerListName(player.CurrentRegionID)), merchantType);
                    break;
                }
                default:
                {
                    player.Out.SendMessage("Unknown merchant type.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);

                    if (log.IsErrorEnabled)
                        log.Error($"Unknown merchant type {merchantType}");

                    break;
                }
            }
        }

        /// <summary>
        /// Buys an item off a housing merchant.  If the list has been customized then this must be modified to
        /// match that customized list.
        /// </summary>
        public virtual void BuyHousingItem(GamePlayer player, ushort slot, byte count, eMerchantWindowType merchantType)
        {
            MerchantTradeItems items = null;

            switch (merchantType)
            {
                case eMerchantWindowType.HousingInsideShop:
                {
                    items = HouseTemplateMgr.IndoorShopItems;
                    break;
                }
                case eMerchantWindowType.HousingOutsideShop:
                {
                    items = HouseTemplateMgr.OutdoorShopItems;
                    break;
                }
                case eMerchantWindowType.HousingBindstoneHookpoint:
                {
                    switch (player.Realm)
                    {
                        case eRealm.Albion:
                        {
                            items = HouseTemplateMgr.IndoorBindstoneShopItemsAlb;
                            break;
                        }
                        case eRealm.Hibernia:
                        {
                            items = HouseTemplateMgr.IndoorBindstoneShopItemsHib;
                            break;
                        }
                        case eRealm.Midgard:
                        {
                            items = HouseTemplateMgr.IndoorBindstoneShopItemsMid;
                            break;
                        }
                        default:
                        {
                            items = HouseTemplateMgr.IndoorBindstoneShopItems;
                            break;
                        }
                    }

                    break;
                }
                case eMerchantWindowType.HousingCraftingHookpoint:
                {
                    items = HouseTemplateMgr.IndoorCraftShopItems;
                    break;
                }
                case eMerchantWindowType.HousingNPCHookpoint:
                {
                    items = HouseTemplateMgr.GetNpcShopItems(player);
                    break;
                }
                case eMerchantWindowType.HousingVaultHookpoint:
                {
                    switch (player.Realm)
                    {
                        case eRealm.Albion:
                        {
                            items = HouseTemplateMgr.IndoorVaultShopItemsAlb;
                            break;
                        }
                        case eRealm.Hibernia:
                        {
                            items = HouseTemplateMgr.IndoorVaultShopItemsHib;
                            break;
                        }
                        case eRealm.Midgard:
                        {
                            items = HouseTemplateMgr.IndoorVaultShopItemsMid;
                            break;
                        }
                        default:
                        {
                            items = HouseTemplateMgr.IndoorVaultShopItems;
                            break;
                        }
                    }

                    break;
                }
                case eMerchantWindowType.HousingDeedMenu:
                {
                    items = new MerchantTradeItems(GameServer.ServerRules.GetLotMarkerListName(player.CurrentRegionID));
                    break;
                }
            }

            if (items != null)
                GameMerchant.OnPlayerBuy(player, slot, count, items);
        }

        /// <summary>
        /// Get a housing hookpoint NPC
        /// </summary>
        /// <param name="house"></param>
        /// <param name="templateID"></param>
        /// <param name="heading"></param>
        /// <param name="index"></param>
        /// <returns></returns>
        public virtual GameNPC PlaceHousingNPC(DOL.GS.Housing.House house, DbItemTemplate item, IPoint3D location, ushort heading)
        {
            NpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(item.Bonus);

            try
            {
                string defaultClassType = ServerProperties.Properties.GAMENPC_DEFAULT_CLASSTYPE;

                if (npcTemplate == null || string.IsNullOrEmpty(npcTemplate.ClassType))
                {
                    if (log.IsWarnEnabled)
                        log.Warn("[Housing] null classtype in hookpoint attachment, using GAMENPC_DEFAULT_CLASSTYPE instead");
                }
                else
                {
                    defaultClassType = npcTemplate.ClassType;
                }

                var npc = (GameNPC)Assembly.GetAssembly(typeof(GameServer)).CreateInstance(defaultClassType, false);
                if (npc == null)
                {
                    foreach (Assembly asm in ScriptMgr.Scripts)
                    {
                        npc = (GameNPC)asm.CreateInstance(defaultClassType, false);
                        if (npc != null) break;
                    }
                }

                if (npc == null)
                {
                    if (log.IsErrorEnabled)
                        log.Error("[Housing] Can't create instance of type: " + defaultClassType);

                    return null;
                }

                npc.Model = 0;

                if (npcTemplate != null)
                {
                    npc.LoadTemplate(npcTemplate);
                }
                else
                {
                    npc.Size = 50;
                    npc.Level = 50;
                    npc.GuildName = "No Template Found";
                }

                if (npc.Model == 0)
                {
                    // defaults if templates are missing
                    if (house.Realm == eRealm.Albion)
                    {
                        npc.Model = (ushort)Util.Random(7, 8);
                    }
                    else if (house.Realm == eRealm.Midgard)
                    {
                        npc.Model = (ushort)Util.Random(160, 161);
                    }
                    else
                    {
                        npc.Model = (ushort)Util.Random(309, 310);
                    }
                }

                // always set the npc realm to the house model realm
                npc.Realm = house.Realm;

                npc.Name = item.Name;
                npc.CurrentHouse = house;
                npc.InHouse = true;
                npc.OwnerID = item.Id_nb;
                npc.X = location.X;
                npc.Y = location.Y;
                npc.Z = location.Z;
                npc.Heading = heading;
                npc.CurrentRegionID = house.RegionID;
                if ((npc.Flags & GameNPC.eFlags.PEACE) == 0)
                {
                    npc.Flags ^= GameNPC.eFlags.PEACE;
                }
                npc.AddToWorld();
                return npc;
            }
            catch (Exception ex)
            {
                if (log.IsErrorEnabled)
                    log.Error("Error filling housing hookpoint using npc template ID " + item.Bonus, ex);
            }

            return null;
        }


        public virtual GameStaticItem PlaceHousingInteriorItem(DOL.GS.Housing.House house, DbItemTemplate item, IPoint3D location, ushort heading)
        {
            GameStaticItem hookpointObject = new GameStaticItem();
            hookpointObject.CurrentHouse = house;
            hookpointObject.InHouse = true;
            hookpointObject.OwnerID = item.Id_nb;
            hookpointObject.X = location.X;
            hookpointObject.Y = location.Y;
            hookpointObject.Z = location.Z;
            hookpointObject.Heading = heading;
            hookpointObject.CurrentRegionID = house.RegionID;
            hookpointObject.Name = item.Name;
            hookpointObject.Model = (ushort)item.Model;
            hookpointObject.AddToWorld();

            return hookpointObject;
        }

        /// <summary>
        /// This creates the housing consignment merchant attached to a house.
        /// You can override this to create your own consignment merchant derived from the standard merchant
        /// </summary>
        /// <returns></returns>
        public virtual GameConsignmentMerchant CreateHousingConsignmentMerchant(House house)
        {
            var m = new GameConsignmentMerchant();
            m.Name = "Consignment Merchant";
            return m;
        }

        /// <summary>
        /// Standard Rules For Player Level UP
        /// </summary>
        /// <param name="player"></param>
        /// <param name="previousLevel"></param>
        public virtual void OnPlayerLevelUp(GamePlayer player, int previousLevel)
        {
        }
        #region MessageToLiving
        /// <summary>
        /// Send system text message to system window
        /// </summary>
        /// <param name="living"></param>
        /// <param name="message"></param>
        public virtual void MessageToLiving(GameLiving living, string message)
        {
            MessageToLiving(living, message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        /// <summary>
        /// Send custom text message to system window
        /// </summary>
        /// <param name="living"></param>
        /// <param name="message"></param>
        /// <param name="type"></param>
        public virtual void MessageToLiving(GameLiving living, string message, eChatType type)
        {
            MessageToLiving(living, message, type, eChatLoc.CL_SystemWindow);
        }
        /// <summary>
        /// Send custom text message to GameLiving
        /// </summary>
        /// <param name="living"></param>
        /// <param name="message"></param>
        /// <param name="type"></param>
        /// <param name="loc"></param>
        public virtual void MessageToLiving(GameLiving living, string message, eChatType type, eChatLoc loc)
        {
            if (living is GamePlayer)
                ((GamePlayer)living).Out.SendMessage(message, type, loc);
        }
        #endregion

        /// <summary>
        /// Tries to generate enemy frontier ROG loot with 3% chance when player kills NPC in enemy frontier zone
        /// </summary>
        protected virtual void TryGenerateEnemyFrontierROG(GameNPC killedNpc, GameObject killer, SortedSet<ItemOwnerTotalDamagePair> itemOwners, List<GamePlayer> playersInRadius)
        {
            // Only process if killer is a player (or pet with player owner)
            GamePlayer killerPlayer = killer as GamePlayer;
            if (killerPlayer == null && killer is GameNPC npcKiller && npcKiller.Brain is IControlledBrain petBrain)
                killerPlayer = petBrain.GetPlayerOwner();

            if (killerPlayer == null)
                return;

            // Check if player is in a frontier zone
            if (!killerPlayer.CurrentRegion.IsFrontier)
                return;

            bool isInEnemyFrontier = false;
            switch (killerPlayer.Realm)
            {
                case eRealm.Albion:
                    isInEnemyFrontier = MidgardIDs.Contains(killerPlayer.CurrentRegionID) || HiberniaIDs.Contains(killerPlayer.CurrentRegionID);
                    break;
                case eRealm.Midgard:
                    isInEnemyFrontier = AlbionIDs.Contains(killerPlayer.CurrentRegionID) || HiberniaIDs.Contains(killerPlayer.CurrentRegionID);
                    break;
                case eRealm.Hibernia:
                    isInEnemyFrontier = AlbionIDs.Contains(killerPlayer.CurrentRegionID) || MidgardIDs.Contains(killerPlayer.CurrentRegionID);
                    break;
            }

            if (!isInEnemyFrontier)
                return;

            // 3% chance to generate ROG loot
            if (!Util.Chance(3))
                return;

            // Generate enemy frontier ROG item
            GeneratedUniqueItem rogItem = AtlasROGManager.GenerateEnemyFrontierROG(killerPlayer.Realm, (eCharacterClass)killerPlayer.CharacterClass.ID, killedNpc.Level, killerPlayer);
            
            // Create inventory item and world item
            DbInventoryItem invItem = GameInventoryItem.Create<DbItemUnique>(rogItem);
            invItem.IsROG = true;

            WorldInventoryItem worldItem = new WorldInventoryItem(invItem)
            {
                X = killedNpc.X,
                Y = killedNpc.Y,
                Z = killedNpc.Z,
                Heading = killedNpc.Heading,
                CurrentRegion = killedNpc.CurrentRegion
            };

            // Add to world and set owners
            worldItem.AddToWorld();
            foreach (ItemOwnerTotalDamagePair itemOwner in itemOwners)
            {
                worldItem.AddOwner(itemOwner.Owner);
                if (worldItem.TryAutoPickUp(itemOwner.Owner) is not TryPickUpResult.DoesNotWant)
                    break;
            }

            // Notify nearby players
            foreach (GamePlayer player in playersInRadius)
            {
                player.Out.SendMessage(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameNPC.DropLoot.Drops", 
                    killedNpc.GetName(0, true, player.Client.Account.Language, killedNpc), invItem.Name)), eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
