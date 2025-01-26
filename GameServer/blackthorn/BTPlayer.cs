using System;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;
using System.Reflection;
using JNogueira.Discord.Webhook.Client;
using log4net;
using DOL.GS.Keeps;
using DOL.Database;
using ECS.Debug;
using DOL.GS.API;
using System.Linq;
using DOL.GS.Quests;
using System.Collections;
using System.Numerics;
using log4net.Repository.Hierarchy;
using DOL.GS.Spells;
using static DOL.Database.DbArtifactBonus;
using System.Runtime;
using log4net.Core;
using DOL.GS.PropertyCalc;
using System.Collections.Concurrent;
using DOL.GS.Commands;
using DOL.GS.Blackhtorn;
using DOL.GS.Scripts.discord;
using System.Text.RegularExpressions;

namespace DOL.GS
{
    public enum EPlayerAction : int
    {
        [StringValue("None")]
        None = 0,

        [StringValue("SalvageItem")]
        SalvageItem = 1,

        [StringValue("CraftItem")]
        CraftItem = 2,

        [StringValue("EnhanceItem")]
        EnhanceItem = 3,

        [StringValue("KillMob")]
        KillMob = 4,

        [StringValue("InteractWithNPC")]
        InteractWithNPC = 5,


        [StringValue("UseCommand")]
        UseCommand = 6,

        [StringValue("UseAbility")]
        UseAbility = 7,

        [StringValue("ChooseCraftSkill")]
        ChooseCraftSkill = 8,

        [StringValue("ItemAdded")]
        ItemAdded = 9,

        [StringValue("ChangeRegion")]
        ChangeRegion = 10,

        [StringValue("LevelUp")]
        LevelUp = 11
    }
    public enum BTPlayerType : int
    {
        Normal = 0,
        CreatingCharacter = 1
    }
    public class BTPlayer : GamePlayer
    {
        public bool IsTesting
        {
            get;
            set;
        }
        public BTPlayerType BTPlayerType
        {
            get;
            set;
        } = BTPlayerType.Normal;
        public ThidParticipant ThidParticipant
        {
            get;
            set;
        }
        public FrontierParticipant FrontierParticipant
        {
            get;
            set;
        }

        public string FindNPC
        {
            get;
            set;
        }
        public DateTime FindNPCTime
        {
            get;
            set;
        }
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public BTPlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
            WebSocket = new PlayerWebSocket(this);
            ThidParticipant = new ThidParticipant(this); 
            FrontierParticipant = new FrontierParticipant(this);
        }

        private MaxStatsIndexer m_MaxStatsIndexer = new MaxStatsIndexer();
        public override IPropertyIndexer ItemBonus
        {
            get
            {
                if ((BlackthornUtils.IsTest && this.Level == 50) || this is FakePlayer)
                {
                    return m_MaxStatsIndexer;
                }
                return base.ItemBonus;
            }
        }

        public void Advise(string msg)
        {
            Out.SendMessage(msg, eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
        }

        public override bool IsWithinRadius(GameObject obj, int radius)
        {
            if (this.TempProperties.GetProperty<bool>("IGNORE_IS_WITHIN_RADIUS"))
            {
                return true;
            }
            return base.IsWithinRadius(obj, radius);
        }
        /*
                public override long GetCurrentMoney()
                {
                    if (BlackthornUtils.IsTest && this.Level == 50)
                    {
                        return 100000000;
                    }
                    return base.GetCurrentMoney();
                }*/
        public override void Debug(string msg)
        {
            if (!IsTesting && Client.Account.Name != "gesh") return;
            base.Debug(msg);
        }

        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            if (base.MoveTo(regionID, x, y, z, heading))
            {
                OnDoAction(EPlayerAction.ChangeRegion, new MoveToEventArgs(regionID, x, y, z, heading));
                return true;
            }
            return false;
        }

        //public event EventHandler<CraftItemEventArgs> OnItemCrafted;
        public event EventHandler<SalvageEventArgs> OnItemSalvaged;
        public event EventHandler<ExecuteCommandEventArgs> OnUseCommand;
        public event EventHandler<EnhanceEventArgs> OnEnhanceItem;
        public event EventHandler<UseAbilityEventArgs> OnUseAbility;
        public event EventHandler<UseAbilityEventArgs> OnChooseCraftSkill;
        public event EventHandler<ItemAddedArgs> OnItemAdded;
        public event EventHandler<MoveToEventArgs> OnChangedRegion;
        public event EventHandler<InteractWithEventArgs> OnInteractWithNPC;
        public event EventHandler<EnemyKilledEventArgs> OnEnemyKilled;
        public event EventHandler<LevelUpEventArgs> OnLevelUpEvent;

        public void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (TriggerManager.Triggers == null) return;
            List<Trigger> triggers = TriggerManager.Triggers.Where(a => a.DBTrigger.Type == action.GetStringValue() && a.DBTrigger.OwnerType == "all_players").ToList();
            //Console.WriteLine($"{action.GetStringValue()} has {triggers.Count} triggers to doo");
            foreach (Trigger trigger in triggers)
            {
                bool playerPredicateValid = trigger.PlayerPredicate == null || trigger.PlayerPredicate(this);
                bool actionPredicateValid = trigger.ActionPredicate == null || trigger.ActionPredicate(eventArgs);

                if (playerPredicateValid && actionPredicateValid)
                {
                    switch (trigger.ResultType)
                    {
                        case ETriggerResult.GiveQuest:
                            try
                            {
                                GiveQuest(int.Parse(trigger.DBTrigger.ResultData));
                            }
                            catch (Exception e)
                            {
                                WebhookMessage.LogError($"Something went wrong giving quest {trigger.DBTrigger.ResultData}");
                            }
                            break;
                    }
                } else
                {
                }
            }
            switch (action)
            {
                case EPlayerAction.SalvageItem:
                    OnItemSalvaged?.Invoke(this, eventArgs as SalvageEventArgs);
                    break;
                case EPlayerAction.UseCommand:
                    OnUseCommand?.Invoke(this, eventArgs as ExecuteCommandEventArgs);
                    break;
                case EPlayerAction.UseAbility:
                    OnUseAbility?.Invoke(this, eventArgs as UseAbilityEventArgs);
                    break;
                case EPlayerAction.ChooseCraftSkill:
                    OnChooseCraftSkill?.Invoke(this, eventArgs as UseAbilityEventArgs);
                    break;
                case EPlayerAction.ItemAdded:
                    OnItemAdded?.Invoke(this, eventArgs as ItemAddedArgs);
                    break;
                case EPlayerAction.ChangeRegion:
                    OnChangedRegion?.Invoke(this, eventArgs as MoveToEventArgs);
                    break;
                case EPlayerAction.EnhanceItem:
                    OnEnhanceItem?.Invoke(this, eventArgs as EnhanceEventArgs);
                    break;
                case EPlayerAction.InteractWithNPC:
                    OnInteractWithNPC?.Invoke(this, eventArgs as InteractWithEventArgs);
                    break;
                case EPlayerAction.KillMob:
                    OnEnemyKilled?.Invoke(this, eventArgs as EnemyKilledEventArgs);
                    break;
                case EPlayerAction.LevelUp:
                    OnLevelUpEvent?.Invoke(this, eventArgs as LevelUpEventArgs);
                    break;
            }
        }
        
        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            base.Notify(e, sender, args);

            List<int> questIdsToGive = new();
            if (e.Name == PlayerInventoryEvent.ItemAdded.Name)
            {

                var rArgs = (ItemAddedArgs)args;
                if (rArgs.Item.PackageID == "trashloot")
                {
                   // questIdsToGive.Add(2);
                }
            }
            if (e.Name == GamePlayerEvent.SalvageItem.Name)
            {
                Console.WriteLine($"salvaged an item");

                //var rArgs = (sa)args;
                //todo: only add this quest (to enhance) if they have enough mats + primary craft
                //questIdsToGive.Add(3);
                
            }
            if (questIdsToGive.Count > 0)
            {
                var doneOrInProgressDbQuestIds = this.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => a as DQRewardQ).Select(a => a.DBDataQuest.ID).ToList();
                foreach (var quest in this.QuestList.Keys)
                {
                    if (quest is DQRewardQ rquest)
                    {
                        doneOrInProgressDbQuestIds.Add(rquest.DBDataQuest.ID);
                    }
                }
                foreach (var questId in questIdsToGive)
                {
                    if (doneOrInProgressDbQuestIds.Contains(questId))
                    {
                        Console.WriteLine($"Player already doing {questId}");

                    }
                    else
                    {
                        GiveQuest(questId);
                    }
                }
            }
        }

        public override void EnemyKilled(GameLiving enemy)
        {
            /*
            if (Group != null)
            {
                foreach (BTPlayer player in Group.GetPlayersInTheGroup())
                {
                    if (player == this)
                        continue;

                    
                    if (IsWithinRadius(player, WorldMgr.MAX_EXPFORKILL_DISTANCE) && enemy is GameNPC)
                    {
                        player.OnDoAction(EPlayerAction.KillMob, new EnemyKilledEventArgs(enemy));
                    }
                }
            } else if (enemy is GameNPC)
            {
                this.OnDoAction(EPlayerAction.KillMob, new EnemyKilledEventArgs(enemy));

            }*/

            if (enemy is GameNPC)
            {
                this.OnDoAction(EPlayerAction.KillMob, new EnemyKilledEventArgs(enemy));
            }
            base.EnemyKilled(enemy);
        }
        public void GiveQuest(int questId, bool isSilent = false)
        {
            DBRewardQuest dbQuest = GameObject.DQRewardCache.Where(a => a.ID == questId).FirstOrDefault();
            if (dbQuest == null)
            {
                log.Error($"Dynamic quests can't find questId: {questId}");
                return;
            }
            CharacterXRewardQuest charQuest = DQRewardQ.GetCharacterQuest(this, questId, true);
            List<DBRewardQuestStep> steps = GameObject.DQRewardStepsCache.Where(a => a.QuestID == questId).ToList();
            Console.WriteLine($"Accepted quest, has {steps.Count} steps for quest ID {questId}");
            DQRewardQ dq = new DQRewardQ(this, steps, dbQuest, charQuest);
            dq.Step = 1;
            this.AddQuest(dq);
            if (!isSilent)
            {
                this.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
                this.Out.SendMessage("You have acquired the quest: " + dq.Name, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }
            

            this.WebSocket.SendRefetchQuests();
        }
        public override void Die(GameObject killer)
        {
            base.Die(killer);

            bool killedByPlayer = killer is GamePlayer || killer is GameSummonedPet;
            if (killedByPlayer || true)
            {
                foreach (DbInventoryItem item in this.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (item.Id_nb.Contains("ethereal_orb_")) //lazy but screw it 
                    {
                        this.Out.SendMessage($"Your {item.Name} has fallen out of your inventory!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                        this.Inventory.RemoveItem(item);


                        WorldInventoryItem loot = new WorldInventoryItem(item);
                        loot.X = X;
                        loot.Y = Y;
                        loot.Z = Z;
                        loot.Heading = Heading;
                        loot.CurrentRegion = CurrentRegion;
                        loot.Name = $"ethereal orbs";
                        (loot as WorldInventoryItem).Item.IsCrafted = false;
                        (loot as WorldInventoryItem).Item.Creator = Name;
                        if (((WorldInventoryItem)loot).Item.PackSize > 1 && ((WorldInventoryItem)loot).Item.MaxCount >= ((WorldInventoryItem)loot).Item.PackSize)
                        {
                            ((WorldInventoryItem)loot).Item.Count = ((WorldInventoryItem)loot).Item.PackSize;
                        }
                        loot.AddToWorld();

                    }
                }
            }
        }

        /// <summary>
        /// Reset the serialized spec to the default skill levels
        /// </summary>
        /// <param name="serializedSpec">The serializedSpec to set to default</param>
        /// <returns></returns>
        private string ResetSerializedSpec(string serializedSpec)
        {
            // Regex pattern to match the skill levels
            // Pattern machted sample: Light|<number>;Mana|<number>;Void|<number>
            string pattern = @"(?<=[|])\d+";

            // Replace all skill levels with 1
            return Regex.Replace(serializedSpec, pattern, "1");
        }

        protected override bool RespecAllLines()
        {
            bool ok = base.RespecAllLines();

            foreach (DBSpec spec in Specs)
            {
                spec.SerializedSpecs = DBCharacter.SerializedSpecs;
                spec.Dirty = true;
            }

            return ok;
        }

        public override void OnSkillTrained(Specialization skill)
        {
            base.OnSkillTrained(skill);

            if (Bolstered)
            {
                RefreshBolsterEffect(false);
            }
        }
        public void RefreshBolsterEffect(bool refreshNpcs = true)
        {
            switch (BolsterType)
            {
                case EBolsterType.Thidranki:
                    {
                        ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                        if (bolsterEffect != null)
                            EffectService.RequestImmediateCancelEffect(bolsterEffect);

                        IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                        if (handler != null)
                        {
                            handler.Execute(null, this);
                        }
                        if (refreshNpcs)
                        {
                            ClearUpdateCaches();
                        }
                    }
                    break;
                case EBolsterType.DownLevel:
                    {
                        StartDownLevelEffect();
                    }
                    break;
            }
        }

        public void StartDownLevelEffect()
        {
            ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.DownLevel);
            if (bolsterEffect != null)
                EffectService.RequestImmediateCancelEffect(bolsterEffect);

            IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler(Abilities.Blackthorn_DownLevel);
            if (handler != null)
            {
                handler.Execute(null, this);
            }
            ClearUpdateCaches();
        }


        public override byte GetDisplayLevel(GamePlayer viewer)
        {
            if (viewer.Bolstered)
            {
                //Player lvltouse = 35, this level = 33
                //diff is 2
                /*
                int diff = (int)viewer.LevelToUse - (int)this.Level;
                int ret = (int)viewer.Level - diff;
                Console.WriteLine($"GamePlayer GetDisplayLevel {viewer.Name} - {Name} Diff is {diff}  lvl: {this.Level}  lvl:{viewer.LevelToUse} ret:{ret}");
                */

                if (viewer.Name == this.Name) base.GetDisplayLevel(viewer);
                return Math.Min((byte)50, viewer.Level);

                /*
                return base.GetDisplayLevel(viewer);
                return (byte)ret;*/
            }
            return base.GetDisplayLevel(viewer);
        }

        private ECSGameTimer m_LootObjectTimer;

        /// <summary>
        /// Get and set the LootObjectTimer
        /// </summary>
        public ECSGameTimer LootObjectTimer
        {
            get { return m_LootObjectTimer; }
            set { m_LootObjectTimer = value; }
        }
        public override void StartInterruptTimer(int duration, AttackData.eAttackType attackType, GameLiving attacker)
        {
            base.StartInterruptTimer(duration, attackType, attacker);
            if (LootObjectTimer != null)
            {
                LootObjectTimer.Stop();
                LootObjectTimer = null;
            }
        }

        public bool HasCompletedDQuest(DQRewardQ quest)
        {
            foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is DQRewardQ && (q as DQRewardQ).ID == quest.ID)
                {
                    if (q.IsDoingQuest() || (q as DQRewardQ).Count >= quest.MaxQuestCount)
                    {
                        return false; // player has done this quest the max number of times
                    }
                }
            }
            return true;
        }
        public override ushort CurrentRegionID 
        { 
            get
            {
                return base.CurrentRegionID;
            }
            set 
            {
                if (value != base.CurrentRegionID)
                {
                    OnChangeRegion(value);
                }
                base.CurrentRegionID = value;
            }
        }

        public override int Health 
        { 
            get
            {
                if (IsSimulatedPlayer)
                {
                    return MaxHealth;
                }
                
                return base.Health;

            }
            set => base.Health = value; }

        public override int Mana 
        { 
            get
            {
                if (IsSimulatedPlayer)
                {
                    return 1000000;
                }
                return base.Mana;
            }
            set => base.Mana = value; 
        }
        public override Region CurrentRegion { 
            set {
                
                if (value != null && value.ID != base.CurrentRegionID)
                {
                    OnChangeRegion(value.ID );
                }
                base.CurrentRegion = value;
            }
        }

        DBPlayerSettings m_settings;
        public DBPlayerSettings Settings
        {
            get
            {
                if (m_settings == null)
                {
                    m_settings = GameServer.Database.FindObjectByKey<DBPlayerSettings>(this.DBCharacter.ObjectId);
                }
                return m_settings;
            }
            set
            {
                m_settings = value;
            }
        }

        private IList<DBSpec> _specs;
        public IList<DBSpec> Specs {
            get
            {
                if (_specs == null)
                {
                    _specs = GameServer.Database.SelectObjects<DBSpec>(DB.Column("DOLCharacters_ID").IsEqualTo(this.DBCharacter.ObjectId)).ToList() ?? [];

                    // Check if it's still null, then it's null in database.
                    // Then we have to create 2 initial specs
                    if (_specs.Count == 0)
                    {
                        // One with the current spec
                        var spec1 = new DBSpec
                        {
                            DOLCharacters_ID = this.DBCharacter.ObjectId,
                            SerializedSpecs = this.DBCharacter.SerializedSpecs,
                            Active = true,
                            SpecId = 1,
                        };

                        // And one without any points spent
                        string resetSerializedSpec = this.ResetSerializedSpec(this.DBCharacter.SerializedSpecs);
                        var spec2 = new DBSpec
                        {
                            DOLCharacters_ID = this.DBCharacter.ObjectId,
                            SerializedSpecs = resetSerializedSpec,
                            Active = false,
                            SpecId = 2,
                        };

                        _specs.Add(spec1);
                        _specs.Add(spec2);
                        GameServer.Database.AddObject(_specs);
                    }
                }

                return _specs;
            }
            set { _specs = value; }
        }

        public void GainRealmHonorPoints(int pts)
        {
            //Out.SendMessage($"You have gained {pts} realm honor points!", eChatType.CT_SpellExpires, eChatLoc.CL_ChatWindow);
            Settings.RealmHonorPoints += pts;
        }
        public void PurchaseSkill(RealmHonorSkill skill)
        {
            Console.WriteLine($"PurchaseSkill {skill.ToString()}");
            var existing = RealmHonorSkills.Where(a => a.Type == (int)skill.Type ).FirstOrDefault();
            if (existing == null)
            {
                existing = new DBCharacterXRealmHonorSkill()
                {
                    Character_ID = this.DBCharacter.ObjectId,
                    Type = (int)skill.Type,
                    Tier = 1
                };
                RealmHonorSkills.Add(existing);
                GameServer.Database.AddObject(existing);
            } else
            {
                existing.Tier += 1;
                GameServer.Database.SaveObject(existing);
            }
        }

        public override void SaveIntoDatabase()
        {
            base.SaveIntoDatabase();
            GameServer.Database.SaveObject(this.Settings);

            // Make sure spec stays in sync with current spec
            DBSpec currentSpec = this.Specs.Where(s => s.Active).FirstOrDefault();
            
            if (currentSpec != null)
            {
                currentSpec.SerializedSpecs = this.DBCharacter.SerializedSpecs;
                currentSpec.Dirty = true;
                GameServer.Database.SaveObject(this.Specs);
            }
        }

        //yesss lets write some lazy code
        bool receivedEntryMessage = false;
        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                var doneOrInProgressDbQuestIds = this.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => a as DQRewardQ).Select(a => a.DBDataQuest.ID).ToList();
                foreach (var quest in this.QuestList.Keys)
                {
                    if (quest is DQRewardQ rquest)
                    {
                        doneOrInProgressDbQuestIds.Add(rquest.DBDataQuest.ID);
                    }
                } 
                foreach (var questId in GetQuests.INTRODUCTION_QUEST_IDs)
                {
                    if (!doneOrInProgressDbQuestIds.Contains(questId))
                    {
                       // GiveQuest(questId);
                    }
                }

                if (Client.Account.PrivLevel >= (uint)ePrivLevel.GM || Client.Account.Name == "geshi")
                {

                    this.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY, true);
                    this.IsAllowedToFly = true;
                    this.Out.SendDebugMode(true);
                }
                DBPlayerSettings settings = this.Settings;
                if (settings == null)
                {
                    GameServer.Database.AddObject(new DBPlayerSettings()
                    {
                        WorldCMMoney = 0,
                        PlayerID = this.DBCharacter.ObjectId,
                        Dirty = true
                    });
                }

                if (!receivedEntryMessage)
                {
                    receivedEntryMessage = true;
                    Out.SendMessage($"Welcome to Blackthorn's Alpha Play Test!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                  /*  Out.SendMessage($"For this play test the whole Level 1 - 35 experience is available, however you will not gain experience past level 35.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"We are mostly looking for feedback on our Battleground system", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"You can talk to your class trainer to get Instant Level 10 and free gear to get you started, you will then be able to go directly to the Battleground!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"We are using a modified Old Thidranki which is level 10 - 35, once you enter the zone you will receive a Bolster Buff", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"The Bolster Buff enhances your character - as a level 10 you will be almost as strong as a level 35, and everyone cons yellow to each other.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);*/
                    Out.SendMessage($"If you have any feedback or bug reports please post them in our Discord", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Please try out our new Down Leveling feature, try it using /downlevel 10, this will temporarily make you level 10, you can cancel the effect at any time in order to go back to your original level.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Try out our custom crafting experience by using the /craft command!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Try out our brand new Enhancing feature by using the /enhance command!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Talk to a Market Explorer in housing to try out our brand new Market feature, you can buy and sell items from Level 1!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"--------", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

 
                    Out.SendMessage($"Update (8th October):", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Dynamic Quests are now available across the world, quests despawn after a while and new ones spawn!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Fixed an issue with low melee damage in Thidranki", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Fixed an issue with high resist rates in Thidranki", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                    string accountVersion = Launcher.GetAccountVersion(Client.Account.Name);
                    string latestLauncher = Launcher.GetLatestLauncherVersion().Result;
                    Console.WriteLine("latestLauncher" + latestLauncher);
                    Out.SendMessage($"Latest launcher version: {latestLauncher}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                    if (latestLauncher != accountVersion)
                    {
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestLauncher}). You are currently using ({accountVersion})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestLauncher}). You are currently using ({accountVersion})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestLauncher}). You are currently using ({accountVersion})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    }
                    //Out.SendMessage($"Launcher Version: {accountVersion}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }
                return true;
            }
            return false;
        }

        public override void GainExperience(GainedExperienceEventArgs arguments, bool notify = true)
        {
            base.GainExperience(arguments, notify);

            switch (arguments.XPSource)
            {
                case eXPSource.Enhancing:
                    Settings.EnhanceExpThisLevel += arguments.ExpTotal;
                    break;
                case eXPSource.Crafting:
                    Settings.CraftExpThisLevel += arguments.ExpTotal;
                    break;
                case eXPSource.Exploration:
                    Settings.ExplorationExpThisLevel += arguments.ExpTotal;
                    break;
            }
        } 
        public override void OnRevive(DOLEvent e, object sender, EventArgs args)
        {
            base.OnRevive(e, sender, args);
            if (Bolstered)
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                ClearUpdateCaches();
            }
        }
        public override void OnLevelUp(int previouslevel)
        {
            base.OnLevelUp(previouslevel);

            OnDoAction(EPlayerAction.LevelUp, new LevelUpEventArgs(Level));

            if (Bolstered)
            {
                RefreshBolsterEffect();
                ClearUpdateCaches();
            }
            DBPlayerSettings settings = this.Settings;
            if (settings != null)
            {
                settings.EnhanceExpThisLevel = 0;
                settings.CraftExpThisLevel = 0;
                settings.ExplorationExpThisLevel = 0;
            } else
            {
                Console.WriteLine($"This shouldn't be hpapening");
                //Out.SendMessage($"Something went wrong regarding leveling up", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            }

            foreach (GameNPC npc in GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                Out.SendNPCsQuestEffect(npc, npc.GetQuestIndicator(this));
            }

        }
        public override void Release(eReleaseType releaseCommand, bool forced)
        {
            base.Release(releaseCommand, forced);
            if (Bolstered)
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
            }
        }

        public List<DBMacro> Macros = new List<DBMacro>();
        public List<Spell> SpellMacros = new List<Spell>();
        public MacroSpecialization MacroSpecialization = null;
        public List<DBCharacterXRealmHonorSkill> RealmHonorSkills = new List<DBCharacterXRealmHonorSkill>();
        public override void LoadFromDatabase(DataObject obj)
        {
            base.LoadFromDatabase(obj);

            Macros = GameServer.Database.SelectObjects<DBMacro>(DB.Column("PlayerID").IsEqualTo(ObjectId)).ToList();
            Console.WriteLine($"Loaded {Macros.Count} macros for {ObjectId}");
            LoadMacroData();

            RealmHonorSkills = GameServer.Database.SelectObjects<DBCharacterXRealmHonorSkill>(DB.Column("Character_ID").IsEqualTo(ObjectID)).ToList();

            ExploreList = GameServer.Database.SelectObjects<DBPlayerExplored>(DB.Column("PlayerID").IsEqualTo(this.DBCharacter.ObjectId)).Select(a => a.EntityID).ToList();

        }
        public int GetRealmHonorSkillTier(ERealmHonorSkills skill)
        {
            Console.WriteLine($"Skill anme is {skill.ToString()}");
            var realmHonorSkill = RealmHonorSkills.Where(a => a.Type == (int)skill).FirstOrDefault();
            if (realmHonorSkill == null) return 0;
            return realmHonorSkill.Tier;
        }
        public void LoadMacroData()
        {
            SpellMacros = new List<Spell>();
            foreach (var macro in Macros.OrderBy(a => a.CreationDate))
            {
                int tooltipId = Client.LastMacroToolTipID++;
                Console.WriteLine($"Adding macro id {macro.ObjectId} at {tooltipId}");
                Console.WriteLine($"Command is {macro.Command}");
                //MacroSpell spell = new MacroSpell(macro.Name, 100000 + tooltipId, (ushort)macro.Icon, 1 + SpellMacros.Count, tooltipId, eSpellType.Macro);
                MacroSpell spell = new MacroSpell(macro.Name, 100000 + SpellMacros.Count, (ushort)macro.Icon, 1 + SpellMacros.Count, tooltipId, eSpellType.Macro);
                spell.Macro = macro;
                SpellMacros.Add(spell);
            } 
            if (Macros.Count > 0)
            {
                MacroSpecialization = new MacroSpecialization("Macros", "Macros", 1);
            }

            Console.WriteLine($"Player loaded, has {Macros.Count} macros {SpellMacros.Count} SpellMacros");
        }
        public void AddMacroTemplate(DBMacroTemplate template)
        {

            DBMacro macro = new DBMacro()
            {
                ObjectId = System.Guid.NewGuid().ToString(),
                Name = template.Name,
                PlayerID = this.ObjectId,
                Command = template.Command,
                Icon = template.Icon,
                IconType = template.IconType,
                CreationDate = DateTime.UtcNow
            };
            GameServer.Database.AddObject(macro);

            macro.Dirty = true;
            this.Macros.Add(macro);

            this.LoadMacroData();
            this.Out.SendUpdatePlayerSkills(true);
        }
        public override IList<Specialization> GetSpecList()
        {
            var basebase = base.GetSpecList();
            if (MacroSpecialization != null)
            {
                //basebase.Add(MacroSpecialization);
            }
            return basebase;

        }
        public virtual void OnChangeRegion(ushort newRegionId)
        {
            if (newRegionId == 238)
            {/*
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                RefreshWorld();*/


               
                foreach (ECSGameEffect effect in this.effectListComponent.GetAllEffects())
                {
                    if (effect is Blackthorn_BGBolsterECSEffect) continue;
                    EffectService.RequestCancelEffect(effect);
                }
            }
            else
            {
                //Porting out of thid, remove all buffs
                if (CurrentRegionID == 238 && newRegionId != 238)
                {
                    foreach (ECSGameEffect effect in this.effectListComponent.GetAllEffects())
                    {
                        if (effect is Blackthorn_BGBolsterECSEffect) continue;
                        EffectService.RequestCancelEffect(effect);
                    }

                    ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                    if (bolsterEffect != null)
                        EffectService.RequestImmediateCancelEffect(bolsterEffect);
                }
            }
        }

        public override List<Tuple<Skill, Skill>> GetAllUsableSkills(bool update = false)
        {
            var baseSkills = base.GetAllUsableSkills(update);
            return baseSkills;
        }

        public PlayerWebSocket WebSocket
        {
            get;
            set;
        }
        public List<string> ExploreList { get;   set; }
        public List<string> TeleportUnlockList { get;   set; }
        public List<string> TeleportUnlockListID { get;   set; }

        public override void OnProgressQuestStep(DQRewardQ quest, DQRQuestGoal step)
        {
            base.OnProgressQuestStep(quest, step);
            if (WebSocket != null)
            {
                Console.WriteLine($"Sending quest websocket update");
                WebSocket.SendUpdateQuestProgress(quest);
            }
        }
    }
    public sealed class MaxStatsIndexer : IPropertyIndexer
    {
        private readonly Dictionary<eProperty, int> m_propDict = new Dictionary<eProperty, int>()
        {
            { eProperty.Strength, 101 },
            { eProperty.Constitution, 101 },
            { eProperty.Dexterity, 101 },
            { eProperty.Quickness, 101 },
            { eProperty.Charisma, 101 },
            { eProperty.Intelligence, 101 },
            { eProperty.Empathy, 101 },
            { eProperty.Piety, 101 },


            { eProperty.MaxHealth, 500 },
            { eProperty.MaxMana, 500 },
            { eProperty.AllFocusLevels, 500 },
            { eProperty.AllSkills, 500 },

            { eProperty.Resist_Thrust, 50 },
            { eProperty.Resist_Crush, 50 },
            { eProperty.Resist_Slash, 50 },
            { eProperty.Resist_Heat, 50 },
            { eProperty.Resist_Cold, 50 },
            { eProperty.Resist_Matter, 50 },
            { eProperty.Resist_Energy, 50 },
            { eProperty.Resist_Spirit, 50 },
            { eProperty.Resist_Body, 50 },
        };

        public int this[int index]
        {
            get => m_propDict.TryGetValue((eProperty)index, out int val) ? val : 0;
            set
            {

            }
        }

        public int this[eProperty index]
        {
            get => this[(int)index];
            set
            {

            }
        }
    }
}
