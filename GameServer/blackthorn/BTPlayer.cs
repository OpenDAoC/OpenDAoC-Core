using Blackthorn.GS;
using Blackthorn.GS.Experience;
using Blackthorn.GS.Tasks;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Realtime;
using DOL.GS.Commands;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.PropertyCalc;
using DOL.GS.Quests;
using DOL.GS.RealmAbilities;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.Styles;
using Newtonsoft.Json;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static DOL.GS.GetEntityInfluence;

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
        LevelUp = 11,

        [StringValue("UseItem")]
        UseItem = 12,

        [StringValue("WhisperToNPC")]
        WhisperToNPC = 13,

        [StringValue("GiveItemToNPC")]
        GiveItemToNPC = 14,

        [StringValue("GiveItemToNPCAutoDestroy")]
        GiveItemToNPCAutoDestroy = 15,

        [StringValue("EnterNPCArea")]
        EnterNPCArea = 16,

        [StringValue("LeaveNPCArea")]
        LeaveNPCArea = 17,


        [StringValue("InteractWithObject")]
        InteractWithObject = 19,

        [StringValue("LootItem")]
        LootItem = 20,

        [StringValue("DamageEnemy")]
        DamageEnemy = 21,

        [StringValue("GiveQuest")]
        GiveQuest = 22,

        [StringValue("QuestStepFininshed")]
        QuestStepFininshed = 23,

        [StringValue("BuyItemFromMerchant")]
        BuyItemFromMerchant = 24,

        [StringValue("Say")]
        Say = 25,

        [StringValue("GiveItemToPlayer")]
        GiveItemToPlayer = 26,
        [StringValue("PlayerDeath")]
        PlayerDeath = 27,

        [StringValue("KillPlayer")]
        KillPlayer = 28,

        [StringValue("GroupLeaderKillMob")]
        GroupLeaderKillMob = 29,

        [StringValue("ChangeZone")]
        ChangeZone = 30,

        [StringValue("ConfigureBackupStyle")]
        ConfigureBackupStyle = 31,

        [StringValue("ItemEquipped")]
        ItemEquipped = 31,

        [StringValue("RealmRankUp")]
        RealmRankUp = 32,

        [StringValue("BtTaskCompleted")]
        BtTaskCompleted = 33,

        [StringValue("BtTaskLootToggled")]
        BtTaskLootToggled = 34,

        [StringValue("CaptureScoutCamp")]
        CaptureScoutCamp = 35,

        [StringValue("CaptureKeep")]
        CaptureKeep = 36,
    }
    public enum BTPlayerType : int
    {
        Normal = 0,
        CreatingCharacter = 1,
        LoadTestWizard = 2
    }
    public class BTPlayer : GamePlayer
    {
        public RealmStandingState RealmStanding { get; internal set; }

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

        public int HighestRecentGroupSize
        {
            get => GroupSizeCache.GetState(this).Size;
            set => GroupSizeCache.SetState(this, value, HighestGroupSizeTime);
        }

        public DateTime HighestGroupSizeTime
        {
            get => GroupSizeCache.GetState(this).Time;
            set => GroupSizeCache.SetState(this, HighestRecentGroupSize, value);
        }

        /// <summary>
        /// Immediately clears the group size memory back to the player's current
        /// (or solo) size. Called on death+release.
        /// See <see cref="GroupSizeCache"/> for full documentation.
        /// </summary>
        public void ResetGroupSizeCache() => GroupSizeCache.Reset(this);

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const ushort THIDRANKI_BATTLEGROUND_ID = OldThidranki.ZoneId;

        private DbBattleground GetThidrankiBattleground()
        {
            return GameServer.KeepManager?.GetBattleground(THIDRANKI_BATTLEGROUND_ID);
        }

        private static string GetBattlegroundRealmLevelCapString(DbBattleground battleground)
        {
            if (battleground == null)
                return "unconfigured";

            int maxRealmLevel = battleground.MaxRealmLevel;
            return $"R{maxRealmLevel / 10 + 1}L{maxRealmLevel % 10}";
        }

        private bool IsOverThidrankiCap(DbBattleground battleground)
        {
            return battleground != null && (Level > battleground.MaxLevel || RealmLevel > battleground.MaxRealmLevel);
        }

        public BTPlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
            WebSocket = new PlayerWebSocket(this);
            ThidParticipant = new ThidParticipant(this); 
            FrontierParticipant = new FrontierParticipant(this);
        }
        public bool InOldFrontiers
        {
            get
            {
                if (CurrentZone == null) return false;
                if (CurrentRegionID == OldThidranki.RegionId) return false;
                return CurrentZone.IsRvR;
            }
        }

        public override int GetConLevel(GameObject compare)
        {
            if (Bolstered)
            {
                return GameObject.GetConLevel(LevelToUse, compare.LevelToUse);
            }
            return base.GetConLevel(compare);
        }
        protected override void CreateInventory()
        {
            m_inventory = new BTPlayerInventory(this);
        }

        public override bool AddQuest(AbstractQuest quest)
        {
            bool res = base.AddQuest(quest);
            if (res)
            {
                // Adding a quest changes both the journal and the derived quest state used
                // by /quests/get. Invalidate that snapshot before notifying the launcher so
                // a newly accepted quest cannot disappear between catalog and journal views.
                OnQuestsChanged();
            }
            return res;
        }

        public override bool CastSpell(Spell spell, SpellLine line, ISpellCastingAbilityHandler spellCastingAbilityHandler = null, bool checkLos = true)
        {
            if (BTPlayerType == BTPlayerType.LoadTestWizard && ServerProperties.Properties.BLACKTHORN_PORT_LOADTEST_WIZZIES)
            {
                int count = 0;
                foreach (GameNPC mob in this.GetNPCsInRadius(5000))
                {
                    if (GameServer.ServerRules.IsAllowedToAttack(this, mob, true) && mob.Level < 65 && mob is not GameTrainingDummy && mob is not GameGuard && mob is not GameKeepGuard) {
                        count += 1;

                        StandardMobBrain brain = mob.Brain as StandardMobBrain;
                        if (brain == null) continue;

                        if (mob.Brain is StandardMobBrain b && b.HasAggro) continue;
                        brain.AddToAggroList(this, 1000);
                    }
                }
                if (count <= 1)
                {
                    using (var measure = BTUtils.MeasurePerformance("CastSpell", 50))
                    {
                        measure.Start("One");
                        foreach (BTPlayer pl in this.GetPlayersInRadius(500))
                        {
                            if (pl.Client.Account.Name == "gesh")
                            {
                                pl.Out.SendMessage($"{this.Name} trying to port", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                            }
                        }
                        measure.End("One");
                        measure.Start("Two"); 
                        bool found = false;
                        for (int radiusI = 1; radiusI <= 10; radiusI++)
                        {
                            foreach (var npc in this.GetNPCsInRadius((ushort)(50000 + (radiusI * 30000))))  
                            {
                                if (found) break;
                                if (!GameServer.ServerRules.IsAllowedToAttack(this, npc, true)) continue;
                               // if (npc.Level < this.Level - 5) continue;
                                if (npc.Level >= 65) continue;
                                if (npc is GameGuard || npc is GameKeepGuard || npc is GameTrainingDummy) continue;
                             //   if (Util.Chance(99)) continue;
                                var playersNear = npc.GetPlayersInRadius(10000).ToList().Count;
                                if (playersNear > 2) continue;

                                this.MoveTo(npc.CurrentRegionID, npc.X, npc.Y, npc.Z, 1);
                                this.Out.SendPlayerPositionAndObjectID();
                                found = true;
                                break;
                            }
                            if (found) break;
                        }
                        foreach (BTPlayer pl in this.GetPlayersInRadius(500))
                        {
                            if (pl.Client.Account.Name == "gesh")
                            {
                                pl.Out.SendMessage($"{this.Name} ported? {found}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                            }
                        }
                        measure.End("Two");
                    }
                }
            }
            return base.CastSpell(spell, line, spellCastingAbilityHandler);
        }
        public override bool CastSpell(ISpellCastingAbilityHandler ab)
        {
           
            return base.CastSpell(ab);
        }

        public override bool DelveItem<T>(T item, List<string> delveInfo)
        {
            bool result = base.DelveItem(item, delveInfo);
            
            // If the item is an inventory item, compare it with equipped items
            if (item is DbInventoryItem inventoryItem)
            {
                List<string> btInfo = new List<string>();
                ItemComparison.CompareWithEquippedItem(this, inventoryItem, btInfo);
                delveInfo.InsertRange(delveInfo.Count, btInfo);
            }
            
            return result;
        }
        

        private MaxStatsIndexer m_MaxStatsIndexer = new MaxStatsIndexer();
        public override IPropertyIndexer ItemBonus
        {
            get
            {
                if ((BlackthornUtils.IsTest && this.Level == 50) || (this is FakePlayer fake && fake.UsesMaxStats))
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

        //Info sent to the launcher
        public object GetBTPlayerMoneyWeightInfo()
        {
            return new
            {
                money = GetCurrentMoney(),
                inventoryWeight = Inventory.InventoryWeight,
                maxCarryingCapacity = MaxCarryingCapacity
            };
        }

        /// <summary>
        /// The participation panel BT Map shows for the zone the player is in: Thidranki, the
        /// frontiers (the same zones the kill hooks credit), or null anywhere else.
        /// </summary>
        private object BuildParticipationInfo()
        {
            Zone zone = CurrentZone;
            if (zone == null) return null;

            if (zone.ID == PlayerKillRewardMath.ThidrankiZoneId)
                return new
                {
                    kind = "thidranki",
                    effort = ThidParticipant?.TotalEffort ?? 0,
                    nextTick = ThidrankiParticipationService.NextTick,
                    intervalMs = ThidrankiParticipationService.AwardIntervalMs,
                    rewards = ThidrankiParticipationService.DisplayRewards.Select(r => new { key = r.Key, points = r.Points }).ToArray(),
                };

            if (zone.IsRvR && !zone.IsBG && CurrentRegionID != 249)
                return new
                {
                    kind = "frontier",
                    effort = FrontierParticipant?.TotalEffort ?? 0,
                    nextTick = FrontierParticipationService.NextTick,
                    intervalMs = FrontierParticipationService.AwardIntervalMs,
                    rewards = FrontierParticipationService.DisplayRewards.Select(r => new { key = r.Key, points = r.Points }).ToArray(),
                    xpBonus = BuildFrontierXpBonus(zone),
                };

            return null;
        }

        /// <summary>
        /// How much more monster experience this frontier zone gives than PvE zones, from the same
        /// rates the kill reward uses: the RvR zone rate over the normal rate, then the additive
        /// zone bonus (configured zone, plus enemy realm and keep in the player's own zone). Null when there
        /// is nothing extra to show, including bolstered Old Frontiers players, who keep only 10% of
        /// monster experience.
        /// </summary>
        private object BuildFrontierXpBonus(Zone zone)
        {
            if (BolsterType == EBolsterType.OldFrontiers)
                return null;

            double normalRate = Properties.XP_RATE > 0 ? Properties.XP_RATE : 1.0;
            int ratePercent = (int)Math.Round((Properties.RvR_XP_RATE / normalRate - 1.0) * 100);
            int zonePercent = Properties.ENABLE_ZONE_BONUSES ? Math.Max(0, ZoneBonus.GetXPBonus(zone)) : 0;
            ZoneXpBonusBreakdown current = zone != null && zone == CurrentZone ? ZoneBonus.GetPlayerXPBreakdown(this) : ZoneXpBonusBreakdown.None;
            int enemyRealmPercent = current.EnemyRealmPercent;
            int keepPercent = current.KeepPercent;
            int totalPercent = (int)Math.Round(((1 + ratePercent / 100.0) * (1 + (zonePercent + enemyRealmPercent + keepPercent) / 100.0) - 1.0) * 100);

            if (totalPercent <= 0)
                return null;

            return new
            {
                percent = totalPercent,
                ratePercent,
                zonePercent,
                enemyRealmPercent,
                keepPercent,
            };
        }

        public object GetBTPlayerInfo()
        {
            var entityInfluences = EntityInfluences;
             
            // Map to DTO for API response
            var influenceDtos = entityInfluences.Select(influence =>
            {
                var tier = TownInfluenceInteractions.GetPlayerReputationTier(this, influence.EntityName);
                return new EntityInfluenceDto
                {
                    entityName = influence.EntityName,
                    value = influence.Value,
                    tier = tier.ToString(),
                    tierValue = (int)tier
                };
            }).ToList();

            int cellSize = 2048; //4096
            int width = (int)65536 / cellSize;
            int height = (int)65536 / cellSize;
          //  int[,] heatmap = new int[width, height];
            List<HeatmapBlob> heatmap = new List<HeatmapBlob>();
           
            if (Client?.Account.Name == "geshee")
            {
                List<GameNPC>[,] heatmapInitial = new List<GameNPC>[width, height];
                foreach (GameNPC npc in CurrentZone.GetNPCsOfZone(eRealm.None))
                {
                   // if (npc.Name != "rattling skeleton") continue;
                    int xIndex = (int)((npc.X - npc.CurrentZone?.XOffset) / cellSize);
                    int yIndex = (int)((npc.Y - npc.CurrentZone?.YOffset) / cellSize);
                    if (xIndex >= 0 && xIndex < width && yIndex >= 0 && yIndex < height)
                    {
                        if (heatmapInitial[xIndex, yIndex] == null)
                        {
                            heatmapInitial[xIndex, yIndex] = new List<GameNPC>();
                        }
                        heatmapInitial[xIndex, yIndex].Add(npc);
                    }
                }
                for (int x = 0; x < width; x++)
                {
                    for (int y = 0; y < height; y++)
                    {
                        List<GameNPC> npcs = heatmapInitial[x, y];
                        if (npcs == null || npcs.Count == 0) continue;
                        Dictionary<ConColor, int> conColorXCount = new Dictionary<ConColor, int>();
                        foreach (GameNPC npc in npcs)
                        {
                             var color = (ConColor)this.GetConLevel(npc);
                            //var color = (ConColor)npc.GetCharacterConLevel(this);
                            if (!conColorXCount.ContainsKey(color))
                            {
                                conColorXCount.Add(color, 0);
                            }
                            conColorXCount[color] += 1;
                        }
                        var highest = conColorXCount.OrderByDescending(a => a.Value).FirstOrDefault();
                        if (highest.Key == ConColor.Grey) continue;
                        heatmap.Add(new HeatmapBlob()
                        {
                            X = x,
                            Y=  y,
                            Color = highest.Key
                        });

                      //  heatmap[x, y] = (int)highest.Key;
                    }
                }

            } 
            var allCharactersInfo = this.Client.Account.Characters.OrderBy(a => a.LastPlayed).Select(A =>
            new
            {
                id = A.ObjectId,
                name = A.Name,
                level = A.Level,
                realm = A.Realm,
                classId = A.Class
            }).ToList();

            var groupInfo = new
            {
                members = Group?.GetPlayersInTheGroup().Select(m => new
                {
                    id = m.ObjectId,
                    name = m.Name,
                    level = m.Level,
                    realm = m.Realm,
                    classId = m.CharacterClass.ID,
                    isLeader = Group?.Leader == m
                }).ToList()
            }; 

            eRace race = (eRace)(DBCharacter?.Race ?? (int)Race);
            GlobalConstants.STARTING_STATS_DICT.TryGetValue(race, out Dictionary<eStat, int> startingStatsByRace);
            int GetStartingStat(eStat stat, int fallbackValue)
            {
                if (startingStatsByRace != null && startingStatsByRace.TryGetValue(stat, out int value))
                {
                    return value;
                }

                return fallbackValue;
            }

            var specialisations = GetSpecList()
                .Where(spec => spec.Trainable)
                .Select(spec => new
                {
                    name = spec.Name,
                    level = spec.Level,
                    effectiveLevel = GetModifiedSpecLevel(spec.KeyName)
                })
                .ToList();

            return new
            {
                isValid = true,
                name = Name,
                privLevel = Client?.Account?.PrivLevel ?? 0,
                isGm = Client?.Account?.PrivLevel >= (uint)ePrivLevel.GM,
                guildId = Guild?.GuildID,
                guildName = Guild?.Name,
                level = Level,
                classId = CharacterClass.ID,
                className = CharacterClass.Name,
                realm = (int)Realm,
                realmLevel = RealmLevel,
                realmPoints = RealmPoints,
                craftSkillType = (int)CraftingPrimarySkill,
                craftSkill = CraftingMgr.GetSkillFriendlyName(CraftingPrimarySkill),
                craftSkillValue = GetCraftingSkillValue(CraftingPrimarySkill),
                metalworking = GetCraftingSkillValue(eCraftingSkill.MetalWorking),
                clothworking = GetCraftingSkillValue(eCraftingSkill.ClothWorking),
                woodworking = GetCraftingSkillValue(eCraftingSkill.WoodWorking),
                // Copied: PlayerWebSocket serializes this on a pool thread while the game loop keeps changing them.
                craftSkills = new Dictionary<eCraftingSkill, int>(CraftingSkills),
                zoneId = CurrentZone?.ZoneSkinID,
                inRvr = CurrentZone?.IsRvR,
                inKeepArea = InKeepArea,
                regionId = CurrentRegion?.ID,
                regionName = CurrentRegion.Description,
                zoneName = CurrentZone?.Description,
                reputation = influenceDtos,
                thidParticipationEffort = ThidParticipant?.TotalEffort,
                thidParticipationNextTick = ThidrankiParticipationService.NextTick,
                participation = BuildParticipationInfo(),
                currentGameLoopTime = GameLoop.GameLoopTime,
                cellSize,
                heatmap,
                exploreZones = new Dictionary<int, ExploreZoneProgress>(ExploreZones),
                allCharactersInfo = allCharactersInfo,
                group = groupInfo,
                isVeteran = Client.Account.TipsVeteran,
                isTipsEnabled = !HideTips,
                isBtuiMenuEnabled = !HideBtuiMenu,
                isHidingClientEffects = HideGameEffectIcons,
                isScoutWindowAutoOpen = !HideScoutReportWindow,
                playerMoney = GetCurrentMoney(),
                inventoryWeight = Inventory.InventoryWeight,
                inventoryWeightMax = MaxCarryingCapacity,
                startingStats = new
                {
                    strength = GetStartingStat(eStat.STR, DBCharacter?.Strength ?? GetBaseStat(eStat.STR)),
                    constitution = GetStartingStat(eStat.CON, DBCharacter?.Constitution ?? GetBaseStat(eStat.CON)),
                    dexterity = GetStartingStat(eStat.DEX, DBCharacter?.Dexterity ?? GetBaseStat(eStat.DEX)),
                    quickness = GetStartingStat(eStat.QUI, DBCharacter?.Quickness ?? GetBaseStat(eStat.QUI)),
                    intelligence = GetStartingStat(eStat.INT, DBCharacter?.Intelligence ?? GetBaseStat(eStat.INT)),
                    piety = GetStartingStat(eStat.PIE, DBCharacter?.Piety ?? GetBaseStat(eStat.PIE)),
                    empathy = GetStartingStat(eStat.EMP, DBCharacter?.Empathy ?? GetBaseStat(eStat.EMP)),
                    charisma = GetStartingStat(eStat.CHR, DBCharacter?.Charisma ?? GetBaseStat(eStat.CHR))
                },
                baseStats = new
                {
                    strength = DBCharacter?.Strength ?? GetBaseStat(eStat.STR),
                    constitution = DBCharacter?.Constitution ?? GetBaseStat(eStat.CON),
                    dexterity = DBCharacter?.Dexterity ?? GetBaseStat(eStat.DEX),
                    quickness = DBCharacter?.Quickness ?? GetBaseStat(eStat.QUI),
                    intelligence = DBCharacter?.Intelligence ?? GetBaseStat(eStat.INT),
                    piety = DBCharacter?.Piety ?? GetBaseStat(eStat.PIE),
                    empathy = DBCharacter?.Empathy ?? GetBaseStat(eStat.EMP),
                    charisma = DBCharacter?.Charisma ?? GetBaseStat(eStat.CHR)
                },
                activeWeaponSlot = (int) ActiveWeaponSlot,
                activeSpecSwapId = SpecSwapService.NormalizeSpecSwapId(DBCharacter.SpecSwapId),
                specialisations,
                specSwap = SpecSwapService.ToPlayerInfo(this)
            };
        }

        public static void PopulateMapMarkerCaches()
        {
            BTUIMapMarkerService.PopulateMapMarkerCaches();
        }

        public List<BTUIMapMarker> GetMapMarkers()
        {
            return BTUIMapMarkerService.GetMapMarkers(this);
        }
        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            if (base.MoveTo(regionID, x, y, z, heading))
            {
                OnDoAction(EPlayerAction.ChangeRegion, new MoveToEventArgs(regionID, x, y, z, heading));
                RevealMapFogHere(); // a teleport lands without a movement update

                // Check realm switching timer after successful move
                CheckRealmSwitchingTimer();
                return true;
            }
            return false;
        }
        // Every weapon swap funnels through here - /wepset, macros, the client's own slot use, item moves and the
        // switch-weapon-slot route alike - so the launcher only has to listen for one event to stay in sync.
        public override void SwitchWeapon(eActiveWeaponSlot slot)
        {
            eActiveWeaponSlot previousSlot = ActiveWeaponSlot;

            base.SwitchWeapon(slot);

            // Equipping an off-hand weapon re-switches to the slot that is already active, which the launcher
            // doesn't need to hear about.
            if (ActiveWeaponSlot != previousSlot)
                WebSocket?.SendActiveWeaponSlot(ActiveWeaponSlot);
        }

        // The four-argument TakeDamage is the funnel every damage source ends in, but
        // only the AttackData overload knows whether it was a swing, a spell or a tick.
        private FloatingUiDamageSource _pendingDamageSource;

        public override void TakeDamage(AttackData ad)
        {
            _pendingDamageSource = FloatingUiDamageSources.FromAttackData(ad);

            try
            {
                base.TakeDamage(ad);
            }
            finally
            {
                _pendingDamageSource = FloatingUiDamageSource.Unknown;
            }
        }

        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            if (BTPlayerType == BTPlayerType.LoadTestWizard) return;

            base.TakeDamage(source, damageType, damageAmount, criticalAmount);

            // Weapon hits and their damage adds are reported as one number by
            // WeaponAction once every add has fired.
            if (_pendingDamageSource is FloatingUiDamageSource.Weapon or FloatingUiDamageSource.OffHandWeapon or FloatingUiDamageSource.DamageAdd)
                return;

            long totalDamage = (long)damageAmount + criticalAmount;
            if (totalDamage > 0)
            {
                WebSocket?.SendFloatingUiEvent(
                    FloatingUiEventType.DamageTaken,
                    totalDamage,
                    criticalAmount > 0,
                    source: _pendingDamageSource);
            }
        }

        // Legacy map clients refresh this lease over HTTP. Current launchers report the
        // map window's lifetime through SignalR instead.
        public long LastTrackPositionChangeTime = 0;
        private readonly MapMarkerPositionTracker _mapMarkerPositionTracker = new MapMarkerPositionTracker();

        private readonly object _mapMarkerSync = new();

        /// <summary>
        /// Sends the player's live map markers if the map is open and they changed. Called on
        /// movement, and by time trials when an objective monster dies so its dot goes at once.
        /// </summary>
        public void UpdateMapMarkers()
        {
            // Position updates (client threads) and trial kills (game loop) can both get here.
            lock (_mapMarkerSync)
            {
                bool legacyMapLeaseActive = GameLoop.GameLoopTime < LastTrackPositionChangeTime + 5000;
                bool signalRMapWindowOpen = LauncherHubConnectionStore.HasOpenMapWindowForAccount(Client?.Account?.Name);
                if ((legacyMapLeaseActive || signalRMapWindowOpen) && CurrentZone != null)
                {
                    List<BTUIMapMarker> markers = new List<BTUIMapMarker>();

                    // A new marker each time: the send reads it on a pool thread, so reusing one and moving it here
                    // could change a message that is still being built.
                    markers.Add(new BTUIMapMarker()
                    {
                        id = $"main_player",
                        name = this.Name,
                        type = EMapMarkerType.MainPlayer.GetStringValue(),
                        x = X - (CurrentZone.XOffset),
                        y = Y - (CurrentZone.YOffset),
                        z = Z,
                        heading = Heading,
                        zoneId = CurrentZone.ZoneSkinID
                    });
                    if (Group != null && Group.MemberCount > 1)
                    {
                        foreach (GamePlayer groupPlayer in Group.GetPlayersInTheGroup())
                        {
                            if (groupPlayer == null || groupPlayer == this || groupPlayer.CurrentZone == null)
                            {
                                continue;
                            }

                            markers.Add(new BTUIMapMarker()
                            {
                                id = $"group_member_{groupPlayer.InternalID}",
                                name = groupPlayer.Name,
                                type = EMapMarkerType.GroupMember.GetStringValue(),
                                x = groupPlayer.X - groupPlayer.CurrentZone.XOffset,
                                y = groupPlayer.Y - groupPlayer.CurrentZone.YOffset,
                                z = groupPlayer.Z,
                                heading = groupPlayer.Heading,
                                zoneId = groupPlayer.CurrentZone.ZoneSkinID,
                                metadata = new
                                {
                                    level = groupPlayer.Level,
                                    classId = groupPlayer.CharacterClass?.ID
                                }
                            });
                        }
                    }

                    // Inside a time trial, a red dot for each objective monster still alive.
                    if (CurrentRegion is TimeTrialInstance { Run: { } trialRun })
                        markers.AddRange(trialRun.ObjectiveMapMarkers);

                    if (_mapMarkerPositionTracker.HasChanged(markers))
                        WebSocket.SendUpdateMapObjects(markers);

                }
            }
        }

        public void HandlePlayerPositionChange()
        {
            UpdateMapMarkers();
            
            // Check for zone change and fire event
            Zone currentZone = this.CurrentZone;
            if (currentZone != _lastZone && _lastZone != null)
            {
                var changeZoneArgs = new ChangeZoneEventArgs(this, _lastZone, currentZone);

                // Fire the OnDoAction event for any listening quest steps
                this.OnDoAction(EPlayerAction.ChangeZone, changeZoneArgs);

                ResetDailyMobTypeTasksIfNeeded();
            }

            _lastZone = currentZone;
        }

        public override void OnZoneChanged(Zone oldZone, Zone newZone)
        {
            base.OnZoneChanged(oldZone, newZone);

            if (newZone?.ID == OldThidranki.ZoneId && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
            {
                DbBattleground thidrankiBattleground = GetThidrankiBattleground();
                if (IsOverThidrankiCap(thidrankiBattleground))
                {
                    string thidCapStr = GetBattlegroundRealmLevelCapString(thidrankiBattleground);
                    Out.SendMessage($"You have exceeded the maximum allowed level ({thidrankiBattleground.MaxLevel}) or realm rank ({thidCapStr}) in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    log.Info($"Player {Name} (ID: {ObjectId}) entered Thidranki over cap (Level={Level}, RR={RealmLevel}). Moving to bind point.");
                    MoveToBind();
                }
            }

            if (newZone?.ZoneRegion?.ID == OldThidranki.RegionId)
            {
                // Keep an existing Thidranki bolster across zone boundaries. Ending and
                // recreating it sends unbolstered and bolstered skill lists back-to-back,
                // which can corrupt the client's index-based quickbars.
                ECSGameEffect existingBolster = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                if (existingBolster == null)
                {
                    IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                    if (handler != null)
                    {
                        handler.Execute(null, this);
                    }
                }
                PlayerObjectCache.Clear();
            } else if (oldZone?.ZoneRegion?.ID == OldThidranki.RegionId)
            {
                // HandleZoneChange normally removes this. Keep this fallback for a real
                // transition out of Thidranki, but retain it when entering eligible OF.
                ECSGameEffect bolsterEffect2 = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                if (bolsterEffect2 != null && !ShouldApplyOFBolster())
                    bolsterEffect2.End();
            }

            if (Settings == null || !Settings.OFBolsterEnabled)
                return;

            if (CharacterModeRules.IsRaceTo50(this))
                return;

            if (Level < 10)
                return;


            bool disableAutoZoneBolster = TempProperties.GetProperty<bool>("DISABLE_AUTO_BOLSTER");
            if (disableAutoZoneBolster)
            {
                return;
            }
            bool shouldHaveBolsterInNewZone = newZone != null && newZone.IsOF &&
                                             (newZone.ZoneRegion?.ID == 239 || newZone.ZoneRegion?.ID == 240 || newZone.ZoneRegion?.ID == 241);

            ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
            bool currentlyBolstered = bolsterEffect != null;

            if (shouldHaveBolsterInNewZone && !currentlyBolstered)
                StartOFBolsterEffect();
        }

        private void ResetDailyMobTypeTasksIfNeeded()
        {
            if (Settings == null)
                return;

            DateTime currentDay = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, DateTime.UtcNow.Day, 4, 0, 0, 0, 0, DateTimeKind.Utc);
            if (currentDay <= Settings.LastFSMReset && Settings.LastFSMReset.Year != 2000)
                return;

            Settings.LastFSMReset = currentDay;

            // Reset mob type tasks (standalone, no quest system)
            bool resetAny = false;
            lock (MobTypeTaskProgressLock)
            {
                foreach (var item in MobTypeTaskProgressItems)
                {
                    if (item.Tier != 1 || item.Current != 0 || item.Max != 10)
                    {
                        resetAny = true;
                    }
                    item.Tier = 1;
                    item.Current = 0;
                    item.Max = 10; // Tier 1 default
                }
            }

            if (resetAny)
            {
                MarkMobTypeTaskProgressDirty();
                Out.SendMessage("Your Frontier Monster Slaying task progress has received a daily reset!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
            }
        }

        public void StartOFBolsterEffect()
        {
            if (CharacterModeRules.IsRaceTo50(this))
                return;

            // Cancel existing bolster effects first
            ECSGameEffect existingBolster = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
            if (existingBolster != null)
                existingBolster.End();

            // Create and apply the bolster effect (200 hours duration like Thidranki)
            const int DURATION = 200 * 60 * 60 * 1000;
            ECSGameEffectFactory.Create(new(this, DURATION, 1), static (in ECSGameEffectInitParams i) => new Blackthorn_BGBolsterECSEffect(i));

            // Clear NPC cache so con colors recalculate based on new level
            PlayerObjectCache.Clear();
        }

        public void RefreshOFBolsterEffect()
        {
            // Cancel existing bolster effects first
            ECSGameEffect existingBolster = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
            if (existingBolster == null)
            {
                StartOFBolsterEffect();
                return;
            }
            Blackthorn_BGBolsterECSEffect bolsterEffect = existingBolster as Blackthorn_BGBolsterECSEffect;
            bolsterEffect.RecalculateBonuses();
             
            PlayerObjectCache.Clear();
        }

        /// <summary>
        /// Refreshes nearby target display levels for this player's client after this player's
        /// effective level changes. The client derives player con colors from the display level
        /// in the player-create packet, so changing only the local player's level leaves nearby
        /// player cons stale.
        /// </summary>
        public void RefreshNearbyPlayerDisplayLevels()
        {
            foreach (GamePlayer nearbyPlayer in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (nearbyPlayer == null || nearbyPlayer == this)
                    continue;

                Out.SendLivingDataUpdate(nearbyPlayer, false);
            }
        }

        /// <summary>
        /// Refreshes this player's display level for nearby clients after this player's
        /// effective level changes.
        /// </summary>
        public void RefreshPlayerDisplayLevelForNearbyPlayers()
        {
            foreach (GamePlayer nearbyPlayer in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (nearbyPlayer == null || nearbyPlayer == this)
                    continue;

                nearbyPlayer.Out.SendLivingDataUpdate(this, false);
            }
        }

        /// <summary>
        /// Returns the effective group size for intel and gate checks.
        /// See <see cref="GroupSizeCache.GetEffectiveSize"/> for full documentation.
        /// </summary>
        public int GetScoutingEffectiveGroupSize() => GroupSizeCache.GetEffectiveSize(this);

        /// <summary>
        /// The most recent scouting report this player received, reshown by /scout.
        /// </summary>
        public ScoutReport LastScoutReport { get; set; }

        private Zone _lastZone;

        //public event EventHandler<CraftItemEventArgs> OnItemCrafted;
        /*
        public event EventHandler<SalvageEventArgs> OnItemSalvaged;
        public event EventHandler<ExecuteCommandEventArgs> OnUseCommand;
        public event EventHandler<EnhanceEventArgs> OnEnhanceItem;
        public event EventHandler<UseAbilityEventArgs> OnUseAbility;
        public event EventHandler<UseAbilityEventArgs> OnChooseCraftSkill;
        public event EventHandler<ItemAddedArgs> OnItemAdded;
        public event EventHandler<MoveToEventArgs> OnChangedRegion;
        public event EventHandler<InteractWithEventArgs> OnInteractWithNPC;
        public event EventHandler<EnemyKilledEventArgs> OnEnemyKilled;
        public event EventHandler<LevelUpEventArgs> OnLevelUpEvent;*/

        public HashSet<int> CurrentQuestStepIDs { get; set; } = new();
        public List<PlayerRewardQuestProgress> CurrentRewardQuestProgress { get; set; } = new();

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<EPlayerAction, string> _onDoActionMeasureNames = new();

        /// <summary>
        /// Cheap check for whether <see cref="OnDoAction"/> has anything to run for an action that carries no
        /// built-in handling of its own. Used for actions that fire per hit, so it must not allocate.
        /// </summary>
        private bool HasActionListeners(EPlayerAction action)
        {
            if (TriggerManager.Triggers == null)
                return false;

            if (TriggerManager.HasStaticFunctions(action))
                return true;

            if (TriggerManager.TryGetTriggers(ETriggerOwnerType.AllPlayers, action, out List<Trigger> allPlayers) && allPlayers.Count > 0)
                return true;

            // Blackthorn quest steps override OnDoAction freely, so any of them counts as a listener.
            foreach (PlayerRewardQuestProgress progress in CurrentRewardQuestProgress)
            {
                if (progress is BlackthornQuest)
                    return true;
            }

            return HasQuestGoalTriggerFor(action);
        }

        public bool OnDoAction(EPlayerAction action, EventArgs eventArgs, PerformanceMeasurer measure = null)
        { 
            if (action == EPlayerAction.BuyItemFromMerchant && eventArgs is BuyItemFromMerchantEventArgs buyArgs &&
                buyArgs.Item != null && !string.IsNullOrWhiteSpace(buyArgs.Item.Id_nb))
            {
                global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.Progress(
                    this,
                    new global::Blackthorn.GS.QuestDirector.QuestDirectorObjectiveSignal(
                        "collect-item",
                        ItemId: buyArgs.Item.Id_nb,
                        Amount: buyArgs.Amount));
            }

            if (action == EPlayerAction.ItemEquipped && eventArgs is ItemEquippedArgs equippedArgs &&
                equippedArgs.Item != null && !string.IsNullOrWhiteSpace(equippedArgs.Item.Id_nb))
            {
                global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.Progress(
                    this,
                    new global::Blackthorn.GS.QuestDirector.QuestDirectorObjectiveSignal(
                        "equip-item",
                        ItemId: equippedArgs.Item.Id_nb));
            }

            DOL.GS.Tips.TipTriggers.OnAction(this, action, eventArgs);

            if (TriggerManager.Triggers == null) return false;

            PerformanceMeasurer ownedMeasure = null;
            if (measure == null)
            {
                ownedMeasure = BTUtils.MeasurePerformance(
                    _onDoActionMeasureNames.GetOrAdd(action, static a => $"OnDoAction_{a.GetStringValue()}"), 30);
                measure = ownedMeasure;
            }

            try
            {
                measure?.Start($"StaticFunctionsAndQuests");
                TriggerManager.TryStaticFunctions(action, this, eventArgs);
                foreach (PlayerRewardQuestProgress progress in CurrentRewardQuestProgress)
                {
                    PlayerRewardQuestProgress quest = progress;
                    if (quest is BlackthornQuest btQuest)
                    {
                        foreach (BlackthornQuestStep btQuestStep in btQuest.Goals)
                        {
                            if ((btQuest.CurrentGoal != null && btQuestStep.ID == btQuest.CurrentGoal.ID) || btQuestStep.IsActive)
                            {
                                btQuestStep.OnDoAction(action, eventArgs);

                                switch (action)
                                {
                                    case EPlayerAction.KillPlayer:
                                        btQuestStep.OnKillPlayer(eventArgs as EnemyKilledEventArgs);
                                        break;
                                    case EPlayerAction.KillMob:
                                        btQuestStep.OnKillMob(eventArgs as EnemyKilledEventArgs);
                                        break;
                                    case EPlayerAction.GroupLeaderKillMob:
                                        btQuestStep.OnGroupLeaderKillMob(eventArgs as EnemyKilledEventArgs);
                                        break;
                                    case EPlayerAction.InteractWithNPC:
                                        btQuestStep.OnInteractWithNPC(eventArgs as InteractWithEventArgs);
                                        break;
                                    case EPlayerAction.GiveItemToNPC:
                                        btQuestStep.OnGiveItemToNPC(eventArgs as ReceiveItemEventArgs);
                                        break;
                                    case EPlayerAction.Say:
                                        btQuestStep.OnSay(eventArgs as SayEventArgs);
                                        break;
                                    case EPlayerAction.WhisperToNPC:
                                        btQuestStep.OnWhisperWithNPC(eventArgs as WhisperEventArgs);
                                        break;
                                    case EPlayerAction.GiveItemToPlayer:
                                        btQuestStep.OnGiveItemToPlayer(eventArgs as ReceiveItemEventArgs);
                                        break;
                                    case EPlayerAction.LootItem:
                                        btQuestStep.OnLootItem(eventArgs as LootItemEventArgs);
                                        break;
                                }
                            }
                        }
                    
                    } else
                    {
                    
                    }
                }

                // Handle mob type tasks (standalone, no quest system)
                if (action == EPlayerAction.KillMob && eventArgs is EnemyKilledEventArgs killArgs)
                {
                    if (killArgs.Target is GameNPC npc)
                    {
                        MobTypeTaskHandler.OnMobKilled(this, npc);

                        foreach (RewardQuestTemplate questTemplate in npc.QuestTemplatesTargetingNpc)
                        {
							RewardQuestTemplate questDefinition = questTemplate;

                            if (!questTemplate.IsActive) continue;
                            if (!GetQuests.IsAreaQuest(questDefinition)) continue;

                            PlayerRewardQuestProgress existingQuest = FindQuestByIdentity(questDefinition);

                            if (existingQuest is AreaQuest existingAreaQuest)
                            {
                                continue;
                            }

                            if (!questTemplate.CheckQuestQualification(npc, this))
                            {
                                continue;
                            }

                            this.GiveQuest(questTemplate, isSilent: true);

                            PlayerRewardQuestProgress grantedQuest = FindQuestByIdentity(questDefinition);

                            if (grantedQuest is AreaQuest grantedAreaQuest)
                            {
                                Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
                                Out.SendMessage("You have a new task: " + grantedAreaQuest.Name, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                                //grantedAreaQuest.SetAreaActive(true);
                                //grantedCount++;
                            }
                        }


                    }
                }

                measure?.End($"StaticFunctionsAndQuests");

                bool anyTriggered = false;

                measure?.Start($"AllPlayers");

                if (TriggerManager.TryGetTriggers(ETriggerOwnerType.AllPlayers, action, out var temp))
                {
                    anyTriggered |= TryTriggerSnapshot(temp, eventArgs, measure);
                }

                measure?.End($"AllPlayers");
                measure?.Start($"QuestStep");

                foreach (var bq in QuestList.Keys)
                {
                    if (bq is PlayerRewardQuestProgress quest)
                    {
                        // Refreshing rewrites every goal's IsActive, so skip quests with nothing to fire.
                        if (!quest.HasGoalTriggerFor(action))
                            continue;

                        quest.RefreshActiveGoals();
                        foreach (var goal in quest.Goals)
                        {
                            if (quest.CanProcessGoal(goal))
                            {
                                foreach (var trigger in goal.Triggers)
                                {
                                    if (trigger.PlayerAction != action) continue;
                                    anyTriggered |= TryTriggerTrigger(trigger, eventArgs, measure);
                                }
                            }
                        }
                    }
                }
                /*
                Stopwatch oldIdeaWatch = Stopwatch.StartNew();
            
                if (TriggerManager.TryGetTriggers(ETriggerOwnerType.QuestStep, action, out temp))
                {
                    Out.SendMessage($"temp is {temp.Count} long", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    foreach (Trigger trigger in temp.ToList())
                    {
                        if (CurrentQuestStepIDs.Contains(trigger.OwnerIDInt))
                            anyTriggered |= TryTriggerTrigger(trigger, eventArgs, measure);
                    }
                }
                oldIdeaWatch.Stop();
                Out.SendMessage($"Took {oldIdeaWatch.ElapsedMilliseconds}ms for old, ", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);*/

                measure?.End($"QuestStep");

                return anyTriggered;
            }
            finally
            {
                ownedMeasure?.Dispose();
            }
        }

        public bool TryTriggerTrigger(Trigger trigger, EventArgs eventArgs, PerformanceMeasurer measure)
        {
            measure?.Start($"trigger_{trigger.DBTrigger?.ObjectId}");
            bool result = trigger.TryTrigger(this, eventArgs);
            measure?.End($"trigger_{trigger.DBTrigger?.ObjectId}");
            return result;
        }

        private bool TryTriggerSnapshot(List<Trigger> triggers, EventArgs eventArgs, PerformanceMeasurer measure)
        {
            int count = triggers?.Count ?? 0;
            if (count == 0)
            {
                return false;
            }

            Trigger[] snapshot = ArrayPool<Trigger>.Shared.Rent(count);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    snapshot[i] = triggers[i];
                }

                bool anyTriggered = false;
                for (int i = 0; i < count; i++)
                {
                    Trigger trigger = snapshot[i];
                    if (trigger != null)
                    {
                        anyTriggered |= TryTriggerTrigger(trigger, eventArgs, measure);
                    }
                }

                return anyTriggered;
            }
            finally
            {
                Array.Clear(snapshot, 0, count);
                ArrayPool<Trigger>.Shared.Return(snapshot);
            }
        }

        public override void UseSlot(int slot, int type)
        {
            if (IsRecording)
            {
                lock (Inventory.Lock)
                {
                    if (type == 0)
                    {
                        // Weapon slot uses are recorded as slot type (not item id) so macros work with any equipped weapon.
                        // Supports both clicking an equipped weapon slot AND clicking a weapon in the backpack.
                        eInventorySlot invSlot = (eInventorySlot)slot;
                        if (invSlot == eInventorySlot.RightHandWeapon || invSlot == eInventorySlot.LeftHandWeapon)
                        {
                            RecordWeaponSlotUse("righthand", "RightHand");
                        }
                        else if (invSlot == eInventorySlot.TwoHandWeapon)
                        {
                            RecordWeaponSlotUse("twohand", "TwoHanded");
                        }
                        else if (invSlot == eInventorySlot.DistanceWeapon)
                        {
                            RecordWeaponSlotUse("ranged", "Ranged");
                        }
                        else
                        {
                            // Backpack slot — derive weapon type from Item_Type of the item.
                            DbInventoryItem useItem = Inventory.GetItem(invSlot);
                            if (useItem != null && useItem.Item_Type == Slot.RIGHTHAND)
                                RecordWeaponSlotUse("righthand", "RightHand");
                            else if (useItem != null && useItem.Item_Type == Slot.LEFTHAND)
                                RecordWeaponSlotUse("lefthand", "LeftHand"); // left-hand weapons switch to standard slot
                            else if (useItem != null && useItem.Item_Type == Slot.TWOHAND)
                                RecordWeaponSlotUse("twohand", "TwoHanded");
                            else if (useItem != null && useItem.Item_Type == Slot.RANGED)
                                RecordWeaponSlotUse("ranged", "Distance");
                            else if (useItem != null && (useItem.SpellID > 0 || useItem.SpellID1 > 0))
                                RecordItemCharge(useItem, useItem.SpellID > 0 ? 1 : 2);
                            else
                                Out.SendMessage("[Sequence] Only weapons can be recorded as item uses. You can also record items by clicking the item or charge.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        return;
                    }
                    else
                    {
                        DbInventoryItem useItem = Inventory.GetItem((eInventorySlot)slot);
                        if (useItem != null)
                        {
                            RecordItemCharge(useItem, type);
                            return;
                        }
                    }
                }
            }

            base.UseSlot(slot, type);

            if (!IsRecording)
            {
                lock (Inventory.Lock)
                {
                    DbInventoryItem useItem = Inventory.GetItem((eInventorySlot)slot);
                    if (useItem != null)
                        OnDoAction(EPlayerAction.UseItem, new UseItemEventArgs(useItem));
                }
            }
        }

        protected override void UseItemCharge(DbInventoryItem useItem, int type)
        {
            if (IsRecording)
            {
                RecordItemCharge(useItem, type);
                return;
            }
            base.UseItemCharge(useItem, type);
        }

        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            base.Notify(e, sender, args);

            if (e == GamePlayerEvent.GameEntered)
            {
                // Resolve account preferences at login, never during a kill broadcast.
                _ = AccountSettings;
                // Not held here: saved effects are restored just after this, and a downlevel started
                // first would meet the one restored. The objective sweep holds them moments later.
                RealmPointSharingPolicy.PayPending(this);
                RealmObjectiveService.PayPending(this);
                RealmObjectiveService.SendRunningObjectives(this);
                // Swap bolster quickbars in or out once the launcher has connected.
                BolsterQuickbarService.OnGameEntered(this);
                // Bring back the /questsview tracker if it was left open last session.
                QuestTrackerWindowService.OnGameEntered(this);
            }
            else if (e == GamePlayerEvent.RegionChanged)
            {
                // An objective won while this player was between regions could not pay them there
                // and then, so what it banked for them is collected as they arrive.
                RealmObjectiveService.PayPending(this);
                ObjectiveDownlevel.Refresh(this);
                // A bolster that ended while the player was between regions could not swap the quickbars.
                BolsterQuickbarService.ReconcileSoon(this);
            }
            else if (e == GamePlayerEvent.LevelUp)
            {
                ObjectiveDownlevel.Refresh(this);
            }

            if (e == GamePlayerEvent.GameEntered && CharacterModeRules.IsI50(this))
            {
                bool statsAreCorrect = CharacterStatValidator.ValidateCurrentStats(this, out int distributedPoints);
                if (!statsAreCorrect && I50StatRepair.TryRepair(this, out int adjustedStatPoints))
                {
                    GameServer.Database.SaveObject(DBCharacter);
                    Out.SendCharStatsUpdate();
                    Out.SendUpdatePoints();
                    log.Warn($"Repaired {adjustedStatPoints} i50 stat points for {Name} ({ObjectId}).");
                    Out.SendMessage("Your i50 stats were not correct and have been fixed automatically.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else if (!statsAreCorrect)
                {
                    Out.SendMessage("Your i50 stats are not correct. Please contact the Blackthorn team.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    log.Warn($"i50 stat validation failed for {Name} ({ObjectId}); distributed points: {distributedPoints}.");
                }
            }

            if (e.Name != PlayerInventoryEvent.ItemAdded.Name && e.Name != GamePlayerEvent.SalvageItem.Name)
                return;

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

                //var rArgs = (sa)args;
                //todo: only add this quest (to enhance) if they have enough mats + primary craft
                //questIdsToGive.Add(3);
                
            }
            if (questIdsToGive.Count > 0)
            {
                HashSet<int> doneOrInProgressDbQuestIds = new();
                foreach (AbstractQuest quest in GetFinishedQuests())
                {
                    if (quest is PlayerRewardQuestProgress rewardQuest && rewardQuest.DBDataQuest != null)
                    {
                        doneOrInProgressDbQuestIds.Add(rewardQuest.DBDataQuest.ID);
                    }
                }

                foreach (var quest in this.QuestList.Keys)
                {
                    if (quest is PlayerRewardQuestProgress rquest && rquest.DBDataQuest != null)
                    {
                        doneOrInProgressDbQuestIds.Add(rquest.DBDataQuest.ID);
                    }
                }
                foreach (var questId in questIdsToGive)
                {
                    if (doneOrInProgressDbQuestIds.Contains(questId))
                    {

                    }
                    else
                    {
                        GiveQuest(questId);
                    }
                }
            }
        }

        public override void DealDamage(AttackData ad)
        {
            base.DealDamage(ad);

            // Only trigger for enemies (GameNPC or other GameLiving that are not this player)
            if (ad.Target is GameLiving enemy && enemy != this && ad.Damage > 0 && HasActionListeners(EPlayerAction.DamageEnemy))
            {
                this.OnDoAction(EPlayerAction.DamageEnemy, new DamageEnemyEventArgs(enemy, ad.DamageType, ad.Damage, ad.CriticalDamage));
            }
        }

        private PlayerRewardQuestProgress FindQuestByIdentity(RewardQuestBase questTemplate)
        {
            if (questTemplate == null)
            {
                return null;
            }

            foreach (AbstractQuest quest in QuestList.Keys)
            {
                if (quest is PlayerRewardQuestProgress rewardQuest && PlayerRewardQuestProgress.IsSameQuestIdentity(rewardQuest, questTemplate))
                {
                    return rewardQuest;
                }
            }

            return null;
        }

        private static RewardQuestTemplate FindDataQuestById(int questId)
        {
            foreach (RewardQuestTemplate questTemplate in GameObject.DataQuestCache)
            {
                if (questTemplate != null && questTemplate.ID == questId)
                {
                    return questTemplate;
                }
            }

            return null;
        }

        public void GiveQuest(int questId, bool isSilent = false, bool isRepeatable = false)
        {
            RewardQuestTemplate questTemplate = FindDataQuestById(questId);
            if (questTemplate == null)
            {
                log.Error($"Dynamic quests can't find questId: {questId}");
                return;
            }
            if (questTemplate.DBDataQuest == null)
            {
                log.Error($"GiveQuest - there's no dbdataquest, we need to fix this, we shouldnt reply on the dbquest");
                return;
            }
            GiveQuest(questTemplate, isSilent, isRepeatable);
        }
        public void GiveQuest(RewardQuestTemplate questTemplate, bool isSilent = false, bool isRepeatable = false)
        {
            RewardQuestTemplate baseQuest = questTemplate;

            DbCharacterXRewardQuest charQuest = isRepeatable ? PlayerRewardQuestProgress.CreateNewCharacterQuest(this, baseQuest, true) : PlayerRewardQuestProgress.GetCharacterQuest(this, baseQuest, true);
            //25th june 2025, this might be wrong? what if the quest has no dbquest..



            PlayerRewardQuestProgress progress = QuestManager.CreatePlayerRewardQuest(this, questTemplate, questTemplate.ProgressType.FullName, charQuest);
            PlayerRewardQuestProgress dq = progress;
            dq.Step = 1;
            this.AddQuest(dq);
            dq.RefreshActiveGoals();
            if (!isSilent)
            {
                this.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
                this.Out.SendMessage("You have acquired the quest: " + dq.Name, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }

            // Fire the GiveQuest action for triggers
            OnDoAction(EPlayerAction.GiveQuest, new GiveQuestEventArgs(baseQuest.ID, null, isSilent));

            this.OnQuestsChanged();
            this.Out.SendQuestListUpdate();
        }


        public void GiveQuests(List<int> questIds, bool isSilent = false, bool isRepeatable = false)
        {
            foreach (int questId in questIds)
            {
                RewardQuestTemplate questTemplate = FindDataQuestById(questId);
                if (questTemplate == null)
                {
                    log.Error($"Dynamic quests can't find questId: {questId}");
                    return;
                }
                if (questTemplate.DBDataQuest == null)
                {
                    log.Error($"GiveQuest - there's no dbdataquest, we need to fix this, we shouldnt reply on the dbquest");
                    return;
                }

                RewardQuestTemplate baseQuest = questTemplate;
                DbCharacterXRewardQuest charQuest = isRepeatable ? PlayerRewardQuestProgress.CreateNewCharacterQuest(this, baseQuest, true) : PlayerRewardQuestProgress.GetCharacterQuest(this, baseQuest, true);

               
                PlayerRewardQuestProgress progress = QuestManager.CreatePlayerRewardQuest(this, questTemplate, questTemplate.ProgressType.FullName, charQuest);
                PlayerRewardQuestProgress dq = progress;

                dq.Step = 1;
                this.AddQuest(dq);
                if (dq.Goals.Count > 0)
                {
                    foreach (DQRQuestGoal goal in dq.Goals)
                    {
                        if (!goal.IsActive)
                        {
                            dq.Goals[0].IsActive = true;
                            break;
                        }
                    }
                }
                if (!isSilent)
                {
                    this.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
                    this.Out.SendMessage("You have acquired the quest: " + dq.Name, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                }

                // Fire the GiveQuest action for triggers
                OnDoAction(EPlayerAction.GiveQuest, new GiveQuestEventArgs(questId, null, isSilent));
            }
            this.OnQuestsChanged();
        }

        /*public List<Trigger> Triggers
        {
            get;
            set;
        } = new();*/
        /// <summary>
        /// Called when the player's quest collection or other structural quest data changes.
        /// </summary>
        public long QuestStateVersion => Volatile.Read(ref _questStateVersion);
        private long _questStateVersion;
        public long ExplorationStateVersion => Volatile.Read(ref _explorationStateVersion);
        private long _explorationStateVersion;
        /// <summary>
        /// Moves only when quests are taken, finished or dropped (<see cref="OnQuestsChanged"/>), not on
        /// every kill or step: what the available-quest catalog depends on.
        /// </summary>
        public long QuestSetVersion => Volatile.Read(ref _questSetVersion);
        private long _questSetVersion;

        public void OnQuestsChanged()
        {
            RefreshQuestState(notifyLauncher: true);
        }

        /// <summary>
        /// Invalidates the cached quest snapshot after a progress change without asking the
        /// launcher to refetch it. QuestProgressUpdated carries the corresponding UI delta.
        /// </summary>
        public void OnQuestProgressChanged()
        {
            RefreshQuestState(notifyLauncher: false);
        }

        private void RefreshQuestState(bool notifyLauncher)
        {
            Interlocked.Increment(ref _questStateVersion);
            if (notifyLauncher)
                Interlocked.Increment(ref _questSetVersion);
           // this.CurrentQuestStepIDs = QuestList.Keys.Where(a => a is PlayerRewardQuestProgress).SelectMany(a => (a as PlayerRewardQuestProgress).Goals.Select(a => a.DBStepID)).ToList();
            HashSet<int> currentQuestStepIds = new();
            List<PlayerRewardQuestProgress> currentQuests = new();
            foreach (AbstractQuest quest in QuestList.Keys)
            {
                if (quest is not PlayerRewardQuestProgress rewardQuest)
                {
                    continue;
                }

                currentQuests.Add(rewardQuest);
                if (rewardQuest.CurrentGoal != null && rewardQuest.CurrentGoal.Current < rewardQuest.CurrentGoal.Target)
                {
                    currentQuestStepIds.Add(rewardQuest.CurrentGoal.ID);
                }
            }

            CurrentQuestStepIDs = currentQuestStepIds;
            CurrentRewardQuestProgress = currentQuests;
           // Triggers = TriggerManager.GetTriggers(ETriggerOwnerType.AllPlayers, action).ToList();

            if (notifyLauncher)
            {
                this.WebSocket?.SendRefetchQuests();
            }

        }

        public void OnExplorationChanged()
        {
            Interlocked.Increment(ref _explorationStateVersion);
        }

        public override void Die(GameObject killer) 
        {
            base.Die(killer);

            if (CurrentZone != null && CurrentZone.IsRvR)
            {
                foreach (DbInventoryItem item in this.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (item.Id_nb.Contains("ethereal_orb_")) //lazy but screw it
                    {
                        // 50% chance to drop each orb
                        if (Util.Chance(50))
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
        }

        /// <summary>
        /// Reset the serialized spec to the default skill levels
        /// </summary>
        /// <param name="serializedSpec">The serializedSpec to set to default</param>
        /// <returns></returns>
        internal string ResetSerializedSpec(string serializedSpec)
        {
            // Regex pattern to match the skill levels
            // Pattern machted sample: Light|<number>;Mana|<number>;Void|<number>
            string pattern = @"(?<=[|])\d+";

            // Replace all skill levels with 1
            return Regex.Replace(serializedSpec, pattern, "1");
        }

        protected override bool RespecAllLines(bool resetSpecs = false)
        {
            bool ok = base.RespecAllLines();

            foreach (DBSpec spec in Specs)
            {
                if (spec.Active || resetSpecs)
                {
                    spec.SerializedSpecs = DBCharacter.SerializedSpecs;
                    spec.SerializedRealmAbilities = DBCharacter.SerializedRealmAbilities;
                    spec.Dirty = true;
                }
            }

            return ok;
        }

        public override List<Ability> RefreshSpecDependantSkills(bool sendMessages)
        {
            List<Ability> newAbilities = base.RefreshSpecDependantSkills(sendMessages);

            if (ObjectState == eObjectState.Active && Bolstered)
                RefreshBolsterEffect(false);

            return newAbilities;
        }

        public void RefreshBolsterEffect(bool refreshNpcs = true)
        {
            switch (BolsterType)
            {
                case EBolsterType.Thidranki:
                    {
                        ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                        if (bolsterEffect is Blackthorn_BGBolsterECSEffect btBolster)
                        {
                            // Recalculate in-place — same pattern as OF bolster, no destroy/recreate cycle
                            btBolster.RecalculateBonuses();
                        }
                        else
                        {
                            IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                            handler?.Execute(null, this);
                        }
                        if (refreshNpcs)
                            PlayerObjectCache.Clear();
                    }
                    break;
                case EBolsterType.OldFrontiers:
                    RefreshOFBolsterEffect();
                    break;
                case EBolsterType.DownLevel:
                    {
                        ECSGameEffect downLevelEffect = EffectListService.GetEffectOnTarget(this, eEffect.DownLevel);
                        if (downLevelEffect is DownLevelECSEffect dlEffect)
                        {
                            // Recalculate in-place — same pattern as bolster, no destroy/recreate cycle
                            dlEffect.RecalculateBonuses();
                        }
                        else
                        {
                            StartDownLevelEffect();
                        }
                    }
                    break;
            }
        }

        /// <summary>
        /// The level a low level dungeon objective holds this player at, or 0 while nothing does.
        /// While it is set the player cannot change their downlevel and group level sync passes
        /// them by. Owned by <see cref="ObjectiveDownlevel"/>.
        /// </summary>
        public byte HeldDownLevel { get; set; }

        public void StartDownLevelEffect()
        {
            ECSGameEffect downLevelEffect = EffectListService.GetEffectOnTarget(this, eEffect.DownLevel);
            if (downLevelEffect is DownLevelECSEffect dlEffect)
            {
                dlEffect.RecalculateBonuses();
            }
            else
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler(Abilities.Blackthorn_DownLevel);
                handler?.Execute(null, this);
            }
            PlayerObjectCache.Clear();
        }

        public void CleanupPreBolsterEffects()
        {
            bool hadPoison = false;
            foreach(var item in m_inventory.AllItems)
            {
                // Only clear poison from weapons/equipped items, NOT from poison potion items themselves
                // Poison potions have Object_Type == eObjectType.Poison (46)
                if(item.PoisonSpellID != 0 && item.Object_Type != (int)eObjectType.Poison)
                {
                    item.PoisonCharges = 0;
                    item.PoisonMaxCharges = 0;
                    item.PoisonSpellID = 0;
                    hadPoison = true;
                }
            }

            if (hadPoison)
            {
                Out.SendMessage("Poisons were removed from your weapons due to effective level adjustment", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }
        }


        public override byte GetDisplayLevel(GamePlayer viewer)
        {
            if (ReferenceEquals(this, viewer))
                return base.GetDisplayLevel(viewer);

            bool isEnemyRealmPlayer = viewer.Realm != eRealm.None
                && Realm != eRealm.None
                && Realm != viewer.Realm;
            bool hasEffectiveLevelOverride = BolsterType != EBolsterType.None;
            bool forceYellow = isEnemyRealmPlayer
                && IsAlive
                && LevelToUse >= 36
                && LevelToUse < viewer.LevelToUse;

            // Unadjusted dead players show their actual level. Adjusted players
            // must continue using their effective level for the client con.
            if (!IsAlive && !hasEffectiveLevelOverride)
                return base.GetDisplayLevel(viewer);

            if (!viewer.Bolstered && !hasEffectiveLevelOverride && !forceYellow)
                return base.GetDisplayLevel(viewer);

            int conLevel = GameObject.GetConLevel(viewer.LevelToUse, LevelToUse);
            if (forceYellow)
                conLevel = (int)ConColor.Yellow;

            int viewerDisplayLevel = viewer.GetDisplayLevel(viewer);
            return (byte)CharacterConLevelGrid.GetLevelFromCharacterConLevel(viewerDisplayLevel, conLevel);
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

        public bool IsYetToStartQuest(int id)
        {
            if (HasCompletedDQuest(id)) return false;
            foreach (var quest in this.QuestList.Keys)
            {
                if (quest is PlayerRewardQuestProgress rquest && rquest.ID == id) return false;
            }
            return true;
        }
        public bool HasCompletedDQuest(RewardQuestTemplate questTemplate)
        {
            return HasCompletedDQuest(questTemplate.ID);
        }
        public bool HasCompletedDQuest(int questId)
        {
            foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is PlayerRewardQuestProgress dq && (q as PlayerRewardQuestProgress).ID == questId)
                {
                    if (q.IsDoingQuest() || (q as PlayerRewardQuestProgress).Count >= dq.MaxQuestCount)
                    {
                        return true; // player has done this quest the max number of times
                    }
                }
            }
            return false;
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
                if (IsSimulatedPlayer || BTPlayerType == BTPlayerType.LoadTestWizard)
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

        DBAccountSettings m_accountSettings;
        public KillSpamMode KillSpamMode => KillSpamSettingsService.Normalize(m_accountSettings?.KillSpamMode ?? 0);

        public DBAccountSettings AccountSettings
        {
            get
            {
                if (m_accountSettings == null && Client != null && Client.Account != null)
                {
                    m_accountSettings = GameServer.Database.FindObjectByKey<DBAccountSettings>(Client.Account.Name);
                    
                    // Create account settings if they don't exist
                    if (m_accountSettings == null)
                    {
                        m_accountSettings = new DBAccountSettings
                        {
                            AccountName = Client.Account.Name,
                            CreatedAt = DateTime.Now
                        };
                        GameServer.Database.AddObject(m_accountSettings);
                    }
                }
                return m_accountSettings;
            }
            set
            {
                m_accountSettings = value;
            }
        }

        private RealmPointSharingPolicy.ShareTarget m_realmPointShareTarget;

        /// <summary>
        /// The character this player's realm point shares go to, resolved once per login so a kill
        /// costs no lookup. Read through <see cref="RealmPointSharingPolicy.GetTarget(GamePlayer)"/>.
        /// </summary>
        public RealmPointSharingPolicy.ShareTarget RealmPointShareTarget => m_realmPointShareTarget;

        /// <summary>Whether the share target has been resolved yet, since "nothing set" is a real answer.</summary>
        public bool RealmPointShareTargetResolved { get; private set; }

        public void SetRealmPointShareTarget(RealmPointSharingPolicy.ShareTarget target)
        {
            m_realmPointShareTarget = target;
            RealmPointShareTargetResolved = true;
        }

        private IList<DBPlayerEntityInfluence> m_entityInfluences;
        public IList<DBPlayerEntityInfluence> EntityInfluences
        {
            get
            {
                if (m_entityInfluences == null)
                {
                    m_entityInfluences = GameServer.Database.SelectObjects<DBPlayerEntityInfluence>(DB.Column("PlayerID").IsEqualTo(InternalID)).ToList() ?? [];
                }
                return m_entityInfluences;
            }
            set
            {
                m_entityInfluences = value;
            }
        }
        
        /// <summary>
        /// Override of the CraftingSpeed property to add town influence bonus
        /// </summary>
        public override double CraftingSpeed
        {
            get
            {
                // Get the base crafting speed from the parent class
                double speed = base.CraftingSpeed;
                
                // Check if the player is in a town using DynamicQuestGenService.FindTownInfluenceController
                NPCArea_TownInfluence townController = QuestGenTimer.FindTownInfluenceController(
                    this.CurrentRegionID, this.X, this.Y, this.Z);
                
                if (townController != null)
                {
                    // Get the player's influence in this town
                    int influence = GetEntityInfluence(townController.Name);
                    
                    if (influence > 0)
                    {
                        // Calculate bonus based on influence
                        // For example: 1% bonus per 100 influence points, capped at 50%
                        double influenceBonus = Math.Min(influence / 100.0 * 0.01, 0.5);
                        
                        // Apply the bonus
                        double before = speed;
                        speed *= (1.0 + influenceBonus);
                        TraceCraftingSpeed(step: $"Town influence {townController.Name} ({influence} pts)", before: before, after: speed);
                        Out.SendMessage($"Your influence in {townController.Name} grants you a {Math.Round(influenceBonus * 100)}% crafting speed bonus!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }

                var accountsHelped = AccountAssistanceCraftingManager.Instance.GetAccountsHelped(AccountName, (byte)Realm);
                if (accountsHelped > 0)
                {
                    double helperBonus = Math.Min(accountsHelped * Properties.CRAFTING_SPEED_PER_HELPED_ACCOUNT, Properties.CRAFTING_SPEED_CAP_FROM_HELPED_ACCOUNTS); // 1% per account helped, max 300%
                    double before = speed;
                    speed *= (1.0 + helperBonus);
                    TraceCraftingSpeed(step: $"Helped accounts ({accountsHelped})", before: before, after: speed);
                    double helperBonusPercent = Math.Round(helperBonus * 100);
                    if (helperBonusPercent > 0)
                        Out.SendMessage($"Your contribution to the strength of the realm grants you a {helperBonusPercent}% crafting speed bonus!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

                /*SpellCrafting.SpellcraftEnhancementBuff spellcraftBuff = SpellCrafting.GetEquippedSpellcraftEnhancementBuff(this);
                if (spellcraftBuff != null && spellcraftBuff.CraftSpeedBonus > 0)
                    speed *= (1.0 + spellcraftBuff.CraftSpeedBonus);*/
                
                return speed;
            }
        }
        
        /// <summary>
        /// Gets the influence value for a specific entity
        /// </summary>
        /// <param name="entityName">The name of the entity</param>
        /// <returns>The influence value, or 0 if not found</returns>
        public int GetEntityInfluence(string entityName)
        {
            var influence = EntityInfluences.FirstOrDefault(i => i.EntityName == entityName);
            return influence?.Value ?? 0;
        }
        
        /// <summary>
        /// Sets the influence value for a specific entity
        /// </summary>
        /// <param name="entityName">The name of the entity</param>
        /// <param name="value">The influence value to set</param>
        public void SetEntityInfluence(string entityName, int value)
        {
            var influence = EntityInfluences.FirstOrDefault(i => i.EntityName == entityName);
            
            if (influence == null)
            {
                influence = new DBPlayerEntityInfluence
                {
                    PlayerID = InternalID,
                    EntityName = entityName,
                    Value = value,
                    CreatedAt = DateTime.Now
                };
                
                EntityInfluences.Add(influence);
                GameServer.Database.AddObject(influence);
            }
            else
            {
                influence.Value = value;
                influence.Dirty = true;
                GameServer.Database.SaveObject(influence);
            }
        }
        
        /// <summary>
        /// Modifies the influence value for a specific entity by adding the specified amount
        /// </summary>
        /// <param name="entityName">The name of the entity</param>
        /// <param name="amount">The amount to add (can be negative to decrease)</param>
        /// <returns>The new influence value</returns>
        public int IncreaseEntityInfluence(string entityName, int amount)
        {
            return 0;

            int currentValue = GetEntityInfluence(entityName);
            int newValue = currentValue + amount;
            SetEntityInfluence(entityName, newValue);
            string msg = $"You gain +{amount} reputation in {entityName}!";
            if (amount < 0)
            {
                msg = $"You lose {Math.Abs(amount)} reputation in {entityName}!";
            }
            Out.SendMessage(msg, eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            return newValue;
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
                            SerializedRealmAbilities = this.DBCharacter.SerializedRealmAbilities,
                            AutomaticBackupStyles = this.DBCharacter.AutomaticBackupStyles ?? string.Empty,
                            Active = true,
                            SpecId = 1,
                        };

                        // And one without any points spent
                        string resetSerializedSpec = this.ResetSerializedSpec(this.DBCharacter.SerializedSpecs);
                        var spec2 = new DBSpec
                        {
                            DOLCharacters_ID = this.DBCharacter.ObjectId,
                            SerializedSpecs = resetSerializedSpec,
                            SerializedRealmAbilities = "",
                            AutomaticBackupStyles = string.Empty,
                            Active = false,
                            SpecId = 2,
                        };

                        _specs.Add(spec1);
                        _specs.Add(spec2);
                        GameServer.Database.AddObject(_specs);
                    }
                    else
                    {
                        // Rows written before automatic backup styles became per spec swap have no value yet.
                        // A null column means "never set", so seed it with the character wide map to avoid losing it.
                        for (int i = 0; i < _specs.Count; i++)
                        {
                            DBSpec spec = _specs[i];

                            if (spec.AutomaticBackupStyles != null)
                                continue;

                            spec.AutomaticBackupStyles = this.DBCharacter.AutomaticBackupStyles ?? string.Empty;
                            spec.Dirty = true;
                        }
                    }
                }

                return _specs;
            }
            set { _specs = value; }
        }

        public DBSpec GetActiveSpec()
        {
            return Specs.FirstOrDefault(s => s.Active);
        }

        private int _mSpecIdBeforeSwitching = 0;

        public int SpecIdBeforeSwitching
        {
            get
            {
                if (_mSpecIdBeforeSwitching == 0)
                    _mSpecIdBeforeSwitching = GetActiveSpec().SpecId;

                return _mSpecIdBeforeSwitching;
            }
        }

        public bool TryActivateSpecWithoutLogout(int targetSpecId, out string error)
        {
            error = null;

            if (!SpecSwapService.TryValidateLiveSwapState(this, out error))
                return false;

            DBSpec currentSpec = GetActiveSpec();
            DBSpec targetSpec = Specs.FirstOrDefault(spec => spec.SpecId == targetSpecId);
            if (currentSpec == null)
            {
                error = "You don't have an active spec to switch from.";
                return false;
            }
            if (targetSpec == null)
            {
                error = $"Spec swap #{targetSpecId} is not available.";
                return false;
            }
            if (currentSpec.SpecId == targetSpec.SpecId)
            {
                error = $"Spec swap #{targetSpecId} is already active.";
                return false;
            }

            // Persist the outgoing build before changing any in-memory skill levels.
            _mSpecIdBeforeSwitching = currentSpec.SpecId;
            SaveSkillsToCharacter();

            EndOutgoingSpecEffects();

            try
            {
                ApplyStoredSpecSkills(targetSpec);

                currentSpec.Active = false;
                currentSpec.Dirty = true;
                targetSpec.Active = true;
                targetSpec.Dirty = true;
                DBCharacter.SerializedSpecs = targetSpec.SerializedSpecs;
                DBCharacter.SerializedRealmAbilities = targetSpec.SerializedRealmAbilities;
                DBCharacter.AutomaticBackupStyles = targetSpec.AutomaticBackupStyles ?? string.Empty;
                DBCharacter.SpecSwapId = (byte)targetSpecId;
                DBCharacter.Dirty = true;
                Client.Account.ActiveSpecId = (byte)targetSpecId;
                _mSpecIdBeforeSwitching = targetSpecId;

                if (!GameServer.Database.SaveObject(Specs) || !GameServer.Database.SaveObject(DBCharacter))
                    throw new InvalidOperationException("Could not persist the selected spec.");
            }
            catch (Exception ex)
            {
                log.Error($"Spec swap failed for {Name}; restoring spec {currentSpec.SpecId}.", ex);
                currentSpec.Active = true;
                currentSpec.Dirty = true;
                targetSpec.Active = false;
                targetSpec.Dirty = true;
                DBCharacter.SerializedSpecs = currentSpec.SerializedSpecs;
                DBCharacter.SerializedRealmAbilities = currentSpec.SerializedRealmAbilities;
                DBCharacter.AutomaticBackupStyles = currentSpec.AutomaticBackupStyles ?? string.Empty;
                DBCharacter.SpecSwapId = (byte)currentSpec.SpecId;
                Client.Account.ActiveSpecId = (byte)currentSpec.SpecId;
                _mSpecIdBeforeSwitching = currentSpec.SpecId;
                ApplyStoredSpecSkills(currentSpec);
                GameServer.Database.SaveObject(Specs);
                GameServer.Database.SaveObject(DBCharacter);
                RefreshAfterSpecSwap();
                error = "Your spec swap could not be saved. Your previous build has been restored.";
                return false;
            }

            // The coordinator refreshes skills before sending its ordered client
            // marker. If transport fails, it retries that refresh without applying
            // or persisting the build again.
            return true;
        }

        protected void EndOutgoingSpecEffects()
        {
            // Summon/charm lifetimes belong to the pet, not this player's effect
            // list. Release the main pet regardless of the currently selected
            // target; the normal release path also cleans up commander minions.
            if (ControlledBrain is ControlledMobBrain petBrain)
                petBrain.OnRelease();

            // Keep debuffs, immunity timers and resurrection illness: swapping must
            // not act as a free purge. Remove buffs supplied by the outgoing build.
            foreach (ECSGameEffect effect in effectListComponent.GetEffects())
            {
                if (effect.HasPositiveEffect && effect is not ECSImmunityEffect &&
                    effect is not Blackthorn_BGBolsterECSEffect && effect is not DownLevelECSEffect)
                    effect.End();
            }
            foreach (ECSGameEffect effect in effectListComponent.GetPulseEffects())
                effect.End();
            CancelAllConcentrationEffects();
        }

        protected void ApplyStoredSpecSkills(DBSpec targetSpec)
        {
            List<RealmAbility> targetRealmAbilities = new();
            foreach (string serializedAbility in Util.SplitCSV(targetSpec.SerializedRealmAbilities ?? string.Empty))
            {
                string[] values = serializedAbility.Split('|');
                if (values.Length != 2 || !int.TryParse(values[1], out int level) || level < 1 ||
                    SkillBase.GetAbility(values[0], level) is not RealmAbility realmAbility)
                    throw new InvalidOperationException($"Invalid realm ability in spec {targetSpec.SpecId}.");
                targetRealmAbilities.Add(realmAbility);
            }

            HashSet<string> previousSpecAbilityKeys = new(StringComparer.OrdinalIgnoreCase);
            foreach (Specialization specialization in GetSpecList())
            {
                foreach (Ability ability in specialization.GetAbilitiesForLiving(this))
                    previousSpecAbilityKeys.Add(ability.KeyName);
            }
            foreach (RealmAbility ability in GetRealmAbilities())
                previousSpecAbilityKeys.Add(ability.KeyName);
            // Do not call RespecRealm here: it saves skills, which would overwrite
            // a stored build during rollback, and it is unnecessary for a swap.
            m_realmAbilities.Clear();

            foreach (Specialization specialization in GetSpecList())
            {
                if (specialization.Trainable)
                    specialization.Level = 1;
            }
            LoadClassSpecFromString(targetSpec.SerializedSpecs);

            foreach (RealmAbility realmAbility in targetRealmAbilities)
                AddRealmAbility(realmAbility, false);

            Dictionary<string, int> targetAbilityLevels = new(StringComparer.OrdinalIgnoreCase);
            foreach (Specialization specialization in GetSpecList())
            {
                foreach (Ability ability in specialization.GetAbilitiesForLiving(this))
                {
                    if (!targetAbilityLevels.TryGetValue(ability.KeyName, out int level) || ability.Level > level)
                        targetAbilityLevels[ability.KeyName] = ability.Level;
                }
            }
            foreach (string abilityKey in previousSpecAbilityKeys)
            {
                Ability existing = GetAbility(abilityKey);
                if (existing != null && (!targetAbilityLevels.TryGetValue(abilityKey, out int level) || existing.Level != level))
                    RemoveAbility(abilityKey, false);
            }

            styleComponent.NextCombatStyle = null;
            styleComponent.NextCombatBackupStyle = null;
            styleComponent.AwaitingBackupInput = false;
            styleComponent.RemoveAllStyles();
            RemoveAllSpellLines();
            // Realm abilities must be present before this refresh activates them.
            RefreshSpecDependantSkills(false);
            if (styleComponent is PlayerStyleComponent playerStyles)
                playerStyles.LoadAutomaticBackupStyles(targetSpec.AutomaticBackupStyles);
        }

        public void RefreshAfterSpecSwap()
        {
            castingComponent.UpdateSequences();
            if (Bolstered)
                RefreshBolsterEffect(false);
            Health = Math.Min(Health, MaxHealth);
            Mana = Math.Min(Mana, MaxMana);
            Endurance = Math.Min(Endurance, MaxEndurance);
            Out.SendUpdatePlayerSkills(true);
            Out.SendUpdatePoints();
            Out.SendUpdatePlayer();
            Out.SendCharResistsUpdate();
            Out.SendCharStatsUpdate();
            // Live disabled-skill entries already contain absolute expiry times.
            // Reloading saved durations here would restart cooldowns on each swap.
            this.UpdateDisabledSkills();
            UpdatePlayerStatus();
        }

        public override void SaveIntoDatabase()
        {
            base.SaveIntoDatabase();

            if (Interlocked.Exchange(ref _realmSwitchingTimerUnsaved, false))
                RealmSwitchingTimer.SaveTimer(this);

            // Bots save often and in their thousands; their progress isn't worth an audit trail.
            if (this is not Commands.FakePlayer)
                AuditLogService.Record(this, AuditLogService.PlayerProgression,
                    AuditLogService.SnapshotPlayerProgression(this));

            // Logout and linkdeath save here; retry any discoveries still queued for the background writer.
            ExplorationStorageService.RequestFlush();
            DOL.GS.MapFog.MapFogStorage.Save(MapFogState);

            if (this.Settings != null)
            {
                if (FrontierParticipant != null)
                {
                    var frontierSnapshot = FrontierParticipant.GetPersistenceSnapshot();
                    Settings.PersonalBountyPool = frontierSnapshot.personalBountyPool;
                    Settings.StealableBountyPool = frontierSnapshot.stealableBountyPool;
                    Settings.TotalEffort = frontierSnapshot.totalEffort;
                    Settings.LastBountyUpdate = DateTime.UtcNow;
                }
                
                if (ThidParticipant != null)
                {
                    Settings.ThidTotalEffort = ThidParticipant.TotalEffort;
                    Settings.ThidPlayerKills = ThidParticipant.PlayerKills;
                    Settings.ThidLordKills = ThidParticipant.LordKills;
                    Settings.ThidGuardKills = ThidParticipant.GuardKills;
                    Settings.ThidMobKills = ThidParticipant.MobKills;
                    Settings.LastThidUpdate = DateTime.UtcNow;
                }

                GameServer.Database.SaveObject(this.Settings);
            }
        }


        /*
         * Called by GamePlayer.SaveIntoDatabase -> SaveIntoSpecs:
         *  1. Save into the Spec
         *  2. If we're swapping specs, use the other spec to save into the DB (so we load that next time)
         *  3. If we're not, use the current spec to save into the DB
         *
         *  This prevents the chicken/egg problem of writing to the db, then into the spec, then switching specs, then writing back into the db with the new spec.
         */
        public void SaveIntoSpecs(string sp, string sra)
        {
            string backupStyles = styleComponent is PlayerStyleComponent playerStyleComponent ? playerStyleComponent.SerializeAutomaticBackupStyles() : string.Empty;

            DBSpec currentSpec = Specs.FirstOrDefault(s => s.SpecId == SpecIdBeforeSwitching);
            if (currentSpec != null)
            {
                currentSpec.SerializedSpecs = sp;
                currentSpec.SerializedRealmAbilities = sra;
                currentSpec.AutomaticBackupStyles = backupStyles;
                currentSpec.Dirty = true;
                GameServer.Database.SaveObject(this.Specs);

                if (currentSpec.Active)
                {
                    DBCharacter.SerializedSpecs = sp;
                    DBCharacter.SerializedRealmAbilities = sra;
                    DBCharacter.AutomaticBackupStyles = backupStyles;
                    return;
                }
                else // we're swapping
                {
                    currentSpec = Specs.FirstOrDefault(s => s.Active);
                    if (currentSpec != null)
                    {
                        DBCharacter.SerializedSpecs = currentSpec.SerializedSpecs;
                        DBCharacter.SerializedRealmAbilities = currentSpec.SerializedRealmAbilities;
                        DBCharacter.AutomaticBackupStyles = currentSpec.AutomaticBackupStyles ?? string.Empty;
                    }

                    return;
                }
            }

            // if anything unexpected happens, just save into the DB
            DBCharacter.SerializedSpecs = sp;
            DBCharacter.SerializedRealmAbilities = sra;
            DBCharacter.AutomaticBackupStyles = backupStyles;
        }

        //yesss lets write some lazy code
        bool receivedEntryMessage = false;

        public Dictionary<int, ExploreZoneProgress> ExploreZones
        {
            get;
            set;

        } = new();

        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                LastTrackPositionChangeTime = GameLoop.GameLoopTime;
                ResetDailyMobTypeTasksIfNeeded();
                RevealMapFogHere(); // logging in or zoning reveals where you stand, before the first step
                // A zone completed some other way (the first-load migration) is paid when you enter it.
                DOL.GS.MapFog.MapFogRewards.TryGrant(this, CurrentZone);

                if (!HomelandProtection.CheckAccess(this, CurrentZone))
                    return true;

                //[BT] client patch gate
                bool inBorderKeepSafeArea = CurrentZone != null && BorderKeeps.IsInBorderKeepSafeArea(CurrentZone.ID, Y);

                if (CurrentZone?.IsRvR == true && !inBorderKeepSafeArea && !RealmSwitchingTimer.HasMinimumBtClientRvrVersion(this))
                {
                    RealmSwitchingTimer.SendBtClientVersionDeniedMessage(this);
                    MoveToBind();
                    return true;
                }

                //[BT] realmtimer stuff
                // Check realm switching timer immediately upon login
                if (ServerProperties.Properties.REALM_SWITCHING_ENABLED &&
                    CurrentZone?.IsRvR == true &&
                    !inBorderKeepSafeArea &&
                    !RealmSwitchingTimer.CanAccessRvR(this))
                {
                    // Player is logging in to an RvR zone but has an active realm switching timer
                    double timeLeft = RealmSwitchingTimer.GetTimeLeftOnTimer(this);
                    string message = string.Format(ServerProperties.Properties.REALM_SWITCH_RVR_DENIED_MESSAGE, Math.Ceiling(timeLeft));

                    Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Out.SendMessage("You have been moved to your bind point due to realm switching restrictions.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    if (ServerProperties.Properties.LOG_REALM_SWITCHING)
                    {
                        log.Info($"Player {Name} ({Client.Account.Name}) attempted to log in to RvR zone with active realm switching timer, moving to bind point");
                    }

                    // Move to bind point
                    MoveToBind();
                    return true;
                }

                // Only call CheckRealmSwitchingTimer if we're not being moved due to timer restrictions
                //RealmSwitchingTimer.CheckAndStartTimerOnLogin(this);


                Scripts.UnlockTeleporter.TryUnlockInitialTeleporter(this);

                HandlePlayerPositionChange();
                if (this.Name.Contains("FooWi") || this.Client.Account.DiscordID == "BlackthornSimulator")
                {
                    this.BTPlayerType = BTPlayerType.LoadTestWizard;
                }

                if (CurrentZone != null && CurrentZone.ID == OldThidranki.ZoneId && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
                {
                    DbBattleground thidrankiBattleground = GetThidrankiBattleground();
                    if (IsOverThidrankiCap(thidrankiBattleground))
                    {
                        string thidCapStr = GetBattlegroundRealmLevelCapString(thidrankiBattleground);
                        Out.SendMessage($"You have exceeded the maximum allowed level ({thidrankiBattleground.MaxLevel}) or realm rank ({thidCapStr}) in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                        log.Info($"Player {Name} (ID: {ObjectId}) logged in to Thidranki over cap (Level={Level}, RR={RealmLevel}). Moving to bind point.");
                        MoveToBind();
                    }
                }

                HashSet<int> doneOrInProgressDbQuestIds = new();
                foreach (AbstractQuest quest in GetFinishedQuests())
                {
                    if (quest is PlayerRewardQuestProgress rewardQuest && rewardQuest.DBDataQuest != null)
                    {
                        doneOrInProgressDbQuestIds.Add(rewardQuest.DBDataQuest.ID);
                    }
                }

                foreach (var quest in this.QuestList.Keys)
                {
                    if (quest is PlayerRewardQuestProgress rquest)
                    {
                        doneOrInProgressDbQuestIds.Add(rquest.ID);
                    }
                }
                foreach (var questId in GetQuests.INTRODUCTION_QUEST_IDs)
                {
                    if (!doneOrInProgressDbQuestIds.Contains(questId))
                    {
                        // GiveQuest(questId);
                    }
                }


                //Probably a weird way but will be cooler ingame? lol - empty
                int startLevel = Level;
                long unixSeconds = new DateTimeOffset(CreationDate).ToUnixTimeSeconds();
                if (Settings != null && !Settings.ReceivedXPCurveFreeLevel && Level < 50 && Level != 35 && Level >= 20 && unixSeconds < 1759063013) //28th sept
                {
                    for (int i = 1; i <= 1000; i++)
                    {
                        long xp = GameServer.ServerRules.GetExperienceForLiving(Level) * 10;
                        GainExperience(eXPSource.Other, xp, false);
                        if (Level != startLevel)
                        {
                            Out.SendMessage($"You have gained a one-time free level of experience due to changes we have made to the Experience Curve, for more information please read the announcement on Discord", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                            Out.SendMessage($"You have gained a one-time free level of experience due to changes we have made to the Experience Curve, for more information please read the announcement on Discord", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                            break;
                        }
                    }
                    Settings.ReceivedXPCurveFreeLevel = true;
                }
                if (Client.Account.PrivLevel >= (uint)ePrivLevel.GM || Client.Account.Name == "geshi")
                {

                    //this.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY, true); //remove this to fix the GM bars getting wiped
                    this.IsAllowedToFly = true;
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
                // Here was a bug that player had 30x of them and couldnt group
                /*if (Level > 35)
                {
                    RealmWideTaskManager.GiveRealmWideTaskToPlayer(this);
                }*/
                var participant = FrontierCashoutService.GetParticipant(this.Name);
                if (participant != null)
                {
                    this.FrontierParticipant = participant;
                    participant.UpdateParticipator(this);
                }

                if (!receivedEntryMessage)
                {
                    receivedEntryMessage = true;

                    if (this is not Commands.FakePlayer)
                    {
                        Out.SendMessage("Welcome to Blackthorn", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                    }

                    int accountVersion = Launcher.GetAccountVersion(Client.Account.Name);

                    int latestLauncher = LauncherVersionTimer.LauncherVersion;
                    if (latestLauncher > 0 && latestLauncher > accountVersion)
                    {
                        string latestVersionStr = Launcher.FormatVersion(latestLauncher);
                        string currentVersionStr = Launcher.FormatVersion(accountVersion);
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestVersionStr}). You are currently using version ({currentVersionStr})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestVersionStr}). You are currently using version ({currentVersionStr})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestVersionStr}). You are currently using version ({currentVersionStr})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    }

                    // Once per login per client opening, so not when you switch characters.
                    if (Client.HasSeenPatchNotes == false)
                    {
                        Client.HasSeenPatchNotes = true;
                        ServerNewsCommandHandler.SendPatchNotesPrompt(this);
                    }

                    // open the mini menu on login
                    if (!HideBtuiMenu)
                        BTMiniMenuCommandHandler.OpenMiniMenu(this);
                    //Out.SendMessage($"Launcher Version: {accountVersion}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }

                var postings = LFGPostingService.Instance.GetAllPostings();

                if (postings == null)
                {
                    postings = new List<LFGPosting>();
                }

                List<string> gatheringPromotions = new List<string>();
                 
                foreach (var posting in postings)
                {
                    if (posting.IsExpired()) continue;
                    if (string.IsNullOrWhiteSpace(posting.DBPosting.PromoteMessage)) continue;
                    if (LfgVisibilityRules.IsRestricted(posting.DBPosting)) continue;
                    if (posting.TimeType == eLFGTimeType.Scheduled && posting.DBPosting.GroupType == (int)eLFGGroupType.RealmGathering)
                    {
                        //gatheringPromotions.Add($"{posting.DBPosting.PromoteMessage} at {posting.DBPosting.StartTime.ToLocalTime():HH:mm} ({(int)(posting.DBPosting.StartTime - DateTime.UtcNow).TotalMinutes} minutes remaining)\n");
                        // Replace the time calculation and formatting logic in the gatheringPromotions.Add line

                        TimeSpan timeRemaining = posting.DBPosting.StartTime - DateTime.UtcNow;
                        string timeRemainingText;

                        if (timeRemaining.TotalDays >= 1)
                        {
                            int days = (int)timeRemaining.TotalDays;
                            int hours = timeRemaining.Hours;
                            timeRemainingText = $"{days} day{(days > 1 ? "s" : "")}, {hours} hour{(hours != 1 ? "s" : "")}";
                        }
                        else if (timeRemaining.TotalHours >= 1)
                        {
                            int hours = (int)timeRemaining.TotalHours;
                            int minutes = timeRemaining.Minutes;
                            timeRemainingText = $"{hours} hour{(hours != 1 ? "s" : "")}, {minutes} minute{(minutes != 1 ? "s" : "")}";
                        }
                        else
                        {
                            int minutes = (int)timeRemaining.TotalMinutes;
                            timeRemainingText = $"{minutes} minute{(minutes != 1 ? "s" : "")}";
                        }

                        gatheringPromotions.Add($"      {posting.DBPosting.PromoteMessage} at {posting.DBPosting.StartTime.ToLocalTime():MMM dd HH:mm} ({timeRemainingText} remaining)\n");
                    }
                }
                if (gatheringPromotions.Count > 0) {

                    Out.SendMessage($"Upcoming Gatherings:", eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
                    foreach (var gathering in gatheringPromotions)
                    {
                        Out.SendMessage(gathering, eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
                    }
                    Out.SendMessage($"Use '/gathering list' to see all scheduled groups and '/gathering apply <code>' to join!", eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
                }
                return true;
            }
            return false;
        }

        public override void GainExperience(GainedExperienceEventArgs arguments, bool notify = true)
        {
            if (!GainXP && arguments.ExpTotal > 0)
                return;

            base.GainExperience(arguments, notify);

            switch (arguments.XPSource)
            {
                case eXPSource.Enhancing:
                    Settings.EnhanceExpThisLevel += arguments.ExpTotal;
                    break;
                case eXPSource.Crafting:
                    Settings.CraftExpThisLevel += arguments.ExpTotal;
                    break;
                case eXPSource.KeepReforge:
                    Settings.KeepReforgeExpThisLevel += arguments.ExpTotal;
                    break;
                case eXPSource.Exploration:
                    Settings.ExplorationExpThisLevel += arguments.ExpTotal;
                    break;
            }
            if (Level < MAX_LEVEL &&
                arguments.Source != null &&
                arguments.Source is GameNPC npc &&
                arguments.XPSource == eXPSource.NPC)
            {
                string firstKillKey = npc.GetFirstKillTrackingKey(this);
                if (!this.HasPlayerKilledMob(firstKillKey))
                {
                    this.AddPlayerKilledMob(firstKillKey);
                    if (firstKillKey != arguments.Source.Name)
                        this.AddPlayerKilledMob(arguments.Source.Name);
                    if (npc.IsNamed && npc.CurrentZone != null)
                    {
                        ExplorationProgressService.TryGrantNamedZoneTome(this, npc);
                    }

                    DOL.GS.Tips.TipTriggers.OnFirstKill(this, npc);

                    // Award First Kill bonus when XP gain is enabled. Players below level 5
                    // receive half of the normal bonus to avoid overwhelming early progression.
                    if (GainXP)
                    {
                        long experienceValue = FirstKillRewards.GetExperienceBonus(
                            player: this,
                            experienceEarned: Math.Max(0, arguments.ExpTotal - arguments.ExpXpChargeBonus),
                            isNamed: npc.IsNamed,
                            victimLevel: npc.Level);

                        FirstKillRewards.Award(this, arguments.Source, experienceValue);
                    }
                }

            }
        } 

        protected override void RecordExperienceForCurrentLevel(eXPSource xpSource, long expTotal, GainedExperienceEventArgs arguments)
        {
            if (expTotal <= 0)
                return;

            DBPlayerSettings settings = Settings;
            if (settings == null)
                return;

            (long experienceWithoutXpCharge, long appliedXpChargeBonus) = XpChargeExperienceSource.Split(
                expTotal,
                arguments?.AppliedXpChargeBonus ?? 0);

            bool isNpcKill = false;
            int effectiveGroupSize = 1;
            string groupSize;
            string groupSignature = null;
            string mobCon = null;
            string exclusionReason = null;
            ushort? zoneId = null;

            if (xpSource == eXPSource.NPC && arguments?.Source is GameNPC npc)
            {
                isNpcKill = true;
                (effectiveGroupSize, groupSignature) = GetEffectiveGroupContextForExperienceTracking(npc);
                groupSize = effectiveGroupSize.ToString();
                mobCon = GetMobConName(CharacterConLevelGrid.GetConColor(GetConLevel(npc)));
                exclusionReason = GetKillPaceExclusionReason(npc);
                if (exclusionReason == null)
                    zoneId = npc.CurrentZone?.ID;
            }
            else
            {
                groupSize = Math.Max(1, (int)(Group?.MemberCount ?? 1)).ToString();
            }

            if (IsActivelyDownleveled)
                settings.DownlevelExperienceThisLevel += expTotal;

            settings.RecordExperienceSource(new ExperienceSourceGain
            {
                SourceName = GetExperienceSourceName(xpSource),
                Experience = expTotal,
                ExperienceWithoutXpCharge = experienceWithoutXpCharge,
                XpChargeExperience = appliedXpChargeBonus,
                GroupSize = groupSize,
                IsNpcKill = isNpcKill,
                MobCon = mobCon,
                EffectiveGroupSize = effectiveGroupSize,
                GroupSignature = groupSignature,
                ZoneId = zoneId,
                KillPaceExclusionReason = exclusionReason,
                RecordedAtUtc = DateTime.UtcNow,
                GroupMemberNames = GetCurrentGroupMemberNamesForExperienceTracking()
            });
            settings.Dirty = true;
        }

        // Scratch lists for the XP tracking helpers below. Each is filled and consumed within one call on one thread.
        [ThreadStatic] private static List<string> _experienceTrackingContributors;
        [ThreadStatic] private static List<string> _experienceTrackingGroupMemberNames;

        private (int Size, string Signature) GetEffectiveGroupContextForExperienceTracking(GameNPC npc)
        {
            Group group = Group;
            if (group == null)
                return (1, ObjectId);

            List<string> contributors = _experienceTrackingContributors ??= new List<string>(8);
            contributors.Clear();

            foreach (KeyValuePair<GameLiving, double> xpGainer in npc.XPGainers)
            {
                if (xpGainer.Key is not GamePlayer player ||
                    player.Group != group ||
                    player.ObjectState != eObjectState.Active ||
                    !player.IsWithinRadius(npc, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                    continue;

                string id = player.ObjectId;
                if (!string.IsNullOrEmpty(id) && !contributors.Contains(id))
                    contributors.Add(id);
            }

            contributors.Sort(StringComparer.Ordinal);
            return (Math.Clamp(contributors.Count, 1, 8), string.Join("|", CollectionsMarshal.AsSpan(contributors)));
        }

        private static string GetKillPaceExclusionReason(GameNPC npc)
        {
            if (npc is GameSummonedPet)
                return "summonedPet";
            if (npc is GameKeepGuard)
                return "keepGuard";
            if (npc.IsNamed)
                return "named";

            return null;
        }

        protected override string GetExperienceSourceDataForTimeXLevel()
        {
            string data = Settings?.ExperienceSourceDataThisLevel;
            return string.IsNullOrWhiteSpace(data) ? "{}" : data;
        }

        protected override long GetDownlevelExperienceForTimeXLevel()
        {
            return Settings?.DownlevelExperienceThisLevel ?? 0;
        }

        private static string GetExperienceSourceName(eXPSource xpSource)
        {
            return xpSource switch
            {
                eXPSource.NPC => "npc",
                eXPSource.Player => "player",
                eXPSource.Quest => "quest",
                eXPSource.Mission => "mission",
                eXPSource.Task => "task",
                eXPSource.Praying => "praying",
                eXPSource.GM => "gm",
                eXPSource.Crafting => "crafting",
                eXPSource.Enhancing => "enhancing",
                eXPSource.Exploration => "exploration",
                eXPSource.XPItem => "xpItem",
                eXPSource.Keep => "keep",
                eXPSource.FirstKill => "firstKill",
                eXPSource.BtTask => "bttask",
                eXPSource.KeepReforge => "keepReforge",
                _ => "other"
            };
        }

        private static string GetMobConName(ConColor conColor)
        {
            return conColor switch
            {
                ConColor.Grey => "greys",
                ConColor.Green => "greens",
                ConColor.Blue => "blues",
                ConColor.Yellow => "yellows",
                ConColor.Orange => "oranges",
                ConColor.Red => "reds",
                ConColor.Purple => "purples",
                _ => "unknown"
            };
        }

        private List<string> GetCurrentGroupMemberNamesForExperienceTracking()
        {
            List<string> names = _experienceTrackingGroupMemberNames ??= new List<string>(8);
            names.Clear();

            Group group = Group;
            if (group == null || group.MemberCount <= 1)
                return names;

            foreach (GamePlayer player in group.GetPlayersInTheGroup())
            {
                if (player == null || ReferenceEquals(player, this))
                    continue;

                string name = player.Name;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                name = name.Trim();
                bool duplicate = false;
                for (int i = 0; i < names.Count; i++)
                {
                    if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate)
                    names.Add(name);
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        public override void OnRevive(DOLEvent e, object sender, EventArgs args)
        {
            base.OnRevive(e, sender, args);

            // A release brings the potion buffs back; any other revive is a resurrection and drops them.
            List<NeverWasteADropPolicy.SavedPotionBuff> potionBuffs = _potionBuffsHeldThroughDeath;
            _potionBuffsHeldThroughDeath = null;

            if (_releasingWithPotionBuffs)
            {
                _releasingWithPotionBuffs = false;
                NeverWasteADropPolicy.Restore(this, potionBuffs);
            }

            if (CurrentZone != null && CurrentZone.ID == OldThidranki.ZoneId && Client.Account.PrivLevel <= (uint)ePrivLevel.Player
                && this is not Bots.BotPlayer { ReleasingToThidrankiKeep: true })
            {
                DbBattleground thidrankiBattleground = GetThidrankiBattleground();
                if (IsOverThidrankiCap(thidrankiBattleground))
                {
                    string thidCapStr = GetBattlegroundRealmLevelCapString(thidrankiBattleground);
                    Out.SendMessage($"You have exceeded the maximum allowed level ({thidrankiBattleground.MaxLevel}) or realm rank ({thidCapStr}) in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    log.Info($"Player {Name} (ID: {ObjectId}) revived in Thidranki over cap (Level={Level}, RR={RealmLevel}). Moving to bind point.");
                    MoveToBind();
                    return;
                }
            }

            if (Bolstered)
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                PlayerObjectCache.Clear();
            }
        }
        public override void OnLevelUp(int previouslevel)
        {
            // Before base.OnLevelUp refreshes the skill list: keep the bolstered skills (and the quickbars
            // pointing at them) until the new points are trained.
            bool held = BolsterSkills.HoldProjectionOnLevelUp(this, previouslevel) > 0;

            base.OnLevelUp(previouslevel);

            if (held)
                Out.SendMessage("Your bolstered specializations keep their strength until you train your new points. Train them before your next level to keep your skills.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            OnDoAction(EPlayerAction.LevelUp, new LevelUpEventArgs(Name, Level, Realm));
            if (this is not Commands.FakePlayer)
                PvPKillLogService.QueueLevelUpEvent(this);
            
            DbBattleground thidrankiBattleground = GetThidrankiBattleground();
            if (CurrentZone != null && CurrentZone.ID == OldThidranki.ZoneId && Client.Account.PrivLevel <= (uint)ePrivLevel.Player && IsOverThidrankiCap(thidrankiBattleground))
            {
                if (_thidrankiRemovalTimer == null)
                {
                    string thidCapStr = GetBattlegroundRealmLevelCapString(thidrankiBattleground);
                    Out.SendMessage($"You have exceeded the maximum allowed level ({thidrankiBattleground.MaxLevel}) or realm rank ({thidCapStr}) in Thidranki. You will be removed in 30 minutes.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    log.Info($"Player {Name} (ID: {ObjectId}) reached level {Level} in Thidranki. Starting removal countdown.");
                    _thidrankiRemovalTimer = new ThidrankiRemovalTimer(this);
                }
            }

            if (Bolstered)
            {
                RefreshBolsterEffect();
                PlayerObjectCache.Clear();
            }

            if (Group?.LevelSyncEnabled == true)
                Group.LevelSync.Recompute();

            DBPlayerSettings settings = this.Settings;
            if (settings != null)
            {
                settings.EnhanceExpThisLevel = 0;
                settings.CraftExpThisLevel = 0;
                settings.KeepReforgeExpThisLevel = 0;
                settings.ExplorationExpThisLevel = 0;
                settings.ExperienceSourceDataThisLevel = "{}";
                settings.DownlevelExperienceThisLevel = 0;
                settings.ExplorationItemsUsedThisLevel = 0;
                settings.Dirty = true;
            }
            else
            {
                //Out.SendMessage($"Something went wrong regarding leveling up", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }

            castingComponent?.UpdateSequences();

            // Some client models disappear when they receive a quest visual effect
            // with the None indicator. There is no effect to refresh in that case.
            RefreshQuestIndicators(includeNone: false);

        }

        /// <summary>
        /// Override RealmLevel property to detect realm rank increases
        /// </summary>
        public override int RealmLevel
        {
            get => base.RealmLevel;
            set
            {
                int oldRealmLevel = base.RealmLevel;
                base.RealmLevel = value;

                // Check if realm level actually increased
                if (value > oldRealmLevel)
                {
                    OnRealmRankUp(oldRealmLevel);
                }
            }
        }
        /// <summary>
        /// Called when player's realm rank increases
        /// </summary>
        /// <param name="previousRealmLevel">The previous realm level</param>
        public virtual void OnRealmRankUp(int previousRealmLevel)
        {
            OnDoAction(EPlayerAction.RealmRankUp, new RealmRankUpEventArgs(Name, RealmLevel, previousRealmLevel, RealmPoints, Realm));

            // Check if player is in Thidranki and has exceeded MaxRealmLevel
            if (CurrentZone != null && CurrentZone.ID == OldThidranki.ZoneId)
            {
                CheckBattlegroundRealmLevelCap();
            }
        }

        /// <summary>
        /// Checks if the player has exceeded the MaxRealmLevel cap for the current battleground
        /// </summary>
        private void CheckBattlegroundRealmLevelCap()
        {
            if (CurrentRegion == null) return;
            if (Client.Account.PrivLevel > (uint)ePrivLevel.Player) return;

            DbBattleground thidrankiBattleground = GetThidrankiBattleground();
            if (thidrankiBattleground == null || RealmLevel <= thidrankiBattleground.MaxRealmLevel)
                return;

            string capRankStr = GetBattlegroundRealmLevelCapString(thidrankiBattleground);

            if (RealmLevel > thidrankiBattleground.MaxRealmLevel)
            {
                // Check if a timer is already running
                if (_thidrankiRemovalTimer != null)
                {
                    // Timer already exists, inform player about existing countdown
                    Out.SendMessage($"You have exceeded the maximum realm rank ({capRankStr}) allowed in this battleground!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    return;
                }

                string message = $"You have exceeded the maximum realm rank ({capRankStr}) allowed in this battleground! You will be removed in 30 minutes.";
                Out.SendMessage(message, eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                // Start the removal timer - first warning at 10 minutes (20 min remaining)
                _thidrankiRemovalTimer = new ThidrankiRemovalTimer(this);
            }
        }

        private ThidrankiRemovalTimer _thidrankiRemovalTimer;
        
        public class ThidrankiRemovalTimer : ECSGameTimerWrapperBase
        {
            // Warnings at: 20min, 10min, 5min, 1min, 30s, 15s, 5s, 4s, 3s, 2s, 1s remaining
            private static readonly int[] REMAINING_TIMES = { 20*60, 10*60, 5*60, 60, 30, 15, 5, 4, 3, 2, 1 };
            private BTPlayer _owner;
            private int _warningIndex = 0;
            
            public ThidrankiRemovalTimer(BTPlayer owner) : base(owner)
            {
                _owner = owner;
                // Start with first interval - 10 minutes until first warning (20 min remaining)
                Start(10 * 60 * 1000);
            }
            
            protected override int OnTick(ECSGameTimer timer)
            {
                // Check if player left Thidranki
                if (_owner.CurrentZone == null || _owner.CurrentZone.ID != OldThidranki.ZoneId)
                {
                    Stop();
                    return 0;
                }
                
                // If we've shown all warnings, remove the player
                if (_warningIndex >= REMAINING_TIMES.Length)
                {
                    _owner.Out.SendMessage("Your journey in Thidranki has come to an end, and new adventures await you in the frontiers. Moving to bind point.", eChatType.CT_Damaged, eChatLoc.CL_SystemWindow);
                    log.Info($"Player {_owner.Name} removed from Thidranki after 30-minute countdown.");
                    _owner.MoveToBind();
                    return 0;
                }
                
                // Show warning message
                int remainingSeconds = REMAINING_TIMES[_warningIndex];
                string message = remainingSeconds >= 60 
                    ? $"You will be removed from Thidranki in {remainingSeconds / 60} minute{(remainingSeconds / 60 > 1 ? "s" : "")}!"
                    : $"You will be removed from Thidranki in {remainingSeconds} second{(remainingSeconds > 1 ? "s" : "")}!";
                
                // Use Important for longer warnings, Damaged for urgent ones (under 30s)
                eChatType chatType = remainingSeconds > 30 ? eChatType.CT_SpellResisted : eChatType.CT_Damaged;
                _owner.Out.SendMessage(message, chatType, eChatLoc.CL_SystemWindow);
                
                // Calculate next interval
                _warningIndex++;
                if (_warningIndex < REMAINING_TIMES.Length)
                {
                    int currentTime = REMAINING_TIMES[_warningIndex - 1];
                    int nextTime = REMAINING_TIMES[_warningIndex];
                    return (currentTime - nextTime) * 1000;
                }
                else
                {
                    // Last warning was at 1 second, remove after 1 more second
                    return 1000;
                }
            }
        }

        /// <summary>
        /// Potion buffs noted before the death wipe for <see cref="EStandingBonus.NeverWasteADrop"/>,
        /// held until the player releases or is resurrected. Null for every death that keeps nothing.
        /// </summary>
        private List<NeverWasteADropPolicy.SavedPotionBuff> _potionBuffsHeldThroughDeath;

        /// <summary>True from the start of a release until the revive it raises has been handled.</summary>
        private bool _releasingWithPotionBuffs;

        public override void ProcessDeath(GameObject killer, PerformanceMeasurer performanceMeasurer)
        {
            // Sputin's Legacy: remember whether the buff was up before death processing cancels all effects
            bool sputinsLegacyActive = effectListComponent.ContainsEffectForEffectType(eEffect.SputinsLegacy);

            // Never Waste a Drop: the same wipe takes the potion buffs, and whether the death is an
            // RvR one is only known once base processing has classified it.
            _potionBuffsHeldThroughDeath = null;
            _releasingWithPotionBuffs = false;
            List<NeverWasteADropPolicy.SavedPotionBuff> potionBuffs = NeverWasteADropPolicy.Snapshot(this);

            base.ProcessDeath(killer, performanceMeasurer);

            if (potionBuffs != null && NeverWasteADropPolicy.IsCoveredDeath(this))
                _potionBuffsHeldThroughDeath = potionBuffs;

            // Create the 10-minute resurrection effect after the death wipe, so it survives on the corpse
            if (sputinsLegacyActive)
                ECSGameEffectFactory.Create(new(this, 600000, 1), static (in ECSGameEffectInitParams i) => new SputinsLegacyRezzEffect(i));

            OnDoAction(EPlayerAction.PlayerDeath, new PlayerDeathEventArgs(this, killer));
        }
        
        public override bool Quit(bool forced)
        {
            if (forced)
            {
                // Stop the removal timer only once the logout is actually completing. A
                // canceled logout must leave the over-cap countdown active.
                _thidrankiRemovalTimer?.Stop();
                _thidrankiRemovalTimer = null;

                if (CurrentZone != null && CurrentZone.ID == OldThidranki.ZoneId && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
                {
                    DbBattleground thidrankiBattleground = GetThidrankiBattleground();
                    if (IsOverThidrankiCap(thidrankiBattleground))
                    {
                        log.Info($"Player {Name} (ID: {ObjectId}) quit in Thidranki over cap (Level={Level}, RR={RealmLevel}). Setting position to bind point.");
                        DBCharacter.Xpos = BindXpos;
                        DBCharacter.Ypos = BindYpos;
                        DBCharacter.Zpos = BindZpos;
                        DBCharacter.Region = BindRegion;
                        DBCharacter.Direction = BindHeading;
                    }
                }
            }

            return base.Quit(forced);
        }
        
        public override void Release(eReleaseType releaseCommand, bool forced)
        {
            // Death + release clears group size memory immediately.
            ResetGroupSizeCache();

            // The revive raised by the release, now or after the region loads, restores the buffs.
            // Armed before the base call because a same region release raises that revive inside it.
            _releasingWithPotionBuffs = _potionBuffsHeldThroughDeath != null;

            bool inJail = CurrentRegionID == 497 && Client.Account.PrivLevel == (uint)ePrivLevel.Player;
            int jailX = X;
            int jailY = Y;
            int jailZ = Z;
            ushort jailHeading = Heading;

            base.Release(releaseCommand, forced);

            // A release can refuse or merely toggle auto release and leave the player dead. A
            // resurrection after that must still drop the buffs, so disarm on every such return.
            // Health rather than IsAlive tells the two apart: a release into another region leaves
            // the player out of the world until the client loads it, which IsAlive reads as dead.
            if (Health <= 0)
                _releasingWithPotionBuffs = false;

            if (inJail)
                MoveTo(497, jailX, jailY, jailZ, jailHeading);

            if (CurrentZone != null && CurrentZone.ID == OldThidranki.ZoneId && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
            {
                DbBattleground thidrankiBattleground = GetThidrankiBattleground();
                if (IsOverThidrankiCap(thidrankiBattleground))
                {
                    string thidCapStr = GetBattlegroundRealmLevelCapString(thidrankiBattleground);
                    Out.SendMessage($"You have exceeded the maximum allowed level ({thidrankiBattleground.MaxLevel}) or realm rank ({thidCapStr}) in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    log.Info($"Player {Name} (ID: {ObjectId}) released in Thidranki over cap (Level={Level}, RR={RealmLevel}). Moving to bind point.");
                    MoveToBind();
                }
            }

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
        public MacroSpecialization MacroSpecialization = new("Sequence", "Sequence", 1);
        public RealmStandingSpecialization RealmStandingSpecialization = new();

        /// <summary>The scout post capture this Bannerlord may still read a report from afar for, if any.</summary>
        public BannerlordPolicy.ScoutClaim BannerlordScoutClaim;

        public bool IsRecording { get; private set; }
        private readonly List<string> _recordedSteps = new();
        private ushort _recordingFirstIcon;

        private const int MaxMacroSteps = 13;
        private const int MaxMacros = 15;
 
        // Rows read in the base load batch, off the game loop, instead of one by one on it.
        private LoginRow<DBPlayerSettings> _loginSettings;
        private LoginRow<List<DBSpec>> _loginSpecs;
        private LoginRow<List<DBPlayerEntityInfluence>> _loginEntityInfluences;
        private LoginRow<List<DBCharacterXSequenceBinding>> _loginSequenceBindings;
        private LoginRow<List<DBMacro>> _loginMacros;
        private LoginRow<HashSet<string>> _loginExplored;
        private LoginRow<List<DBCharacterMapRegions>> _loginMapFog;

        /// <summary>BT Map fog of war (static map regions entered). Null for fake players and bots, which never reveal anything.</summary>
        public DOL.GS.MapFog.PlayerMapFog MapFogState { get; private set; }

        public override void OnPlayerMove()
        {
            base.OnPlayerMove();
            RevealMapFogHere();
        }

        private void RevealMapFogHere()
        {
            DOL.GS.MapFog.PlayerMapFog fog = MapFogState;
            if (fog != null && fog.OnMove(CurrentZone, X, Y) != 0)
            {
                // Rare (a few dozen times per zone, ever): an open BT Map refetches and shows the region.
                WebSocket?.SendRefetchExplorationPolygons(CurrentZone.ID);
                DOL.GS.MapFog.MapFogRewards.TryGrant(this, CurrentZone);
            }
        }

        private void LoadMapFog()
        {
            var fog = new DOL.GS.MapFog.PlayerMapFog(ObjectId);
            // Null means the read failed (the prefetch, then this retry): saves OR into the stored rows, so
            // nothing the database holds is lost, and the migration below only adds regions.
            List<DBCharacterMapRegions> rows = TakeLoginRow(ref _loginMapFog)?.Value
                ?? DOL.GS.MapFog.MapFogStorage.LoadRows(ObjectId);
            fog.Load(rows);

            // First load with region fog: everywhere the character discovered an exploration area stays revealed.
            if (rows == null || rows.Count == 0)
            {
                DOL.GS.MapFog.MapFogMigration.RevealDiscoveredAreas(fog, ExploreList);
            }

            MapFogState = fog;
        }

        protected override void AddLoadPrefetchTasks(List<Task> tasks)
        {
            base.AddLoadPrefetchTasks(tasks);
            string characterId = DBCharacter.ObjectId;
            string internalId = InternalID;
            bool loadExploration = this is FakePlayer == false;

            tasks.Add(RunLoginPrefetch(() =>
            {
                _loginSettings = ReadLoginRow(() => GameServer.Database.FindObjectByKey<DBPlayerSettings>(characterId));
                _loginSpecs = ReadLoginRow(() => GameServer.Database.SelectObjects<DBSpec>(DB.Column("DOLCharacters_ID").IsEqualTo(characterId)).ToList());
                _loginSequenceBindings = ReadLoginRow(() => DOLDB<DBCharacterXSequenceBinding>.SelectObjects(DB.Column("DOLCharactersObjectId").IsEqualTo(characterId)));
                _loginMacros = ReadLoginRow(() => GameServer.Database.SelectObjects<DBMacro>(DB.Column("PlayerID").IsEqualTo(characterId)).ToList());
                _loginEntityInfluences = ReadLoginRow(() => GameServer.Database.SelectObjects<DBPlayerEntityInfluence>(DB.Column("PlayerID").IsEqualTo(internalId)).ToList());

                if (loadExploration)
                {
                    _loginExplored = ReadLoginRow(() =>
                    {
                        HashSet<string> explored = new(StringComparer.Ordinal);
                        ExplorationStorageService.LoadForPlayer(this, explored);
                        return explored;
                    });
                    _loginMapFog = ReadLoginRow(() => DOL.GS.MapFog.MapFogStorage.LoadRows(characterId));
                }
            }));
        }

        protected override void ApplyLoadPrefetch()
        {
            base.ApplyLoadPrefetch();

            // Only fill what the lazy getters have not loaded yet; anything missing is read by them as before.
            if (m_settings == null && TakeLoginRow(ref _loginSettings) is { Value: DBPlayerSettings settings })
                m_settings = settings;

            // No specs means the getter has to create the initial ones, so leave that to it.
            if (_specs == null && TakeLoginRow(ref _loginSpecs) is { Value.Count: > 0 } specs)
                _specs = specs.Value;

            if (m_entityInfluences == null && TakeLoginRow(ref _loginEntityInfluences) is { Value: List<DBPlayerEntityInfluence> influences })
                m_entityInfluences = influences;

            _loginSettings = null;
            _loginSpecs = null;
            _loginEntityInfluences = null;
        }

        /// <summary>The cast sequence bindings read by the load, once. Null when they were not read.</summary>
        internal List<DBCharacterXSequenceBinding> TakeLoginSequenceBindings()
        {
            return TakeLoginRow(ref _loginSequenceBindings)?.Value;
        }

        private static LoginRow<T> TakeLoginRow<T>(ref LoginRow<T> prefetch)
        {
            LoginRow<T> row = prefetch;
            prefetch = null;
            return row;
        }

        public override async Task LoadFromDatabaseAsync(DataObject obj, bool refreshCharacterRelations = false)
        {
            await base.LoadFromDatabaseAsync(obj, refreshCharacterRelations);
            _loginSequenceBindings = null; // Taken by the base load; never let a later reload see this copy.

            RealmStandingService.LoadForPlayer(this);

            // Titles were built by the base call above, before standing was known, so a title the
            // account has since lost the rank for is still worn at this point.
            RealmStandingTitles.Sync(this);

            SpecSwapService.LoadForPlayer(this);

            OnQuestsChanged();
            Macros = TakeLoginRow(ref _loginMacros)?.Value ?? GameServer.Database.SelectObjects<DBMacro>(DB.Column("PlayerID").IsEqualTo(ObjectId)).ToList();
            LoadMacroData();

            // Fake players get an empty list so code reading it never meets null.
            ExploreList = new HashSet<string>(StringComparer.Ordinal);
            if (this is FakePlayer == false)
            {
                HashSet<string> explored = TakeLoginRow(ref _loginExplored)?.Value;

                if (explored == null)
                {
                    explored = new HashSet<string>(StringComparer.Ordinal);
                    ExplorationStorageService.LoadForPlayer(this, explored);
                }

                ExploreList = explored;
                LoadMapFog();

                Dictionary<ushort, ExploreZoneProgress> areaProgressByZone =
                    ExplorationAreaControllerNPC.BuildAreaProgressByZone(ExploreList);

                List<Zone> dungeonZones = [];
                foreach (Zone dungeonZone in WorldMgr.Zones.Values)
                {
                    if (dungeonZone == null || !dungeonZone.IsDungeon)
                    {
                        continue;
                    }

                    dungeonZones.Add(dungeonZone);
                    areaProgressByZone.TryAdd(dungeonZone.ID, new ExploreZoneProgress());
                }

                Dictionary<ushort, (int current, int max)> namedProgressByZone =
                    ExplorationProgressService.GetNamedProgressForZones(this, areaProgressByZone.Keys);

                foreach (KeyValuePair<ushort, ExploreZoneProgress> entry in areaProgressByZone)
                {
                    namedProgressByZone.TryGetValue(entry.Key, out var namedProgress);
                    entry.Value.current += namedProgress.current;
                    entry.Value.max += namedProgress.max;
                    this.ExploreZones[entry.Key] = entry.Value;
                }

                foreach (Zone dungeonZone in dungeonZones)
                {
                    namedProgressByZone.TryGetValue(dungeonZone.ID, out var namedProgress);
                    this.ExploreZones[dungeonZone.ID] = new ExploreZoneProgress()
                    {
                        current = (ExplorationProgressService.HasZoneTome(player: this, zoneId: dungeonZone.ID) ? 1 : 0) + namedProgress.current,
                        max = 1 + namedProgress.max
                    };
                }
                
                LoadParticipantData();
            }
        }

        /// <summary>
        /// Loads participation data (frontier and Thidranki) from the database
        /// </summary>
        private void LoadParticipantData()
        {
            if (Settings == null) return;

            try
            {
                if (FrontierParticipant != null)
                    LoadFrontierData();
                
                if (ThidParticipant != null)
                    LoadThidrankiData();
                
            }
            catch (Exception ex)
            {
                log.Error($"Error loading participation data for {Name}: {ex.Message}");
                // Reset values on error
                if (FrontierParticipant != null)
                {
                    FrontierParticipant.ResetBountyPool();
                    FrontierParticipant.SetTotalEffort(0);
                }
                else
                {
                    FrontierParticipant = new FrontierParticipant(this);
                }
                
                if (ThidParticipant != null)
                {
                    ThidParticipant.TotalEffort = 0;
                    ThidParticipant.PlayerKills = 0;
                    ThidParticipant.LordKills = 0;
                    ThidParticipant.GuardKills = 0;
                    ThidParticipant.MobKills = 0;
                }
                else
                {
                    ThidParticipant = new ThidParticipant(this);
                }
            }
        }

        private void LoadFrontierData()
        {
            // Validate that saved data is recent to prevent offline manipulation
            var timeSinceLastUpdate = DateTime.UtcNow - Settings.LastBountyUpdate;
            const int maxOfflineHours = 24; // Allow up to 24 hours offline

            if (Settings.LastBountyUpdate != DateTime.MinValue && timeSinceLastUpdate.TotalHours > maxOfflineHours)
            {
                // Data is too old, reset to prevent manipulation
                log.Warn($"Player {Name} had frontier data older than {maxOfflineHours} hours, resetting values");
                Settings.PersonalBountyPool = 0;
                Settings.StealableBountyPool = 0;
                Settings.TotalEffort = 0;
                Settings.LastBountyUpdate = DateTime.UtcNow;
                Settings.Dirty = true;
                return;
            }


            FrontierParticipant.SetBountyPools(Settings.PersonalBountyPool, Settings.StealableBountyPool);
            FrontierParticipant.SetTotalEffort(Settings.TotalEffort);

            log.Debug($"Loaded frontier data for {Name}: BP={Settings.PersonalBountyPool}, SBP={Settings.StealableBountyPool}, Effort={Settings.TotalEffort}");
        }

        private void LoadThidrankiData()
        {
            // Validate that saved data is recent to prevent offline manipulation
            var timeSinceLastUpdate = DateTime.UtcNow - Settings.LastThidUpdate;
            const int maxOfflineHours = 24; // Allow up to 24 hours offline

            if (Settings.LastThidUpdate != DateTime.MinValue && timeSinceLastUpdate.TotalHours > maxOfflineHours)
            {
                // Data is too old, reset to prevent manipulation
                log.Warn($"Player {Name} had Thidranki data older than {maxOfflineHours} hours, resetting values");
                Settings.ThidTotalEffort = 0;
                Settings.ThidPlayerKills = 0;
                Settings.ThidLordKills = 0;
                Settings.ThidGuardKills = 0;
                Settings.ThidMobKills = 0;
                Settings.LastThidUpdate = DateTime.UtcNow;
                Settings.Dirty = true;
                return;
            }
            
            ThidParticipant.TotalEffort = Settings.ThidTotalEffort;
            ThidParticipant.PlayerKills = Settings.ThidPlayerKills;
            ThidParticipant.LordKills = Settings.ThidLordKills;
            ThidParticipant.GuardKills = Settings.ThidGuardKills;
            ThidParticipant.MobKills = Settings.ThidMobKills;

            log.Debug($"Loaded Thidranki data for {Name}: Effort={Settings.ThidTotalEffort}, PKs={Settings.ThidPlayerKills}, LKs={Settings.ThidLordKills}, GKs={Settings.ThidGuardKills}, MKs={Settings.ThidMobKills}");
        }

        public void LoadMacroData()
        {
            SpellMacros = new List<Spell>();
            Macros.Sort((left, right) => left.CreationDate.CompareTo(right.CreationDate));
            foreach (var macro in Macros)
            {
                int tooltipId = MacroSpell.ValidTooltipIds[SpellMacros.Count];
                MacroSpell spell = new MacroSpell(macro.Name, 100000 + SpellMacros.Count, (ushort)macro.Icon, 1 + SpellMacros.Count, tooltipId, eSpellType.Macro);
                spell.Macro = macro;
                SpellMacros.Add(spell);
            }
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

        public void CancelRecording()
        {
            if (!IsRecording)
            {
                Out.SendMessage("[Sequence] You are currently not recording.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            IsRecording = false;
            _recordedSteps.Clear();
            _recordingFirstIcon = 0;
            Out.SendMessage("[Sequence] Recording cancelled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void StartRecording()
        {
            if (Macros.Count >= MaxMacros)
            {
                Out.SendMessage($"[Sequence] You have reached the maximum of {MaxMacros} sequences. Delete one before recording a new one.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            _recordedSteps.Clear();
            _recordingFirstIcon = 0;
            IsRecording = true;
            Out.SendMessage($"[Sequence] Recording started. Type any command, cast a spell, use a style, ability or item charge to record it. Type /sequence save <name> when done.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void RecordSpell(Spell spell, SpellLine line)
        {
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            if (_recordingFirstIcon == 0)
                _recordingFirstIcon = spell.Icon;
            _recordedSteps.Add($"spell|{line.KeyName}|{spell.ID}");
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. {spell.Name} recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void RecordStyle(Style style)
        {
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            _recordedSteps.Add($"style|{style.ID}");
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. {style.Name} recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void RecordAbility(Ability ability)
        {
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            _recordedSteps.Add($"ability|{ability.KeyName}");
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. {ability.Name} recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void RecordSpec(string keyName, string displayName)
        {
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            _recordedSteps.Add($"spec|{keyName}");
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. {displayName} recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void RecordItemCharge(DbInventoryItem item, int type)
        {
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            _recordedSteps.Add($"itemcharge|{item.Id_nb}|{type}");
            int chargeSpellId = type == 2 ? item.SpellID1 : item.SpellID;
            Spell chargeSpell = chargeSpellId > 0 ? SkillBase.GetSpellByID(chargeSpellId) : null;
            string chargeName = chargeSpell?.Name ?? item.Name;
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. Use {chargeName} (Charge) recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void RecordWeaponSlotUse(string slotKey, string displayName)
        {
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            _recordedSteps.Add($"useitem|{slotKey}");
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. Use {displayName} recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void RecordPetCommand(string subCommand)
        {
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            string display = subCommand switch
            {
                "attack"     => "Pet: Attack",
                "follow"     => "Pet: Follow",
                "stay"       => "Pet: Stay",
                "comehere"   => "Pet: Come Here",
                "gotarget"   => "Pet: Go to Target",
                "passive"    => "Pet: Passive",
                "aggressive" => "Pet: Aggressive",
                "defensive"  => "Pet: Defensive",
                "release"    => "Pet: Release",
                _            => $"Pet: {subCommand}"
            };
            _recordedSteps.Add($"pet|{subCommand}");
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. {display} recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public void RecordCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) { Out.SendMessage("[Sequence] Cannot record an empty command.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            if (_recordedSteps.Count >= MaxMacroSteps) { Out.SendMessage($"[Sequence] Maximum {MaxMacroSteps} steps reached.", eChatType.CT_System, eChatLoc.CL_SystemWindow); return; }
            if (cmd[0] != '/')
                cmd = "/" + cmd;
            _recordedSteps.Add($"cmd|{cmd}");
            Out.SendMessage($"[Sequence] {_recordedSteps.Count}. Command '{cmd}' recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public bool SaveRecording(string name, out string error)
        {
            if (!IsRecording) { error = "You are not recording. Use /sequence record to start."; return false; }
            if (_recordedSteps.Count <= 0) { error = "You need at least 1 action before saving."; return false; }
            if (string.IsNullOrWhiteSpace(name)) { error = "Please provide a name: /sequence save <name>"; return false; }

            if (Macros.Exists(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"A sequence named '{name}' already exists. Delete it first with /sequence delete {name}";
                return false;
            }

            int stepCount = _recordedSteps.Count;
            string command = string.Join('\n', _recordedSteps);
            IsRecording = false;
            _recordedSteps.Clear();
            _recordingFirstIcon = 0;

            var macro = new DBMacro()
            {
                PlayerID = ObjectId,
                Name = name,
                Command = command,
                Icon = _recordingFirstIcon > 0 ? _recordingFirstIcon : 14347,
                IconType = 0,
                CreationDate = DateTime.UtcNow
            };
            GameServer.Database.AddObject(macro);
            Macros.Add(macro);
            LoadMacroData();
            Out.SendUpdatePlayerSkills(true);
            Out.SendMessage($"[Sequence] '{name}' saved with {stepCount} step(s).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            error = null;
            return true;
        }

        public void DeleteMacro(string name)
        {
            var macro = Macros.Find(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
            if (macro == null)
            {
                Out.SendMessage($"[Sequence] No sequence named '{name}' found.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            Macros.Remove(macro);
            GameServer.Database.DeleteObject(macro);
            LoadMacroData();
            Out.SendUpdatePlayerSkills(true);
            Out.SendMessage($"[Sequence] '{name}' deleted.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public override IList<Specialization> GetSpecList()
        {
            var basebase = base.GetSpecList();
            if (MacroSpecialization != null)
                basebase.Add(MacroSpecialization);
            if (RealmStandingSpecialization != null)
                basebase.Add(RealmStandingSpecialization);
            return basebase;
        }
        public virtual void OnChangeRegion(ushort newRegionId)
        {
            if (newRegionId == OldThidranki.RegionId)
            {
                StopAllEffects(false);
            }
            else
            {
                // Porting out of Thidranki removes ordinary effects. Let the
                // zone-restricted bolster effect decide whether it remains active
                // in the destination zone; ending it here happens before the
                // destination zone is assigned and can corrupt quickbars.
                if (CurrentRegionID == OldThidranki.RegionId && newRegionId != OldThidranki.RegionId)
                {
                    StopAllEffects(false);
                }
            }

            Region newRegion = WorldMgr.GetRegion(newRegionId);
            Zone newZone = newRegion?.GetZone(X, Y);
            StartRealmSwitchingTimerIfNeeded(newRegion, newZone, newRegionId);

            // Realm Switching Check
            CheckRealmSwitchingTimer();
        }

        private void StartRealmSwitchingTimerIfNeeded(Region region, Zone zone, ushort regionId)
        {
            if (!ServerProperties.Properties.REALM_SWITCHING_ENABLED || Client?.Account == null)
                return;

            if (RealmSwitchingTimer.IsStaffExemptFromRealmTimer(this))
                return;

            if (region?.IsRvR != true && zone?.IsRvR != true && zone?.IsOF != true)
                return;

            if (zone != null && BorderKeeps.IsInBorderKeepSafeArea(zone.ID, Y))
                return;

            switch (RealmSwitchingTimer.GetStampAction(this))
            {
                case ERealmTimerStamp.Start:
                    if (!RealmSwitchingTimer.StartTimer(this))
                        return;

                    break;
                case ERealmTimerStamp.Refresh:
                    if (!RealmSwitchingTimer.RefreshTimer(this))
                        return;

                    Volatile.Write(ref _realmSwitchingTimerUnsaved, true);
                    break;
                default:
                    return;
            }

            if (ServerProperties.Properties.LOG_REALM_SWITCHING)
            {
                string zoneDescription = zone?.Description ?? $"region {regionId}";
                log.Info($"Player {Name} ({Client.Account.Name}) is in RvR zone {zoneDescription} in {Realm}, setting realm switching timer");
            }
        }

        private long _nextRealmSwitchingTimerRefresh;
        private bool _realmSwitchingTimerUnsaved;

        /// <summary>
        /// Called on every position update in RvR. Re-checks the timer once per
        /// <see cref="RealmSwitchingTimer.RefreshInterval"/> so a player who stays in RvR keeps it current.
        /// </summary>
        public void RefreshRealmSwitchingTimer()
        {
            long now = GameLoop.GameLoopTime;
            if (now < _nextRealmSwitchingTimerRefresh)
                return;

            _nextRealmSwitchingTimerRefresh = now + (long)RealmSwitchingTimer.RefreshInterval.TotalMilliseconds;
            CheckRealmSwitchingTimer();
        }

        /// <summary>
        /// Check if player can access RvR zones after realm switching
        /// </summary>
        public void CheckRealmSwitchingTimer()
        {
            if (!ServerProperties.Properties.REALM_SWITCHING_ENABLED)
                return;

            if (CurrentZone == null)
                return;

            // Only check when entering RvR zones - position update handler already handles this
            // This method is primarily for setting timers when entering RvR zones
            if ((CurrentZone.IsRvR || CurrentZone.IsOF) && Client?.Account != null)
            {
                StartRealmSwitchingTimerIfNeeded(CurrentRegion, CurrentZone, CurrentRegionID);

                // Log entry to RvR zone for debugging
                if (ServerProperties.Properties.LOG_REALM_SWITCHING)
                {
                    double timeLeft = RealmSwitchingTimer.GetTimeLeftOnTimer(this);
                    if (timeLeft > 0)
                    {
                        log.Debug($"Player {Name} in RvR zone {CurrentZone.Description}, time left on realm switching timer: {timeLeft:F1} minutes");
                    }
                }
            }
        }

        public void StopAllEffects(bool alsoCancelBolster)
        {
            foreach (var effect in this.effectListComponent.GetEffects())
            {
                if (effect is Blackthorn_BGBolsterECSEffect)
                    continue;

                effect.End();
            }

            foreach (var effect in this.effectListComponent.GetPulseEffects())
            {
                effect.End();
            }

            if (alsoCancelBolster)
            {
                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                bolsterEffect?.End();
            }
        }

        private StatusEffectPublisher _statusEffectPublisher;
        public StatusEffectPublisher StatusEffectPublisher => _statusEffectPublisher ??= new StatusEffectPublisher(this);

        public PlayerWebSocket WebSocket
        {
            get;
            set;
        }
        public HashSet<string> ExploreList { get; set; }

        public bool TryQueueExplorationForSave(string entityId, string type)
        {
            // Use the shared writer so areas persist without waiting for a character save,
            // and a relog also sees discoveries whose database writes are still pending.
            return ExplorationProgressService.MarkExplored(this, entityId, type);
        }
        public List<string> TeleportUnlockList { get;   set; }
        public List<string> TeleportUnlockListID { get;   set; }

        public override void OnProgressQuestStep(PlayerRewardQuestProgress quest, DQRQuestGoal step)
        {
            base.OnProgressQuestStep(quest, step);
            OnQuestProgressChanged();
            if (WebSocket != null)
            {
                WebSocket.SendUpdateQuestProgress(quest);
                if (step != null)
                {
                    WebSocket.SendFloatingUiEvent(
                        API.Realtime.FloatingUiEventType.QuestStepProgress,
                        0,
                        false,
                        (int)step.Type,
                        step.Current,
                        step.Target,
                        step.BaseDescription,
                        step.Description);
                }
            }
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (source == this) {
                Dictionary<string, BTDialogMenu> menuActions = this.TempProperties.GetProperty<Dictionary<string, BTDialogMenu>>("currentmenu");
                if (menuActions != null && menuActions.ContainsKey(str))
                {
                    menuActions[str].Action(this, menuActions[str]);
                }
            }
            return base.WhisperReceive(source, str);
        }
        public override bool HasAbilityToUseItem(DbItemTemplate item)
        {
            if (GameStableMaster.IsGroupLeaderFlightTicket(item))
                return GameStableMaster.CanUseGroupLeaderFlight(this);

            return base.HasAbilityToUseItem(item);
        }

        public bool HasAbilityToUseItemMerchant(DbItemTemplate item, int page, int slot)
        {
            if (TargetObject is GameCraftedItemsMerchant gcim)
            {
                bool sending_dynamic_trade_items_merchant = this.TempProperties.GetProperty<bool>("sending_dynamic_trade_items_merchant");
                if (sending_dynamic_trade_items_merchant) 
                {
                    return gcim.HasItemInStock(item);
                }
            }
            if (TargetObject is TownSupplyMerchant gcim2)
            {
                bool sending_dynamic_trade_items_merchant = this.TempProperties.GetProperty<bool>("sending_dynamic_trade_items_merchant");
                if (sending_dynamic_trade_items_merchant)
                {
                    return gcim2.HasItemInStock(item);
                }
            }
            return HasAbilityToUseItem(item);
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

        public void Clear() { } 
    }
    public class ExploreZoneProgress
    {
        public int current
        {
            get;
            set;
        }
        public int max
        {
            get;
            set;
        }
    }
}
