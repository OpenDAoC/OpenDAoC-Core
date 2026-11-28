using Blackthorn.GS;
using BlackthornLauncher;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.ServerProperties;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Keeps
{
    public class GuardLord : GameKeepGuard
    {
        private static new readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private eRealm m_lastRealm = eRealm.None;
        private long m_lastSpawnTime = 0;

        public override bool IsNamed
        {
            get => CurrentZone is { ID: OldThidranki.ZoneId };
            set { }
        }

        public override string GetFirstKillTrackingKey(GamePlayer player)
        {
            if (!IsNamed)
                return base.GetFirstKillTrackingKey(player);

            // Treat each Thidranki lord respawn as a new named encounter so the
            // named XP bonus is awarded on every lord kill.
            return $"{Name}@{InternalID}@{LastKilledTime}";
        }

        public override double MaxHealthScalingFactor => 3.0 * RelicMgr.GetGuardHealthMultiplier(this);

        public override double GetArmorAbsorb(eArmorSlot slot)
        {
            return base.GetArmorAbsorb(slot) + 0.05;
        }

        protected override void SetAggression()
        {
            SetAggression(99, 300);
        }

        public override int RespawnInterval { get => 1; set => base.RespawnInterval = value; }

        /// <summary>
        /// Old Thidranki is zone 299; databases that never ran tools/thidranki-zone299 still have it as zone 5.
        /// </summary>
        private bool IsThidrankiLord => CurrentZone is { ID: OldThidranki.ZoneId or 5 };

        /// <summary>
        /// True while the keep was taken (the lord respawned) less than lord_rp_worth_seconds ago.
        /// </summary>
        private bool WasRecentlyTaken => (GameLoop.GameLoopTime - m_lastSpawnTime) / 1000L < Properties.LORD_RP_WORTH_SECONDS;

        /// <summary>
        /// A Thidranki lord killed again within lord_rp_worth_seconds of the last capture pays nothing:
        /// no kill XP, orb, participation, task or capture credit.
        /// </summary>
        private bool WithholdsThidrankiRewards => IsThidrankiLord && WasRecentlyTaken;

        public override bool CanDropLoot => !WithholdsThidrankiRewards && base.CanDropLoot;

        /// <summary>
        /// The Thidranki lord holds its spot: it never chases, roams or walks home.
        /// </summary>
        protected override void SetSpeed()
        {
            base.SetSpeed();

            if (IsThidrankiLord)
                MaxSpeedBase = 0;
        }
        public override int RealmPointsValue
        {
            get
            {
                // PvE Lords drop stacks of dreaded seals instead of giving RP directly
                if (Realm == eRealm.None && GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvE)
                    return 0;

                long duration = (GameLoop.GameLoopTime - m_lastSpawnTime) / 1000L;

                if (duration < Properties.LORD_RP_WORTH_SECONDS)
                {
                    return 0;
                }

                if (Component == null || Component.Keep == null)
                {
                    return 5000;
                }
                else
                {
                    return Component.Keep.RealmPointsValue();
                }
            }
        }

        public override int BountyPointsValue
        {
            get
            {
                // PvE Lords drop stacks of dreaded seals instead of giving RP directly
                if (Realm == eRealm.None && GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvE)
                    return 0;

                long duration = (GameLoop.GameLoopTime - m_lastSpawnTime) / 1000L;
                if (duration < Properties.LORD_RP_WORTH_SECONDS)
                {
                    return 0;
                }

                if (Component != null && Component.Keep != null)
                {
                    return Component.Keep.BountyPointsValue();
                }

                return base.BountyPointsValue;
            }
        }

        protected override bool ReceiveGuardItem(GameLiving source, DbInventoryItem item)
        {
            if (FrontierResourceStore.IsResource(item))
                return base.ReceiveGuardItem(source, item);

            if (KeepReforgeService.IsEnabled
                && source is BTPlayer depositPlayer
                && KeepReforgeAppearanceService.GetDepositKind(item) is not EExtractionKind.None
                && Component?.Keep != null)
            {
                KeepReforgeAppearanceService.TryDeposit(depositPlayer, Component.Keep, item, out string depositMessage);
                SayTo(depositPlayer, depositMessage);
                return true;
            }

            if (KeepReforgeService.IsEnabled
                && source is BTPlayer reforgePlayer
                && item is GameInventoryItem reforgeItem
                && item.Template != null
                && item.Template.DropsInGame
                && KeepReforgeService.IsEligibleItem(item, out _))
            {
                DbKeepReforgeOrder order = KeepReforgeService.CreateDraftFromTurnIn(reforgePlayer, this, reforgeItem, out string reforgeError);
                if (order != null)
                {
                    SayTo(reforgePlayer, $"I have taken {order.ItemName} into the keep forge. Open the Keep Reforge window to add resources, find a {CraftingMgr.GetSkillFriendlyName((eCraftingSkill)order.RequiredCraftSkill)} to begin the work, then choose the final stats after the reforge completes.");
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(reforgeError))
                {
                    SayTo(reforgePlayer, reforgeError);
                    return true;
                }
            }

            return base.ReceiveGuardItem(source, item);
        }
        public override long ExperienceValue
        {
            get
            {
                long duration = (GameLoop.GameLoopTime - m_lastSpawnTime) / 1000L;
                if (duration < Properties.LORD_RP_WORTH_SECONDS)
                {
                    return 0;
                }

                if (Component != null && Component.Keep != null)
                {
                    return Component.Keep.ExperiencePointsValue();
                }

                return base.ExperienceValue;
            }
        }

        public override double ExceedXPCapAmount
        {
            get
            {
                if (Component != null && Component.Keep != null)
                {
                    return Component.Keep.ExceedXPCapAmount();
                }

                return base.ExceedXPCapAmount;
            }
        }

        public override long MoneyValue
        {
            get
            {
                long duration = (GameLoop.GameLoopTime - m_lastSpawnTime) / 1000L;
                if (duration < Properties.LORD_RP_WORTH_SECONDS)
                {
                    return 0;
                }

                if (Component != null && Component.Keep != null)
                {
                    return Component.Keep.MoneyValue();
                }

                return base.MoneyValue;
            }
        }

        /// <summary>
        /// Keep lords are narcissitic; they don't assist themselves or anyone else
        /// </summary>
        /// <param name="lord"></param>
        /// <returns>Whether or not we are responding</returns>
        public override bool AssistLord(GuardLord lord)
        {
            return false;
        }

        /// <summary>
        /// When Lord dies, we update Area Mgr to call the various functions we need
        /// And update the player stats
        /// </summary>
        /// <param name="killer">The killer object</param>
        public override void Die(GameObject killer)
        {
            m_lastRealm = eRealm.None;
            eRealm previousKeepRealm = Component?.Keep?.Realm ?? Realm;

            if (Properties.LOG_KEEP_CAPTURES)
            {
                try
                {
                    if (this.Component != null)
                    {
                        Database.DbKeepCaptureLog keeplog = new Database.DbKeepCaptureLog();
                        keeplog.KeepName = Component.Keep.Name;

                        if (Component.Keep is GameKeep)
                            keeplog.KeepType = "Keep";
                        else
                            keeplog.KeepType = "Tower";

                        keeplog.NumEnemies = GetEnemyCountInArea();
                        keeplog.RPReward = RealmPointsValue;
                        keeplog.BPReward = BountyPointsValue;
                        keeplog.XPReward = ExperienceValue;
                        keeplog.MoneyReward = MoneyValue;

                        if (Component.Keep.StartCombatTick > 0)
                        {
                            keeplog.CombatTime = (int)((Component.Keep.CurrentRegion.Time - Component.Keep.StartCombatTick) / 1000 / 60);
                        }

                        keeplog.CapturedBy = GlobalConstants.RealmToName(killer.Realm);

                        string listRPGainers = string.Empty;

                        lock (XpGainersLock)
                        {
                            foreach (var pair in XPGainers)
                                listRPGainers += pair.Key.Name + ";";
                        }

                        keeplog.RPGainerList = listRPGainers.TrimEnd(';');

                        GameServer.Database.AddObject(keeplog);
                    }
                    else
                    {
                        log.Error("Component null for Guard Lord " + Name);
                    }
                }
                catch (System.Exception ex)
                {
                    log.Error("KeepCaptureLog Exception", ex);
                }
            }
            
            // Get all allied players within 1000 units for rewards
            var alliedPlayersInRange = GetPlayersInRadius(2000)
                .Where(p => p is BTPlayer btPlayer &&
                           (p.Realm == killer.Realm ||
                            (killer.Realm != eRealm.None && p.Realm != eRealm.None && p.Realm != this.Realm)))
                .Cast<BTPlayer>()
                .ToList();

            bool withholdRewards = WithholdsThidrankiRewards;

            if (withholdRewards)
            {
                foreach (var player in alliedPlayersInRange)
                    player.Out.SendMessage("This keep was taken too recently. Its lord gives no reward.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                alliedPlayersInRange = new List<BTPlayer>();
            }

            if(CurrentZone is {ID: OldThidranki.ZoneId})
                foreach (var player in alliedPlayersInRange)
                {
                    ThidrankiParticipationService.PlayerKillsLord(player); //register participation
                }
            else if (CurrentZone.IsRvR && !CurrentZone.IsBG)
                foreach (var player in alliedPlayersInRange)
                {
                    FrontierParticipationService.PlayerKillsLord(player); //register participation
                }

            if (CurrentRegion.IsFrontier || CurrentRegion.IsRvR)
            {
                int lordKillXpMobCount = CurrentZone is { ID: OldThidranki.ZoneId }
                    ? ServerProperties.Properties.LORD_THIDRANKI_KILL_XP_MOB_COUNT
                    : ServerProperties.Properties.LORD_KILL_XP_MOB_COUNT;

                foreach (var player in alliedPlayersInRange)
                {
                    // Lord kill XP reward based on yellow con mob kills
                    long awardXP = GameServer.ServerRules.GetExperienceForLiving(player.Level) * lordKillXpMobCount;
                    player.GainExperience(eXPSource.Keep, awardXP, false);
                }
            }

            // Handle taskmaster quest rewards for allied players in range
            var killArg = new EnemyKilledEventArgs(this);
            TaskmasterService.HandleLordKilledInArea(killArg, alliedPlayersInRange);


            var realmObjectives = RealmWideTask.GetRealmObjectives(killer.Realm);
            if (RealmWideTaskManager.ZoneIds.Contains(killer.CurrentZone.ID))
            {
                foreach (var obj in realmObjectives)
                {
                    if (obj.ObjectiveType == RealmObjectiveType.KillGuards)
                    {
                        obj.RealmCurrentCount = obj.TargetCount;
                        log.Info($"Lord killed - Set killguard obj to {obj.RealmCurrentCount}/{obj.TargetCount}");

                    }
                }
            }

            base.Die(killer);

            if (Component != null )
            {
                GameServer.ServerRules.ResetKeep(this, killer);
            }
            GamePlayer killerPlayer = killer as GamePlayer;

            if (killerPlayer == null)
            {
                if (killer is GameNPC npcKiller && npcKiller.Brain is IControlledBrain controlledBrain)
                    killerPlayer = controlledBrain.GetPlayerOwner();
                else if (killer is GameSiegeWeapon siegeKiller)
                    killerPlayer = siegeKiller.Owner;
            }

            GameEventMgr.Notify(KeepEvent.KeepTaken, killerPlayer, new KeepEventArgs(Component.Keep));

            NotifyCaptureQuestGoals(killer, previousKeepRealm, alliedPlayersInRange);
        }

        /// <summary>
        /// Credits the keep capture to every player of the capturing realm who was in range of the
        /// lord, the same population that already earns the capture experience and participation.
        /// </summary>
        private void NotifyCaptureQuestGoals(GameObject killer, eRealm previousKeepRealm, ICollection<BTPlayer> alliedPlayersInRange)
        {
            AbstractGameKeep keep = Component?.Keep;
            if (keep == null || killer == null)
                return;

            KeepCapturedEventArgs captureArgs = new(keep, previousKeepRealm, killer.Realm);

            // Towers change hands too often to be worth standing, and battlegrounds sit outside the
            // realm war the standing measures. This matches what a successful defence pays out.
            bool paysRealmStanding = keep is GameKeep && !KeepSiegeService.IsBattlegroundKeep(keep);

            foreach (BTPlayer player in alliedPlayersInRange)
            {
                if (player.Realm != killer.Realm)
                    continue;

                player.OnDoAction(EPlayerAction.CaptureKeep, captureArgs);

                if (paysRealmStanding)
                    RealmStandingService.AwardSource(player, EStandingSource.KeepCapture);
            }

            RvrObjectives.OnKeepCaptured(keep: keep, capturingRealm: killer.Realm, players: alliedPlayersInRange);
        }

        /// <summary>
        /// When we interact with lord, we display all possible options
        /// </summary>
        /// <param name="player">The player object</param>
        /// <returns></returns>
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (Component == null)
                return false;

            if (InCombat || Component.Keep.InCombat)
            {
                player.Out.SendMessage("You can't talk to the lord while under siege.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            ClearChat(player);


            string message = "";
            bool hasOptions = false;

            if (ExposedKeepService.Instance.IsExposed(Component.Keep, player.Realm))
            {
                message += "This keep is Exposed.\n";
                hasOptions = true;
            }

            AbstractGameKeep keep = Component.Keep;

            if (FrontierResourceStore.IsStorageKeep(keep) && keep.Realm == player.Realm)
            {
                message += $"This keep holds {SupplyStore.GetKeepTotal(keep)}/{SupplyStore.GetKeepCapacity()} supplies and {FrontierResourceStore.GetKeepTotal(keep)}/{FrontierResourceStore.GetKeepCapacity()} reforging resources.\n";

                GameSupplyCamp camp = SupplyStore.GetOwnedLinkedCamp(keep, keep.Realm);

                if (camp != null)
                    message += $"Its supply camp holds {SupplyStore.GetCampTotal(camp)}/{SupplyStore.GetCampCapacity()} supplies.\n";

                hasOptions = true;
            }

            if (GameServer.ServerRules.IsAllowedToClaim(player, CurrentRegion))
            {
                message += "Would you like to [Claim Keep] now? Or maybe [Release Keep]?";
                hasOptions = true;
            }

            if (CanManageReforgeAccess(player))
            {
                if (hasOptions)
                    message += "\n\n";

                message += $"Stored resources may be used for reforges by: [Reforge Access: {FrontierResourceStore.GetReforgeAccess(keep)}]";
                hasOptions = true;
            }

            // Check if player has RvR skulls to turn in
            if (GameServer.ServerRules.IsSameRealm(this, player, true))
            {
                if (KeepReforgeService.IsEnabled)
                {
                    if (hasOptions)
                        message += "\n\n";

                    message += "You can open the [Keep Reforge] board to place an item, deposit materials, or start a public order.";

                    if (KeepReforgeAppearanceService.HasBonus(player))
                        message += " Hand me an extracted skin or a glow pattern and this keep's forge will keep it for your repertoire.";

                    hasOptions = true;
                }

                var skulls = player.Inventory.AllItems.Where(item => 
                    item != null && 
                    (item.Id_nb.StartsWith("rvr_skull_") || 
                     item.Template.Id_nb.StartsWith("rvr_player_skull_"))).ToList();

                if (skulls.Count > 0)
                {
                    if (hasOptions)
                        message += "\n\n";
                    
                    message += $"You can also [turn in skull] for rewards. You have {skulls.Count} skull(s) to turn in.";
                    hasOptions = true;
                }
            }
            if (hasOptions)
            {
                player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
            }

            return true;
        }

        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                TetherRange = 300;

                if (IsThidrankiLord)
                    MaxSpeedBase = 0;

                m_lastRealm = Realm;
                m_lastSpawnTime = GameLoop.GameLoopTime;
                
                // Register for item receive events
                GameEventMgr.AddHandler(this, GameLivingEvent.ReceiveItem, new DOLEventHandler(OnReceiveItem));
                
                return true;
            }

            return false;
        }

        public override void ReturnToSpawnPoint(short speed)
        {
            if (IsAlive)
            {
                Health = MaxHealth;

                foreach (ECSGameEffect effect in effectListComponent.GetEffects())
                    if (effect.SpellHandler?.Spell.IsHarmful == true)
                        effect.End();
            }

            base.ReturnToSpawnPoint(speed);
        }

        public override bool RemoveFromWorld()
        {
            // Unregister events when removing from world
            GameEventMgr.RemoveHandler(this, GameLivingEvent.ReceiveItem, new DOLEventHandler(OnReceiveItem));
            
            return base.RemoveFromWorld();
        }

        /// <summary>
        /// Attackers (and pet owners) must be within this distance of the lord to damage it.
        /// The lord brain keeps anyone inside it as a valid target so it always fights back.
        /// </summary>
        public int VulnerableRange => Component?.Keep is GameKeep ? 400 : 300;

        /// <summary>
        /// From a great distance, damage does not harm lord
        /// </summary>
        /// <param name="source">The source of the damage</param>
        /// <param name="damageType">The type of the damage</param>
        /// <param name="damageAmount">The amount of the damage</param>
        /// <param name="criticalAmount">The critical hit amount of damage</param>
        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            int distance = VulnerableRange;

            // check to make sure pets and pet casters are in range
            GamePlayer attacker = null;
            if (source is GamePlayer)
            {
                attacker = source as GamePlayer;
            }
            else if (source is GameNPC && (source as GameNPC).Brain != null && (source as GameNPC).Brain is IControlledBrain && (((source as GameNPC).Brain as IControlledBrain).Owner) is GamePlayer)
            {
                attacker = ((source as GameNPC).Brain as IControlledBrain).Owner as GamePlayer;
            }
            if ((attacker != null && IsWithinRadius(attacker, distance) == false) || IsWithinRadius(source, distance) == false)
            {
                attacker?.Out.SendMessage(this.Name + " is immune to damage from this range", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    return;
            }
            if (attacker != null && Component != null && Component.Keep != null && IsAlive && !GameServer.ServerRules.IsSameRealm(this, attacker, true))
            {
                if (Realm == m_lastRealm && m_lastRealm != eRealm.None)
                {
                    Component.Keep.RecordCombatDamage(this, damageAmount, criticalAmount); // light up the keep/tower
                }
            }
          
            base.TakeDamage(source, damageType, damageAmount, criticalAmount);
        }

        public override void OnAttackedByEnemy(AttackData ad)
        {
            if (ad?.Attacker is GameLiving attacker &&
                ad.AttackType == AttackData.eAttackType.Ranged &&
                Inventory?.GetItem(eInventorySlot.DistanceWeapon) != null &&
                !IsWithinRadius(attacker, MeleeAttackRange) &&
                (ActiveWeaponSlot != eActiveWeaponSlot.Distance || TargetObject != attacker || !attackComponent.AttackState))
            {
                StartAttackWithRangedWeapon(attacker);
            }

            base.OnAttackedByEnemy(ad);
        }

        /// <summary>
        /// Event handler for when the Keep Lord receives an item from a player
        /// </summary>
        private void OnReceiveItem(DOLEvent e, object sender, EventArgs args)
        {
            if (!(args is ReceiveItemEventArgs receiveArgs))
                return;

            if (!(receiveArgs.Source is GamePlayer player))
                return;

            var item = receiveArgs.Item;
            
            // Check if it's an RvR skull
            if (item.Id_nb.StartsWith("rvr_skull_") || item.Template.Id_nb.StartsWith("rvr_player_skull_"))
            {
                // Process skull turn-in
                ProcessSkullTurnIn(player, (GameInventoryItem)item);
            }
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (InCombat) return false;
            if (Component == null) return false;
            if (!base.WhisperReceive(source, str)) return false;
            if (!(source is GamePlayer)) return false;
            BTPlayer player = (BTPlayer)source;

            if (str.Equals("Keep Reforge", StringComparison.OrdinalIgnoreCase))
            {
                if (!KeepReforgeService.IsEnabled)
                {
                    player.Out.SendMessage("Keep reforging is not enabled.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    return true;
                }

                if (!GameServer.ServerRules.IsSameRealm(this, player, true))
                {
                    player.Out.SendMessage("This keep lord will not reforge items for your realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }

                OpenKeepReforgeWindow(player);
                return true;
            }

            // Check if player is trying to turn in a skull (handle this first, before checking claim permissions)
            if (str.StartsWith("turn in skull", StringComparison.OrdinalIgnoreCase))
            {
                // For skull turn-in, only check if same realm
                if (!GameServer.ServerRules.IsSameRealm(this, player, true))
                {
                    player.Out.SendMessage("This keep lord will not accept skulls from you.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }

                // Look for RvR skulls in player's inventory
                var skulls = player.Inventory.AllItems.Where(item =>
                    item != null &&
                    (item.Id_nb.StartsWith("rvr_player_skull_") ||
                     item.Template.Id_nb.StartsWith("rvr_player_skull_") ||
                     item.Id_nb.StartsWith("rvr_skull_") ||
                     item.Template.Id_nb.StartsWith("rvr_skull_"))).ToList();

                if (skulls.Count == 0)
                {
                    player.Out.SendMessage("You don't have any skulls to turn in.",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }

                // Turn in the first skull found
                var skull = skulls.First();
                
                // DON'T remove skull here - let the handler do it!
                // Process the skull turn-in directly
                ProcessSkullTurnIn(player, (GameInventoryItem)skull);
                
                return true;
            }

            // For keep management commands, check both realm and claim permissions
            if (!GameServer.ServerRules.IsSameRealm(this, player, true) || !GameServer.ServerRules.IsAllowedToClaim(player, CurrentRegion))
            {
                return false;
            }

            if (str.StartsWith("Reforge Access", StringComparison.OrdinalIgnoreCase))
            {
                if (CanManageReforgeAccess(player))
                {
                    ReforgeAccessLevel next = FrontierResourceStore.GetReforgeAccess(Component.Keep) switch
                    {
                        ReforgeAccessLevel.Nobody => ReforgeAccessLevel.Guild,
                        ReforgeAccessLevel.Guild => ReforgeAccessLevel.Public,
                        _ => ReforgeAccessLevel.Nobody,
                    };

                    FrontierResourceStore.SetReforgeAccess(Component.Keep, next);
                    player.Out.SendMessage($"Reforge access to {Component.Keep.Name}'s stored resources is now {next}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                return true;
            }

            byte flag = 0;
            switch (str)
            {
                case "Claim Keep":
                    {
                        if (PlayerMgr.IsAllowedToInteract(player, Component.Keep, eInteractType.Claim))
                        {
                            player.Out.SendDialogBox(eDialogCode.KeepClaim, (ushort)player.ObjectID, 0, 0, 0, eDialogType.YesNo, false, "Do you wish to claim\n" + Component.Keep.Name + "?");
                            return true;
                        }
                        break;
                    }
                case "Release Keep":
                    {
                        if (PlayerMgr.IsAllowedToInteract(player, Component.Keep, eInteractType.Release))
                        {
                            flag += 4;
                        }
                        break;
                    }
            }
            if (flag > 0)
                player.Out.SendKeepClaim(Component.Keep, flag);

            return true;
        }

        private bool CanManageReforgeAccess(GamePlayer player)
        {
            AbstractGameKeep keep = Component?.Keep;

            return FrontierResourceStore.IsStorageKeep(keep)
                && keep.Guild != null
                && GameServer.ServerRules.IsSameRealm(this, player, true)
                && GameServer.ServerRules.IsAllowedToClaim(player, CurrentRegion)
                && PlayerMgr.IsAllowedToInteract(player, keep, eInteractType.Release);
        }

        private void OpenKeepReforgeWindow(GamePlayer player)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            WebSocketMessageDto_OpenWindow dto = new()
            {
                WindowName = "KeepReforge",
                Scale = 100,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto);
        }

        /// <summary>
        /// Process skull turn-in from player
        /// </summary>
        private void ProcessSkullTurnIn(GamePlayer player, GameInventoryItem skull)
        {
            // Use the centralized handler - it handles everything including skull removal
            if (KeepLordSkullRewardHandler.HandleSkullTurnIn(player, this, skull))
            {
                // Handler was successful - send additional success message
                player.Out.SendMessage($"The keep lord gratefully accepts the skull and rewards you for your valor!",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                // Handler failed - skull wasn't removed, so we can just send error message
                player.Out.SendMessage("Failed to turn in skull. Please try again.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        protected override ICharacterClass GetClass()
        {
            if (ModelRealm == eRealm.Albion) return new ClassArmsman();
            else if (ModelRealm == eRealm.Midgard) return new ClassWarrior();
            else if (ModelRealm == eRealm.Hibernia) return new ClassHero();
            return new DefaultCharacterClass();
        }

        protected override void SetBlockEvadeParryChance()
        {
            base.SetBlockEvadeParryChance();

            BlockChance = 15;
            ParryChance = 15;

            if (ModelRealm != eRealm.Albion)
            {
                EvadeChance = 10;
                ParryChance = 5;
            }
        }

        protected override KeepGuardBrain GetBrain() => new LordBrain();

        public override void SetStats(DbMob dbMob = null)
        {
            Strength = (short) Math.Max(1, Properties.LORD_AUTOSET_STR_BASE + Level * Properties.LORD_AUTOSET_STR_MULTIPLIER);
            Constitution = (short) Math.Max(1, Properties.LORD_AUTOSET_CON_BASE + Level * Properties.LORD_AUTOSET_CON_MULTIPLIER);
            Dexterity = (short) Math.Max(1, Properties.LORD_AUTOSET_DEX_BASE + Level * Properties.LORD_AUTOSET_DEX_MULTIPLIER);
            Quickness = (short) Math.Max(1, Properties.LORD_AUTOSET_QUI_BASE + Level * Properties.LORD_AUTOSET_QUI_MULTIPLIER);
            Intelligence = (short) Math.Max(1, Properties.LORD_AUTOSET_INT_BASE + Level * Properties.LORD_AUTOSET_INT_MULTIPLIER);
        }

        protected override void SetRespawnTime()
        {
            if (Component != null)
            {
                RespawnInterval = Component.Keep.LordRespawnTime;
            }
            else
            {
                if (GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvE
                    || GameServer.Instance.Configuration.ServerType == EGameServerType.GST_PvP)
                {
                    // In PvE & PvP servers, lords are really just mobs farmed for seals.
                    int iVariance = 1000 * Math.Abs(Properties.GUARD_RESPAWN_VARIANCE);
                    int iRespawn = 60 * ((Math.Abs(Properties.GUARD_RESPAWN) * 1000) +
                        (Util.Random(-iVariance, iVariance)));

                    RespawnInterval = (iRespawn > 1000) ? iRespawn : 1000; // Make sure we don't end up with an impossibly low respawn interval.
                }
                else
                    RespawnInterval = 10000; // 10 seconds
            }
        }

        private static string GetKeepShortName(string KeepName)
        {
            string ShortName;
            if (KeepName.StartsWith("Caer"))//Albion
            {
                ShortName = KeepName.Substring(5);
            }
            else if (KeepName.StartsWith("Fort"))
            {
                ShortName = KeepName.Substring(5);
            }
            else if (KeepName.StartsWith("Dun"))//Hibernia
            {
                if (KeepName == "Dun nGed")
                {
                    ShortName = "Ged";
                }
                else if (KeepName == "Dun da Behn")
                {
                    ShortName = "Behn";
                }
                else
                {
                    ShortName = KeepName.Substring(4);
                }
            }
            else if (KeepName.StartsWith("Castle"))// Albion Relic
            {
                ShortName = KeepName.Substring(7);
            }
            else//Midgard
            {
                if (KeepName.Contains(" "))
                    ShortName = KeepName.Substring(0, KeepName.IndexOf(" ", 0));
                else
                    ShortName = KeepName;
            }
            return ShortName;
        }

        protected override void SetName()
        {
            if (Component == null && CurrentZone != null)
            {
                Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Commander", CurrentZone.Description);
                return;
            }
            else if (IsTowerGuard)
            {
                Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.TowerCaptain");
                return;
            }

            switch (ModelRealm)
            {
                case eRealm.None:
                case eRealm.Albion:
                    if (Gender == eGender.Male)
                        Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Lord", GetKeepShortName(Component.Keep.Name));
                    else Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Lady", GetKeepShortName(Component.Keep.Name));
                    break;
                case eRealm.Midgard:
                    Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Jarl", GetKeepShortName(Component.Keep.Name));
                    break;
                case eRealm.Hibernia:
                    if (Gender == eGender.Male)
                        Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Chieftain", GetKeepShortName(Component.Keep.Name));
                    else Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Chieftess", GetKeepShortName(Component.Keep.Name));
                    break;
            }

            if (Realm == eRealm.None)
            {
                Name = LanguageMgr.GetTranslation(Properties.SERV_LANGUAGE, "SetGuardName.Renegade", Name);
            }
        }
    }
}
