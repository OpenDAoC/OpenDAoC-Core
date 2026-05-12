using Blackthorn.GS;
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
    public class MonsterSlayingReward
    {
        public string Id_nb
        {
            get;
            set;
        }
        public int PointCost
        {
            get;
            set;
        }
        public int MinimumLevel
        {
            get;
            set;
        } = 1;
        public int MinCount
        {
            get;
            set;
        } = 1;
        public int MaxCount
        {
            get;
            set;
        } = 1;
        public eRealm Realm
        {
            get;
            set;
        } = eRealm.None;
    }
    public class GuardLord : GameKeepGuard
    {
        private static new readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private eRealm m_lastRealm = eRealm.None;
        private long m_lastSpawnTime = 0;

  

        public override double GetArmorAbsorb(eArmorSlot slot)
        {
            return base.GetArmorAbsorb(slot) + 0.05;
        }

        public override int MaxHealth => base.MaxHealth * 3;

        public override int RespawnInterval { get => 1; set => base.RespawnInterval = value; }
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

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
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
                    SayTo(reforgePlayer, $"I have taken {order.ItemName} into the keep forge. Open the Keep Reforge window to choose a new pattern, gather {order.RequiredMaterialName}, and find a {CraftingMgr.GetSkillFriendlyName((eCraftingSkill)order.RequiredCraftSkill)} to begin the work.");
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(reforgeError))
                {
                    SayTo(reforgePlayer, reforgeError);
                    return true;
                }
            }

            if (item.Template != null && !item.Template.DropsInGame)
            {
                BTPlayer player = source as BTPlayer;
                SayTo(source as GamePlayer, $"Thank you for handing in {item.Name}! I have handed you a small reward of 5 Frontier Slaying Points!");
                player.Inventory.RemoveItem(item);
                player.Settings.FrontierMonsterSlayingPoints += 5;

            }
            return base.ReceiveItem(source, item);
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

            if(CurrentZone is {ID: 299})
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
                foreach (var player in alliedPlayersInRange)
                {
                    // Lord kill XP reward based on yellow con mob kills
                    long awardXP = GameServer.ServerRules.GetExperienceForLiving(player.Level) * ServerProperties.Properties.LORD_KILL_XP_MOB_COUNT;
                    player.GainExperience(eXPSource.Keep, awardXP, false);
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
            GameEventMgr.Notify(KeepEvent.KeepTaken, killer as GamePlayer, new KeepEventArgs(Component.Keep));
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

            if (GameServer.ServerRules.IsAllowedToClaim(player, CurrentRegion))
            {
                message += "Would you like to [Claim Keep] now? Or maybe [Release Keep]?";
                hasOptions = true;
            }

            // Check if player has RvR skulls to turn in
            if (GameServer.ServerRules.IsSameRealm(this, player, true))
            {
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
            BTPlayer btp = player as BTPlayer;
            int points = btp.Settings.FrontierMonsterSlayingPoints;
            if (points <= 0)
            {
                message += $"\n\nYou do not have any Frontier Monster Slaying Points!\nI've heard rumours that they can be obtained by completing Monster Slaying Tasks!";
                hasOptions = true;
            } else if (HAND_IN_POINTS_KEEP_IDs.Contains(Component.Keep.KeepID))
            {
                if (points >= 3)
                {
                    message += $"\n\n[BETA ONLY FEATURE]\nIt appears you have some Monster Slaying Points! do you want to [exchange them] for a random item reward? I'll try hand you something that you need! The more points that you exchange, the better the reward!";
                    hasOptions = true;
                }
                else
                {
                    message += $"\n\nWhen you have at least 3 Monster Slaying Points, I'll hand you a reward in exchange for them!";
                    hasOptions = true;
                }

            } else
            {

                message += $"\n\nYou can exchange your Frontier Monster Slaying Points at Thidranki Faste, Caer Benowyc, Bledmeer Faste or Dun Crauchon.";
                hasOptions = true;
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
                m_lastRealm = Realm;
                m_lastSpawnTime = GameLoop.GameLoopTime;
                
                // Register for item receive events
                GameEventMgr.AddHandler(this, GameLivingEvent.ReceiveItem, new DOLEventHandler(OnReceiveItem));
                
                return true;
            }

            return false;
        }

        public override bool RemoveFromWorld()
        {
            // Unregister events when removing from world
            GameEventMgr.RemoveHandler(this, GameLivingEvent.ReceiveItem, new DOLEventHandler(OnReceiveItem));
            
            return base.RemoveFromWorld();
        }

        /// <summary>
        /// From a great distance, damage does not harm lord
        /// </summary>
        /// <param name="source">The source of the damage</param>
        /// <param name="damageType">The type of the damage</param>
        /// <param name="damageAmount">The amount of the damage</param>
        /// <param name="criticalAmount">The critical hit amount of damage</param>
        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            int distance;
            if (Component != null && Component.Keep != null && Component.Keep is GameKeep)
                distance = 400;
            else
                distance = 300;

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
                    // Use the Keep's region time for consistency with InCombat check
                    Component.Keep.LastAttackedByEnemyTick = Component.Keep.CurrentRegion?.Time ?? CurrentRegion.Time; // light up the keep/tower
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

        protected override bool CheckRangedAttackInterrupt(GameLiving attacker, AttackData.eAttackType attackType)
        {
            if (ActiveWeaponSlot == eActiveWeaponSlot.Distance)
                return false;

            return base.CheckRangedAttackInterrupt(attacker, attackType);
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

        static List<int> HAND_IN_POINTS_KEEP_IDs = new List<int>()
        {
            129, //thid 
            50,  //beno
            75, // bled
            100, //crauc

        };
        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (InCombat) return false;
            if (Component == null) return false;
            if (!base.WhisperReceive(source, str)) return false;
            if (!(source is GamePlayer)) return false;
            BTPlayer player = (BTPlayer)source;

            if (str == "exchange them" && this.Component?.Keep != null && HAND_IN_POINTS_KEEP_IDs.Contains(Component.Keep.KeepID))
            {
                int points = player.Settings.FrontierMonsterSlayingPoints;
                if (points <= 0)
                {
                    SayTo(player, $"You do not have any Frontier Monster Slaying Points!\nI've heard rumours that they can be obtained by completing Monster Slaying Tasks!");
                    return true;
                }
                if (points < 3)
                {
                    SayTo(player, $"Come back when you have at least 3 Frontier Monster Slaying points!");
                    return true;
                }
                // Get available bosses for player's realm
                var availableBosses = FMSBosses.BossesByRealm.ContainsKey(player.Realm) 
                    ? FMSBosses.BossesByRealm[player.Realm].ToList()
                    : new List<FMSBoss>();
                availableBosses.AddRange(FMSBosses.BossesByRealm[eRealm.None]);
                player.Out.SendMessage($"FMSBosses.BossesByRealm[eRealm.None] realm 0 {FMSBosses.BossesByRealm[eRealm.None].Count}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                if (availableBosses.Count == 0)
                {
                    SayTo(player, $"I don't have any boss rewards available for your realm at this time.");
                    return true;
                }

                // Store that player is selecting a boss
                player.TempProperties.SetProperty("FMS_SELECTING_BOSS", true);

                // Build boss selection message
                string message = "Select a boss to receive a reward from their loot table:\n\n";
                foreach (var boss in availableBosses.OrderBy(a => a.Name))
                {
                    message += $"[{boss.Name}]\n";
                }
                message += "\nWhisper the boss name to receive a reward from their loot!";

                player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                return true;
            }

            // Check if player is in boss selection mode
            if (player.TempProperties.GetProperty<bool>("FMS_SELECTING_BOSS"))
            {
                int points = player.Settings.FrontierMonsterSlayingPoints;
                if (points < 3)
                {
                    player.TempProperties.RemoveProperty("FMS_SELECTING_BOSS");
                    SayTo(player, $"You no longer have enough points!");
                    return true;
                }

                // Get available bosses for player's realm
                var availableBosses = FMSBosses.BossesByRealm.ContainsKey(player.Realm) 
                    ? FMSBosses.BossesByRealm[player.Realm].ToList()
                    : new List<FMSBoss>();

                availableBosses.AddRange(FMSBosses.BossesByRealm[eRealm.None]);
                // Find matching boss (case-insensitive)
                var selectedBoss = availableBosses.FirstOrDefault(b => 
                    b.Name.Equals(str, StringComparison.OrdinalIgnoreCase));

                if (selectedBoss == null)
                {
                    SayTo(player, $"I don't recognize that boss name. Please select from the available options.");
                    return true;
                }


                int minUtility = Math.Min(65, (50 - 5) + (points / 3));

                DbItemTemplate chosenReward = null;
                if (Util.Chance(10) && points >= 10)
                {
                    List<DbItemTemplate> patterns = PatternLootGen.RarePatterns.Where(A => A.Realm == 0 || A.Realm == (int)player.Realm).ToList();
                    chosenReward = patterns[Util.Random(0, patterns.Count - 1)];
                }
                else
                {
                    // Get loot from selected boss's loot table
                    List<DbItemTemplate> potentialRewards2 = new List<DbItemTemplate>();

                    var loot = LootGeneratorTemplateSets.GetLootTemplatesForName(selectedBoss.LootListID);
                    foreach (var lootEntry in loot.Values)
                    {
                        var item = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootEntry.ItemTemplateID);
                        if (item == null) continue;
                        if (!item.DropsInGame) continue;
                        if (!BTUtils.IsItemGoodForPlayer(player as BTPlayer, item)) continue;
                        if (item.Level < player.Level - 1) continue;
                        if (item.Realm != (int)player.Realm && item.Realm != 0) continue;
                        if (item.Utility > minUtility + 5) continue;

                        potentialRewards2.Add(item);
                    }
                    potentialRewards2 = potentialRewards2.OrderByDescending(a => a.Utility).Take(5).ToList();

                    if (potentialRewards2.Count == 0)
                    {
                        SayTo(player, $"I couldn't find any suitable rewards from {selectedBoss.Name}'s loot for you, you may need more points first!");
                        return true;
                    }
                    chosenReward = potentialRewards2[Util.Random(0, potentialRewards2.Count - 1)];
                }

                if (chosenReward != null)
                {
                    DbInventoryItem invitem = GameInventoryItem.Create(chosenReward);

                    if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem))
                    {
                        player.Out.SendMessage($"You receive {chosenReward.Name} from {selectedBoss.Name}'s loot in exchange for your {player.Settings.FrontierMonsterSlayingPoints} points!", eChatType.CT_Loot, eChatLoc.CL_ChatWindow);
                        foreach (var p2 in ClientService.Instance.GetPlayers())
                        {
                            if (p2.Realm != player.Realm) continue;
                            bool turnedOn = p2.TempProperties.GetProperty<bool>("FMS_SEE_LOOT");
                            if (!turnedOn) continue;
                            p2.Out.SendMessage($"{player.Name} received {invitem.Name} from {selectedBoss.Name} via {this.Name} in exchange for {player.Settings.FrontierMonsterSlayingPoints} monster slaying points!", eChatType.CT_Loot, eChatLoc.CL_ChatWindow);
                        }
                        player.Settings.FrontierMonsterSlayingPoints = 0;
                        // Clear selection state
                        player.TempProperties.RemoveProperty("FMS_SELECTING_BOSS");
                    }
                    else
                    {
                        SayTo(player, "Your inventory is full! Make some space and try again. Your points have not been deducted.");
                    }
                }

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

        protected override void SetSpeed()
        {
            base.SetSpeed();
            if (Component != null)
            {
                MaxSpeedBase = 0;
            }
        }

        private string GetKeepShortName(string KeepName)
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
