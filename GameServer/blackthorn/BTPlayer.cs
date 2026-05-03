using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Blackthorn.GS;
using DOL.GS.Styles;
using Blackthorn.GS.Tasks;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.PropertyCalc;
using DOL.GS.Quests;
using DOL.GS.ServerProperties;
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
    }
    public enum BTPlayerType : int
    {
        Normal = 0,
        CreatingCharacter = 1,
        LoadTestWizard = 2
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

        public int HighestRecentGroupSize { get; set; } = 1;
        public DateTime HighestGroupSizeTime { get; set; } = DateTime.MinValue;

        /// <summary>
        /// Immediately clears the group size memory back to the player's current
        /// (or solo) size. Called on zone change, logout, and death+release.
        /// See <see cref="GroupSizeCache"/> for full documentation.
        /// </summary>
        public void ResetGroupSizeCache() => GroupSizeCache.Reset(this);

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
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
                if (CurrentRegionID == 299) return false;
                return CurrentZone.IsRvR;
            }
        }

        public override int GetCharacterConLevel(GameObject compare)
        {
            if (Bolstered)
            {
                return GameObject.GetCharacterConLevel(LevelToUse, compare.LevelToUse);
            }
            return base.GetCharacterConLevel(compare);
        }
        protected override void CreateInventory()
        {
            m_inventory = new BTPlayerInventory(this);
        }

        public override bool AddQuest(AbstractQuest quest)
        {
            bool res = base.AddQuest(quest);
            WebSocket.SendRefetchQuests();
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

        //Info sent to the launcher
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
                             var color = (ConColor)this.GetCharacterConLevel(npc);
                            //var color = (ConColor)npc.GetCharacterConLevel(this);
                            //Console.WriteLine($"{npc.Name} has level {npc.Level} v player {Level}, color is {color}");
                            if (!conColorXCount.ContainsKey(color))
                            {
                                conColorXCount.Add(color, 0);
                            }
                            conColorXCount[color] += 1;
                        }
                        var highest = conColorXCount.OrderByDescending(a => a.Value).FirstOrDefault();
                        if (highest.Key == ConColor.GREY) continue;
                        heatmap.Add(new HeatmapBlob()
                        {
                            X = x,
                            Y=  y,
                            Color = highest.Key
                        });

                      //  heatmap[x, y] = (int)highest.Key;
                        //Console.WriteLine($"At {x}, {y} concolor is {highest.Key}");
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

            return new
            {
                isValid = true,
                privLevel = Client?.Account?.PrivLevel ?? 0,
                isGm = Client?.Account?.PrivLevel >= (uint)ePrivLevel.GM,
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
                craftSkills = CraftingSkills,
                zoneId = CurrentZone?.ID,
                inRvr = CurrentZone?.IsRvR,
                regionId = CurrentRegion?.ID,
                regionName = CurrentRegion.Description,
                zoneName = CurrentZone?.Description,
                reputation = influenceDtos,
                thidParticipationEffort = ThidParticipant?.TotalEffort,
                thidParticipationNextTick = ThidrankiParticipationService.NextTick,
                currentGameLoopTime = GameLoop.GameLoopTime,
                cellSize,
                heatmap,
                exploreZones = ExploreZones,
                frontierMonsterSlayingPoints = Settings.FrontierMonsterSlayingPoints,
                allCharactersInfo = allCharactersInfo,
                group = groupInfo,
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
                }
            };
        }

        static List<BTUIMapMarker> STATIC_MARKERS = new()
        {
            new BTUIMapMarker()
            {
                id = $"town_cotswold",
                name = $"Cotswold Village",
                type = EMapMarkerType.Town.GetStringValue(),
                x =10588,
                y = 28560,
                z = 2280,
                zoneId = 0,
                metadata = new
                {
                    townInfluence = 300
                }
            }
        };
        private static readonly Dictionary<string, List<BTUIMapMarker>> ClassTrainerMapMarkerCache = new();
        private static readonly object ClassTrainerMapMarkerCacheLock = new();
        private static readonly Dictionary<int, List<BTUIMapMarker>> ServiceMerchantMapMarkerCache = new();
        private static readonly object ServiceMerchantMapMarkerCacheLock = new();
        private static readonly Dictionary<int, List<BTUIMapMarker>> ServiceNpcMapMarkerCache = new();
        private static readonly object ServiceNpcMapMarkerCacheLock = new();
        private static readonly Dictionary<int, List<BTUIMapMarker>> BindStoneMapMarkerCache = new();
        private static readonly object BindStoneMapMarkerCacheLock = new();

        public static void PopulateMapMarkerCaches()
        {
            Dictionary<string, List<BTUIMapMarker>> classTrainerMarkers = BuildClassTrainerMapMarkerCache();
            Dictionary<int, List<BTUIMapMarker>> serviceMerchantMarkers = BuildServiceMerchantMapMarkerCache();
            Dictionary<int, List<BTUIMapMarker>> serviceNpcMarkers = BuildServiceNpcMapMarkerCache();
            Dictionary<int, List<BTUIMapMarker>> bindStoneMarkers = BuildBindStoneMapMarkerCache();

            lock (ClassTrainerMapMarkerCacheLock)
            {
                ClassTrainerMapMarkerCache.Clear();
                foreach (var entry in classTrainerMarkers)
                {
                    ClassTrainerMapMarkerCache[entry.Key] = entry.Value;
                }
            }

            lock (ServiceMerchantMapMarkerCacheLock)
            {
                ServiceMerchantMapMarkerCache.Clear();
                foreach (var entry in serviceMerchantMarkers)
                {
                    ServiceMerchantMapMarkerCache[entry.Key] = entry.Value;
                }
            }

            lock (ServiceNpcMapMarkerCacheLock)
            {
                ServiceNpcMapMarkerCache.Clear();
                foreach (var entry in serviceNpcMarkers)
                {
                    ServiceNpcMapMarkerCache[entry.Key] = entry.Value;
                }
            }

            lock (BindStoneMapMarkerCacheLock)
            {
                BindStoneMapMarkerCache.Clear();
                foreach (var entry in bindStoneMarkers)
                {
                    BindStoneMapMarkerCache[entry.Key] = entry.Value;
                }
            }
        }

        public List<BTUIMapMarker> GetMapMarkers()
        {
            List<BTUIMapMarker> markers = new List<BTUIMapMarker>();
            /*
            List<BTUIMapMarker> regionMarkers = BTCache.GetOrUpdate<List<BTUIMapMarker>>($"1region_markers_{CurrentRegionID}", () =>
            {
                var tea = WorldMgr.GetNPCsByType(typeof(NPCArea_TownInfluence), this.CurrentRegionID);
                return WorldMgr.GetNPCsByType(typeof(NPCArea_TownInfluence), this.CurrentRegionID).Select(npc =>
                {
                    return new BTUIMapMarker()
                    {
                        id = $"town_{npc.Name}",
                        name = npc.Name,
                        type = EMapMarkerType.Town.GetStringValue(),
                        x = npc.X - (npc.CurrentZone.XOffset),
                        y = npc.Y - (npc.CurrentZone.YOffset),
                        z = npc.Z,
                        zoneId = npc.CurrentZone.ID,
                        metadata = new
                        {
                            townInfluence = 0
                        }
                    };
                }).ToList();

            }, 5);

            */
             
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetFrontierKeeps())
            {
                if (keep.CurrentZone == null) continue;
                var keepRelics = keep.IsRelic
                    ? RelicMgr.GetRelics()
                        .Where(relic => relic.CurrentRelicPad?.CurrentZone?.ID == keep.CurrentZone.ID)
                        .Select(relic => new
                        {
                            id = relic.InternalID,
                            name = relic.Name,
                            type = relic.RelicType.ToString(),
                            originalRealm = relic.OriginalRealm,
                            ownerRealm = relic.Realm,
                            lastRealm = relic.LastRealm,
                            isMounted = relic.IsMounted,
                            carrierName = relic.CurrentCarrier?.Name,
                            padName = relic.CurrentRelicPad?.Name,
                            padRealm = relic.CurrentRelicPad?.Realm,
                            lastCaptureDate = relic.LastCaptureDate
                        })
                        .ToList()
                    : null;
                markers.Add(new BTUIMapMarker()
                {
                    id = $"keep_{keep.KeepID}",
                    name = keep.Name,
                    type = EMapMarkerType.Keep.GetStringValue(),
                    x = keep.X - (keep.CurrentZone.XOffset),
                    y = keep.Y - (keep.CurrentZone.YOffset),
                    z = keep.Z,
                    zoneId = keep.CurrentZone.ID,
                    metadata = new
                    {
                        keepId = keep.KeepID,
                        level = keep.Level,
                        baseLevel = keep.BaseLevel,
                        originalRealm = keep.OriginalRealm,
                        inCombat = keep.InCombat,
                        realm = keep.Realm,
                        guildName = keep.Guild?.Name,
                        capturedTime = keep.CapturedTime,
                        isPortalKeep = keep.IsPortalKeep,
                        isRelic = keep.IsRelic,
                        relics = keepRelics
                    }
                });
               
            }
            BTUIMapMarker gravestoneMarker = GetGravestoneMapMarker();
            if (gravestoneMarker != null)
            {
                markers.Add(gravestoneMarker);
            }
            markers.AddRange(STATIC_MARKERS);
            markers.AddRange(GetClassTrainerMapMarkers());
            markers.AddRange(GetServiceMerchantMapMarkers());
            markers.AddRange(GetServiceNpcMapMarkers());
            markers.AddRange(GetBindStoneMapMarkers());
           // markers.AddRange(regionMarkers);

            // Data driven reward quests 
            lock (_dataQuestsLock)
            {
                //available quests, currently broken

               // var questsWhichCanBeAccepted = GameObject.DataQuestCache.Where(A => A.EndTime.Year == 1 || DateTime.UtcNow < A.EndTime).ToList();
                foreach (DQRewardQ quest in GameObject.DataQuestCache)
                {
                    /*
                    if (quest.CheckQuestQualification(this))
                    {
                        if (quest.StartObject == null)
                        {
                            quest.StartObject = quest.FindStartNPC();
                        }
                        if (quest.StartObject == null)
                        {
                            log.Info($"quest.startObject still null? {quest.DBDataQuest.ID}, startObject: {quest.DBDataQuest.StartObject}");
                            continue;
                        }
                        markers.Add(new BTUIMapMarker()
                        {
                            id = $"quest_{quest.ID}",
                            name = $"{quest.Name}",
                            type = EMapMarkerType.QuestAccept.GetStringValue(),
                            x = quest.StartObject.X - (quest.StartObject.CurrentZone.XOffset),
                            y = quest.StartObject.Y - (quest.StartObject.CurrentZone.YOffset),
                            z = quest.StartObject.Z,
                            zoneId = quest.StartObject.CurrentZone.ID
                        });
                        Console.WriteLine($"Quest to accept!");
                    }*/
                }
                //current quests
                foreach (var quest in QuestList.Keys.Where(a => a is DQRewardQ).Select(a =>  a as  DQRewardQ))
                {
                    if (quest.CurrentGoal == null)
                    {
                        log.Info($"Quest {quest.DBDataQuest.ID} has no currentgoal for player {Name}");
                        continue;
                    }

                    foreach (var step in quest.Goals)
                    {
                        foreach (var trigger in step.Triggers)
                        {

                        }
                    }
                    /*
                    foreach (Trigger trigger in quest.CurrentGoal.Triggers)
                    {
                        if (trigger.DBTrigger.Type == EPlayerAction.KillMob.GetStringValue())
                        {
                            string cacheKey = $"mapmarkers_{trigger.DBTrigger.Target}"; 
                            Console.WriteLine($"Cachekey {cacheKey}");
                            List<BTUIMapMarker> cachedMarkers = BTCache.Get<List<BTUIMapMarker>>(cacheKey);
                            if (cachedMarkers == null)
                            { 
                                var npcs = WorldMgr.GetNPCsByName(trigger.DBTrigger.Target);
                                List<BTUIMapMarker> npcMarkers = npcs.Select(npc => new BTUIMapMarker()
                                {
                                    id = $"quest_step_goal_{quest.CurrentGoal.DBStepID}",
                                    name = $"{quest.CurrentGoal.Description}",
                                    type = EMapMarkerType.QuestStepGoal.GetStringValue(),
                                    x = npc.X - (npc.CurrentZone.XOffset),
                                    y = npc.Y - (npc.CurrentZone.YOffset),
                                    z = npc.Z,
                                    zoneId = npc.CurrentZone.ID,
                                }).ToList();
                                BTCache.Set(cacheKey, () => npcMarkers, 600);
                                cachedMarkers = npcMarkers;

                            }
                            Console.WriteLine($"npcMarkers {cachedMarkers.Count} for {trigger.DBTrigger.Target}");
                            if (trigger.DBTrigger.Target == "rock imp")
                            {
                                foreach (var market in cachedMarkers)
                                {
                                    Console.WriteLine($"Markr {market.zoneId} - {market.x}, {market.y} id: {market.id}");
                                }
                            }
                            Console.WriteLine($"cachedMarkers {cachedMarkers.Count} for {quest.Name}");
                            markers.AddRange(cachedMarkers);
                        }

                    } */
                }
            }
            List<GameNPC> trash = new List<GameNPC>();
         
         /*
            foreach (GameNPC npc in NpcMgr.GetNPCOfZoneID(CurrentZone.ID))
            {
                if (npc is GameKeepGuard || npc.Level > 200) continue;
                if (!GameServer.ServerRules.IsAllowedToAttack(this, npc, false)) continue;
             //   if (npc.Name.Contains("Glasan")) //npc.IsNamed || (markers.Count < 10 && !trash.Exists(b => b.GetDistanceTo(npc) < 5000)))
                if (npc.IsNamed)
                {
                    if (markers.Count == 0)
                    {
                        Console.WriteLine($"test: {npc.CurrentZone.XOffset * npc.CurrentZone.Width}, npc.CurrentZone.XOffset: {npc.CurrentZone.XOffset}, width: {npc.CurrentZone.Width}");

                    } 
                    trash.Add(npc);
                     
                    
                    markers.Add(new BTUIMapMarker()
                    {
                        id = $"boss_{npc.InternalID}",
                        name = npc.Name,
                        type = EMapMarkerType.Boss.GetStringValue(),
                        x = npc.X - (npc.CurrentZone.XOffset),
                        y = npc.Y - (npc.CurrentZone.YOffset),
                        z = npc.Z,
                        zoneId = npc.CurrentZone.ID
                    });
                }
            } */
            markers.AddRange(FrontierPortalService.LocationMapMarkers);

            // Echo camp markers (dynamic)
            markers.AddRange(DOL.GS.EchoService.Instance.EchoCampMapMarkers);
         //   Console.WriteLine($"Marker at {markers[markers.Count - 1].x}, {markers[markers.Count - 1].y}, {markers[markers.Count - 1].z}");
            return markers;
        }

        public BTUIMapMarker GetGravestoneMapMarker()
        {
            GameGravestone gravestone = GetActiveGravestone();
            Zone zone = gravestone?.CurrentZone;
            if (gravestone == null || zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"gravestone_{InternalID}",
                name = gravestone.Name,
                type = EMapMarkerType.Gravestone.GetStringValue(),
                x = gravestone.X - zone.XOffset,
                y = gravestone.Y - zone.YOffset,
                z = gravestone.Z,
                zoneId = zone.ID,
                objectId = gravestone.InternalID,
                metadata = new
                {
                    regionId = gravestone.CurrentRegionID,
                    model = gravestone.Model,
                    heading = gravestone.Heading,
                    xpValue = gravestone.XPValue
                }
            };
        }

        private GameGravestone GetActiveGravestone()
        {
            return GameGravestone.GetGravestoneForOwner(this);
        }

        private List<BTUIMapMarker> GetClassTrainerMapMarkers()
        {
            string cacheKey = $"{(int)Realm}:{CharacterClass.ID}";
            lock (ClassTrainerMapMarkerCacheLock)
            {
                if (!ClassTrainerMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private List<BTUIMapMarker> GetServiceMerchantMapMarkers()
        {
            int cacheKey = (int)Realm;
            lock (ServiceMerchantMapMarkerCacheLock)
            {
                if (!ServiceMerchantMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private List<BTUIMapMarker> GetServiceNpcMapMarkers()
        {
            int cacheKey = (int)Realm;
            lock (ServiceNpcMapMarkerCacheLock)
            {
                if (!ServiceNpcMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private List<BTUIMapMarker> GetBindStoneMapMarkers()
        {
            int cacheKey = (int)Realm;
            lock (BindStoneMapMarkerCacheLock)
            {
                if (!BindStoneMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private static Dictionary<string, List<BTUIMapMarker>> BuildClassTrainerMapMarkerCache()
        {
            var markersByKey = new Dictionary<string, List<BTUIMapMarker>>();
            var trainers = WorldMgr.GetNPCsByType(typeof(GameTrainer))
                .OfType<GameTrainer>()
                .Where(trainer => trainer.CurrentZone != null)
                .ToList();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                foreach (eCharacterClass characterClass in Enum.GetValues(typeof(eCharacterClass)).Cast<eCharacterClass>())
                {
                    if (characterClass == eCharacterClass.Unknown)
                    {
                        continue;
                    }

                    int classId = (int)characterClass;
                    string cacheKey = $"{(int)realm}:{classId}";
                    markersByKey[cacheKey] = trainers
                        .Where(trainer => trainer.TrainedClass == eCharacterClass.Unknown || trainer.TrainedClass == characterClass)
                        .Select(trainer => new BTUIMapMarker()
                        {
                            id = $"class_trainer_{trainer.InternalID}",
                            name = trainer.Name,
                            type = EMapMarkerType.ClassTrainer.GetStringValue(),
                            x = trainer.X - trainer.CurrentZone.XOffset,
                            y = trainer.Y - trainer.CurrentZone.YOffset,
                            z = trainer.Z,
                            zoneId = trainer.CurrentZone.ID,
                            objectId = trainer.InternalID,
                            metadata = new
                            {
                                classId,
                                className = characterClass.ToString(),
                                guildName = trainer.GuildName
                            }
                        })
                        .ToList();
                }
            }

            return markersByKey;
        }

        private static Dictionary<int, List<BTUIMapMarker>> BuildServiceMerchantMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, List<BTUIMapMarker>>();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var markers = new List<BTUIMapMarker>();

                foreach (GameMerchant merchant in WorldMgr.GetNPCsByType(typeof(GameMerchant)).OfType<GameMerchant>())
                {
                    if (merchant.CurrentZone == null || merchant.TradeItems == null)
                    {
                        continue;
                    }

                    if (merchant.Realm != eRealm.None && merchant.Realm != realm)
                    {
                        continue;
                    }

                    bool sellsPoison = false;
                    bool sellsAmmo = false;
                    bool sellsDye = false;
                    int poisonCount = 0;
                    int ammoCount = 0;
                    int dyeCount = 0;

                    foreach (MerchantRow row in merchant.TradeItems.GetAllMerchantData())
                    {
                        DbItemTemplate item = row.DbItemTemplate;
                        if (item == null)
                        {
                            continue;
                        }

                        switch ((eObjectType)item.Object_Type)
                        {
                            case eObjectType.Poison:
                                sellsPoison = true;
                                poisonCount++;
                                break;
                            case eObjectType.Arrow:
                            case eObjectType.Bolt:
                                sellsAmmo = true;
                                ammoCount++;
                                break;
                        }

                        if (IsDyeItem(item))
                        {
                            sellsDye = true;
                            dyeCount++;
                        }
                    }

                    if (sellsPoison)
                    {
                        markers.Add(CreateServiceMerchantMapMarker(merchant, EMapMarkerType.PoisonMerchant, "Poison Merchant", poisonCount));
                    }

                    if (sellsAmmo)
                    {
                        markers.Add(CreateServiceMerchantMapMarker(merchant, EMapMarkerType.ArrowMerchant, "Arrow Merchant", ammoCount));
                    }

                    if (sellsDye)
                    {
                        markers.Add(CreateServiceMerchantMapMarker(merchant, EMapMarkerType.DyeMerchant, "Dye Merchant", dyeCount));
                    }
                }

                markersByRealm[(int)realm] = markers;
            }

            return markersByRealm;
        }

        private static Dictionary<int, List<BTUIMapMarker>> BuildServiceNpcMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, List<BTUIMapMarker>>();
            var serviceNpcs = WorldMgr.GetNPCsByType(typeof(GameHealer))
                .OfType<GameNPC>()
                .Concat(WorldMgr.GetNPCsByType(typeof(Recharger)).OfType<GameNPC>())
                .Where(npc => npc.CurrentZone != null)
                .ToList();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                markersByRealm[(int)realm] = serviceNpcs
                    .Where(npc => npc.Realm == eRealm.None || npc.Realm == realm)
                    .Select(npc => CreateServiceNpcMapMarker(
                        npc,
                        npc is GameHealer ? EMapMarkerType.Healer : EMapMarkerType.Recharger,
                        npc is GameHealer ? "Healer" : "Recharger"))
                    .ToList();
            }

            return markersByRealm;
        }

        private static Dictionary<int, List<BTUIMapMarker>> BuildBindStoneMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, List<BTUIMapMarker>>();
            IList<DbBindPoint> bindPoints = GameServer.Database.SelectAllObjects<DbBindPoint>();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                markersByRealm[(int)realm] = bindPoints
                    .Where(bindPoint => bindPoint.Realm == 0 || bindPoint.Realm == (int)realm)
                    .Select(CreateBindStoneMapMarker)
                    .Where(marker => marker != null)
                    .ToList();
            }

            return markersByRealm;
        }

        private static bool IsDyeItem(DbItemTemplate item)
        {
            if (item == null)
            {
                return false;
            }

            string name = item.Name ?? string.Empty;
            string idnb = item.Id_nb ?? string.Empty;
            return name.IndexOf("dye", StringComparison.OrdinalIgnoreCase) >= 0
                || idnb.IndexOf("dye", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static BTUIMapMarker CreateServiceMerchantMapMarker(GameMerchant merchant, EMapMarkerType markerType, string serviceType, int itemCount)
        {
            return new BTUIMapMarker()
            {
                id = $"{markerType.GetStringValue().ToLowerInvariant()}_{merchant.InternalID}",
                name = merchant.Name,
                type = markerType.GetStringValue(),
                x = merchant.X - merchant.CurrentZone.XOffset,
                y = merchant.Y - merchant.CurrentZone.YOffset,
                z = merchant.Z,
                zoneId = merchant.CurrentZone.ID,
                objectId = merchant.InternalID,
                metadata = new
                {
                    serviceType,
                    itemCount,
                    guildName = merchant.GuildName
                }
            };
        }

        private static BTUIMapMarker CreateServiceNpcMapMarker(GameNPC npc, EMapMarkerType markerType, string serviceType)
        {
            return new BTUIMapMarker()
            {
                id = $"{markerType.GetStringValue().ToLowerInvariant()}_{npc.InternalID}",
                name = npc.Name,
                type = markerType.GetStringValue(),
                x = npc.X - npc.CurrentZone.XOffset,
                y = npc.Y - npc.CurrentZone.YOffset,
                z = npc.Z,
                zoneId = npc.CurrentZone.ID,
                objectId = npc.InternalID,
                metadata = new
                {
                    serviceType,
                    guildName = npc.GuildName
                }
            };
        }

        private static BTUIMapMarker CreateBindStoneMapMarker(DbBindPoint bindPoint)
        {
            Region region = WorldMgr.GetRegion((ushort)bindPoint.Region);
            Zone zone = region?.GetZone(bindPoint.X, bindPoint.Y);
            if (zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"bindstone_{bindPoint.Region}_{bindPoint.X}_{bindPoint.Y}_{bindPoint.Z}",
                name = "Bind Stone",
                type = EMapMarkerType.BindStone.GetStringValue(),
                x = bindPoint.X - zone.XOffset,
                y = bindPoint.Y - zone.YOffset,
                z = bindPoint.Z,
                zoneId = zone.ID,
                metadata = new
                {
                    serviceType = "Bind Stone",
                    realm = bindPoint.Realm,
                    radius = bindPoint.Radius,
                    regionId = bindPoint.Region
                }
            };
        }

        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            if (base.MoveTo(regionID, x, y, z, heading))
            {
                OnDoAction(EPlayerAction.ChangeRegion, new MoveToEventArgs(regionID, x, y, z, heading));

                // Check realm switching timer after successful move
                CheckRealmSwitchingTimer();
                return true;
            }
            return false;
        }
        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            if (BTPlayerType == BTPlayerType.LoadTestWizard) return;

            base.TakeDamage(source, damageType, damageAmount, criticalAmount);
        }

        // this is for the BT Launcher Map, this is updated every 2-3s by the launcher, then we check below if it has been updated in the last 5s, if so we send the players position to the launcher!
        public long LastTrackPositionChangeTime = 0;

        BTUIMapMarker playerMarker = null;
        public void HandlePlayerPositionChange()
        {
            //Console.WriteLine($"HandlePlayerPositionChange {GameLoop.GameLoopTime}");
            if (GameLoop.GameLoopTime < LastTrackPositionChangeTime + 5000 && CurrentZone != null)
            {
                List<BTUIMapMarker> markers = new List<BTUIMapMarker>();
                if (playerMarker == null)
                {
                    playerMarker = new BTUIMapMarker()
                    {

                        id = $"main_player",
                        name = this.Name,
                        type = EMapMarkerType.MainPlayer.GetStringValue(),
                        x = X - (CurrentZone.XOffset),
                        y = Y - (CurrentZone.YOffset),
                        z = Z,
                        zoneId = CurrentZone?.ID
                    };
                }
                playerMarker.x = X - (CurrentZone.XOffset);
                playerMarker.y = Y - (CurrentZone.YOffset);
                //Console.WriteLine($"playerMarker {playerMarker.x}, {playerMarker.y}. offsets: {CurrentZone.XOffset}, {CurrentZone.YOffset}");
                playerMarker.z = Y - Z;
                playerMarker.zoneId = CurrentZone.ID;
                markers.Add(playerMarker);

                WebSocket.SendUpdateMapObjects(markers);
                //Console.WriteLine($"Sending {markers.Count} dynamic markers");

            }
            
            // Check for zone change and fire event
            Zone currentZone = this.CurrentZone;
            if (currentZone != _lastZone && _lastZone != null)
            {
                var changeZoneArgs = new ChangeZoneEventArgs(this, _lastZone, currentZone);

                // Fire the OnDoAction event for any listening quest steps
                this.OnDoAction(EPlayerAction.ChangeZone, changeZoneArgs);

                if (Settings != null)
                {
                    DateTime currentDay = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, DateTime.UtcNow.Day, 4, 0, 0, 0, 0, DateTimeKind.Utc);
                    //Out.SendMessage($"Zone change! Settings.LastFSMReset: {Settings.LastFSMReset} vs {currentDay}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    if (currentDay > Settings.LastFSMReset || Settings.LastFSMReset.Year == 2000)
                    {
                        Settings.LastFSMReset = currentDay;

                        // Reset mob type tasks (standalone, no quest system)
                        var progress = MobTypeTaskProgressItems;
                        bool resetAny = false;
                        foreach (var item in progress)
                        {
                            if (item.Tier != 1 || item.Current != 0 || item.Max != 10)
                            {
                                resetAny = true;
                            }
                            item.Tier = 1;
                            item.Current = 0;
                            item.Max = 10; // Tier 1 default
                        }
                        
                        if (resetAny)
                        {
                            MarkMobTypeTaskProgressDirty();
                            Out.SendMessage($"Your Frontier Monster Slaying task progress has received a daily reset!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        }
                    }
                }
            }

            _lastZone = currentZone;
        }

        public override void OnZoneChanged(Zone oldZone, Zone newZone)
        {
            // Zone transition (loading screen) clears group size memory immediately.
            ResetGroupSizeCache();

            base.OnZoneChanged(oldZone, newZone);

            if (newZone?.IsDungeon == true)
            {
                DiscoverArea.TryDiscoverDungeonZone(this, newZone, out _);
            }

            if (newZone?.ID == 299 && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
            {
                int thidRRCap = Properties.Old_Thid_MaxRealmLevel;
                if (Level >= 36 || RealmLevel >= thidRRCap)
                {
                    Out.SendMessage("You have exceeded the maximum allowed level or realm rank in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    log.Info($"Player {Name} (ID: {ObjectId}) entered Thidranki over cap (Level={Level}, RR={RealmLevel}). Moving to bind point.");
                    MoveToBind();
                }
            }

            if (newZone?.ZoneRegion.ID == 238)
            { 
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                PlayerObjectCache.Clear();
            } else if (oldZone?.ZoneRegion.ID == 238)
            {

                // Remove bolster if not in any bolster zone
                ECSGameEffect bolsterEffect2 = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                if (bolsterEffect2 != null)
                    bolsterEffect2.End();
            }

            if (Settings == null || !Settings.OFBolsterEnabled)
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

        public void StartOFBolsterEffect()
        {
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
        /// Returns the effective group size for intel and gate checks.
        /// See <see cref="GroupSizeCache.GetEffectiveSize"/> for full documentation.
        /// </summary>
        public int GetScoutingEffectiveGroupSize() => GroupSizeCache.GetEffectiveSize(this);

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
        public List<DQRewardQ> CurrentQuests { get; set; } = new();

        public bool OnDoAction(EPlayerAction action, EventArgs eventArgs, PerformanceMeasurer measure = null)
        { 
            if (TriggerManager.Triggers == null) return false;

            PerformanceMeasurer ownedMeasure = null;
            if (measure == null)
            {
                ownedMeasure = BTUtils.MeasurePerformance($"OnDoAction_{action.GetStringValue()}", 30);
                measure = ownedMeasure;
            }

            try
            {
                measure?.Start($"StaticFunctionsAndQuests");
                TriggerManager.TryStaticFunctions(action, this, eventArgs);
                foreach (var quest in CurrentQuests)
                {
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

                        if (npc.EchoCamp != null)
                        {
                            int toKill = 0;
                            int size = npc.EchoCamp.Members.Count;
                            EchoCampNPC campNpc = npc.EchoCamp.NPC;
                            foreach (GameNPC onpc in npc.EchoCamp.Members)
                            {
                                if (onpc.IsAlive)
                                {
                                    toKill += 1;
                                }
                            } 
                            if (size > 0 && campNpc != null)
                            {
                                if (toKill == 0)
                                {
                                    Out.SendMessage($"The haunting power binding the curse fades into nothing.", eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
                                    campNpc.NotifyItsOver();
                                }
                                else
                                {
                                    Out.SendMessage($"The haunting power of the curse diminishes: {(size - toKill)}/{size}", eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
                                }
                            }
                        }

                        foreach (DQRewardQ questTemplate in npc.QuestsPartOf)
                        {

                            if (!questTemplate.IsActive) continue;
                            if (!(questTemplate is AreaQuest)) continue;

                            DQRewardQ existingQuest = QuestList.Keys
                                .OfType<DQRewardQ>()
                                .FirstOrDefault(q => q.ID == questTemplate.ID);

                            if (existingQuest is AreaQuest existingAreaQuest)
                            {
                                continue;
                            }

                            if (!questTemplate.CheckQuestQualification(npc, this))
                            {
                                continue;
                            }

                            this.GiveQuest(questTemplate.ID, isSilent: true);

                            DQRewardQ grantedQuest = this.QuestList.Keys
                                .OfType<DQRewardQ>()
                                .FirstOrDefault(q => q.ID == questTemplate.ID);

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
                    foreach (Trigger trigger in  temp.ToList())
                        anyTriggered |= TryTriggerTrigger(trigger, eventArgs, measure);
                }

                measure?.End($"AllPlayers");
                measure?.Start($"QuestStep");

                foreach (var bq in QuestList.Keys)
                {
                    if (bq is DQRewardQ quest)
                    {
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

        public override void DealDamage(AttackData ad)
        {
            base.DealDamage(ad);

            // Only trigger for enemies (GameNPC or other GameLiving that are not this player)
            if (ad.Target is GameLiving enemy && enemy != this && ad.Damage > 0)
            {
                this.OnDoAction(EPlayerAction.DamageEnemy, new DamageEnemyEventArgs(enemy, ad.DamageType, ad.Damage, ad.CriticalDamage));
            }
        }

        public void GiveQuest(int questId, bool isSilent = false, bool isRepeatable = false)
        {
            DQRewardQ baseQuest = GameObject.DataQuestCache.Where(a => a.ID == questId).FirstOrDefault();
            if (baseQuest == null)
            {
                log.Error($"Dynamic quests can't find questId: {questId}");
                return;
            }
            if (baseQuest.DBDataQuest == null)
            {
                log.Error($"GiveQuest - there's no dbdataquest, we need to fix this, we shouldnt reply on the dbquest");
                return;
            }
            GiveQuest(baseQuest, isSilent, isRepeatable);
        }
        public void GiveQuest(DQRewardQ baseQuest, bool isSilent = false, bool isRepeatable = false)
        {

            DbCharacterXRewardQuest charQuest = isRepeatable ? DQRewardQ.CreateNewCharacterQuest(this, baseQuest, true) : DQRewardQ.GetCharacterQuest(this, baseQuest, true);
            List<DBRewardQuestStep> steps = GameObject.DQRewardStepsCache.Where(step => GameObject.IsStepForQuest(step, baseQuest.DBDataQuest)).ToList();
            //25th june 2025, this might be wrong? what if the quest has no dbquest..



            // DQRewardQ dq = new DQRewardQ(this, charQuest, baseQuest);
            DQRewardQ dq = QuestManager.GetDQRewardQ(this as BTPlayer, baseQuest, baseQuest.GetType().FullName, charQuest);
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
                DQRewardQ baseQuest = GameObject.DataQuestCache.Where(a => a.ID == questId).FirstOrDefault();
                if (baseQuest == null)
                {
                    log.Error($"Dynamic quests can't find questId: {questId}");
                    return;
                }
                if (baseQuest.DBDataQuest == null)
                {
                    log.Error($"GiveQuest - there's no dbdataquest, we need to fix this, we shouldnt reply on the dbquest");
                    return;
                }

                DbCharacterXRewardQuest charQuest = isRepeatable ? DQRewardQ.CreateNewCharacterQuest(this, baseQuest, true) : DQRewardQ.GetCharacterQuest(this, baseQuest, true);
                List<DBRewardQuestStep> steps = GameObject.DQRewardStepsCache.Where(step => GameObject.IsStepForQuest(step, baseQuest.DBDataQuest)).ToList();

               
                DQRewardQ dq = QuestManager.GetDQRewardQ(this as BTPlayer, baseQuest, baseQuest.GetType().FullName, charQuest);

                dq.Step = 1;
                this.AddQuest(dq);
                if (dq.Goals.Count > 0 && dq.Goals.Any(a => a.IsActive == false))
                {
                    dq.Goals.FirstOrDefault().IsActive = true;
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
        /// Called whenever anything to do with the players quests change (New quest, abandon quest, current goal changes)
        /// </summary>
        public void OnQuestsChanged()
        {
           // this.CurrentQuestStepIDs = QuestList.Keys.Where(a => a is DQRewardQ).SelectMany(a => (a as DQRewardQ).Goals.Select(a => a.DBStepID)).ToList();
            this.CurrentQuestStepIDs = QuestList.Keys.Where(a => a is DQRewardQ q && q.CurrentGoal != null && q.CurrentGoal.Current < q.CurrentGoal.Target).Select(a => (a as DQRewardQ).CurrentGoal.ID).ToHashSet();
            CurrentQuests = QuestList.Keys.Where(a => a is DQRewardQ q).Select(a => a as DQRewardQ).ToList();
           // Triggers = TriggerManager.GetTriggers(ETriggerOwnerType.AllPlayers, action).ToList();

            this.WebSocket?.SendRefetchQuests();

        }
        public override void Die(GameObject killer) 
        {
            base.Die(killer);

            // Check for Sputin's Legacy effect and trigger resurrection buff
            if (effectListComponent != null)
            {
                var sputinsEffect = effectListComponent.GetEffects(eEffect.SputinsLegacy).FirstOrDefault();
                if (sputinsEffect != null)
                {
                    // Remove the 30-second buff and create the 10-minute resurrection effect
                    sputinsEffect.End();
                    ECSGameEffectFactory.Create(new(this, 600000, 1), static (in ECSGameEffectInitParams i) => new SputinsLegacyRezzEffect(i));
                }
            }

            bool killedByPlayer = killer is GamePlayer || killer is GameSummonedPet;
            if (killedByPlayer || true)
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
        private string ResetSerializedSpec(string serializedSpec)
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
                        StartDownLevelEffect();
                    }
                    break;
            }
        }

        public void StartDownLevelEffect()
        {
            byte prevDownLevelTo = DownLevelTo;
            
            ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.DownLevel);
            if (bolsterEffect != null)
                bolsterEffect.End();
             

            DownLevelTo = prevDownLevelTo; 
            IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler(Abilities.Blackthorn_DownLevel);
            if (handler != null)
            {
                handler.Execute(null, this);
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

        public bool IsYetToStartQuest(int id)
        {
            if (HasCompletedDQuest(id)) return false;
            foreach (var quest in this.QuestList.Keys)
            {
                if (quest is DQRewardQ rquest && rquest.ID == id) return false;
            }
            return true;
        }
        public bool HasCompletedDQuest(DQRewardQ quest)
        {
            return HasCompletedDQuest(quest.ID);
        }
        public bool HasCompletedDQuest(int questId)
        {
            foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is DQRewardQ dq && (q as DQRewardQ).ID == questId)
                {
                    if (q.IsDoingQuest() || (q as DQRewardQ).Count >= dq.MaxQuestCount)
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
                        speed *= (1.0 + influenceBonus);
                        Out.SendMessage($"Your influence in {townController.Name} grants you a {Math.Round(influenceBonus * 100)}% crafting speed bonus!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    }
                }

                var accountsHelped = AccountAssistanceCraftingManager.Instance.GetAccountsHelped(AccountName, (byte)Realm);
                if (accountsHelped > 0)
                {
                    double helperBonus = Math.Min(accountsHelped * Properties.CRAFTING_SPEED_PER_HELPED_ACCOUNT, Properties.CRAFTING_SPEED_CAP_FROM_HELPED_ACCOUNTS); // 1% per account helped, max 300%
                    speed *= (1.0 + helperBonus);
                    Out.SendMessage($"Your contribution to the strength of the realm grants you a {Math.Round(helperBonus * 100)}% crafting speed bonus!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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
            if (this.Settings != null)
            {
                if (FrontierParticipant != null)
                {
                    Settings.PersonalBountyPool = FrontierParticipant.PersonalBountyPool;
                    Settings.StealableBountyPool = FrontierParticipant.StealableBountyPool;
                    Settings.TotalEffort = FrontierParticipant.TotalEffort;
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
            DBSpec currentSpec = Specs.FirstOrDefault(s => s.SpecId == SpecIdBeforeSwitching);
            if (currentSpec != null)
            {
                currentSpec.SerializedSpecs = sp;
                currentSpec.SerializedRealmAbilities = sra;
                currentSpec.Dirty = true;
                GameServer.Database.SaveObject(this.Specs);

                if (currentSpec.Active)
                {
                    DBCharacter.SerializedSpecs = sp;
                    DBCharacter.SerializedRealmAbilities = sra;
                    return;
                }
                else // we're swapping
                {
                    currentSpec = Specs.FirstOrDefault(s => s.Active);
                    if (currentSpec != null)
                    {
                        DBCharacter.SerializedSpecs = currentSpec.SerializedSpecs;
                        DBCharacter.SerializedRealmAbilities = currentSpec.SerializedRealmAbilities;
                    }

                    return;
                }
            }

            // if anything unexpected happens, just save into the DB
            DBCharacter.SerializedSpecs = sp;
            DBCharacter.SerializedRealmAbilities = sra;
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

                //[BT] realmtimer stuff
                // Check realm switching timer immediately upon login
                if (ServerProperties.Properties.REALM_SWITCHING_ENABLED &&
                    CurrentZone?.IsRvR == true &&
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



                HandlePlayerPositionChange();
                if (this.Name.Contains("FooWi") || this.Client.Account.DiscordID == "BlackthornSimulator")
                {
                    this.BTPlayerType = BTPlayerType.LoadTestWizard;
                }

                if (CurrentZone != null && CurrentZone.ID == 299 && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
                {
                    int thidRRCap = Properties.Old_Thid_MaxRealmLevel;
                    if (Level >= 36 || RealmLevel >= thidRRCap)
                    {
                        Out.SendMessage("You have exceeded the maximum allowed level or realm rank in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                        log.Info($"Player {Name} (ID: {ObjectId}) logged in to Thidranki over cap (Level={Level}, RR={RealmLevel}). Moving to bind point.");
                        MoveToBind();
                    }
                }

                var doneOrInProgressDbQuestIds = this.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => a as DQRewardQ).Select(a => a.DBDataQuest.ID).ToList();
                foreach (var quest in this.QuestList.Keys)
                {
                    if (quest is DQRewardQ rquest)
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

                    string message = $"Welcome to the Blackthorn Beta!\n[20th March Patch]: Implemented a new quest system, please test it out and give us feedback!";
                    foreach (string msg in message.Split('\n'))
                    {
                        Out.SendMessage(msg, eChatType.CT_BattleGroup, eChatLoc.CL_ChatWindow);
                    }

                    Out.SendMessage("[BETA] Use /ofbolster to boost your character from Level 10 for RvR testing. This feature will be removed at launch.", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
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
                    Out.SendMessage($"Use '/group list' to see all scheduled groups and '/group apply <code>' to join!", eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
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
            if (arguments.Source != null && arguments.Source is GameNPC npc && arguments.XPSource == eXPSource.NPC)
            {
                if (!this.HasPlayerKilledMob(arguments.Source.Name))
                {
                    this.AddPlayerKilledMob(arguments.Source.Name);

                    // Only award First Blood bonus if player has XP gain enabled
                    if (GainXP)
                    {
                        long expMult = 1;
                        if (npc.IsNamed) {
                            expMult = 4;
                        }
                        if (npc.Level >= 35) {
                            expMult *= 2;
                        }


                        long experienceValue = arguments.ExpTotal * expMult;

                        Out.SendMessage($"First Blood! You gain an extra {experienceValue:N0} XP.", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                        Out.SendMessage($"First Blood! You gain an extra {experienceValue:N0} XP.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);

                        //   GainExperience(eXPSource.Other, experienceValue, false,
                        GainExperience(new(arguments.Source, experienceValue, 0, 0, 0, 0, 0, false, false, eXPSource.Other));
                    }
                }

            }
        } 
        public override void OnRevive(DOLEvent e, object sender, EventArgs args)
        {
            base.OnRevive(e, sender, args);

            if (CurrentZone != null && CurrentZone.ID == 299 && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
            {
                int thidRRCap = Properties.Old_Thid_MaxRealmLevel;
                if (Level >= 36 || RealmLevel >= thidRRCap)
                {
                    Out.SendMessage("You have exceeded the maximum allowed level or realm rank in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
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
            base.OnLevelUp(previouslevel);

            OnDoAction(EPlayerAction.LevelUp, new LevelUpEventArgs(Name, Level, Realm));
            
            // Check if player is in Thidranki and has reached level 36+
            if (CurrentZone != null && CurrentZone.ID == 299 && Level >= 36 && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
            {
                if (_thidrankiRemovalTimer == null)
                {
                    Out.SendMessage("You have exceeded the maximum level allowed in Thidranki! You will be removed in 30 minutes.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    log.Info($"Player {Name} (ID: {ObjectId}) reached level {Level} in Thidranki. Starting removal countdown.");
                    _thidrankiRemovalTimer = new ThidrankiRemovalTimer(this);
                }
            }

            if (Bolstered)
            {
                RefreshBolsterEffect();
                PlayerObjectCache.Clear();
            }
            DBPlayerSettings settings = this.Settings;
            if (settings != null)
            {
                settings.EnhanceExpThisLevel = 0;
                settings.CraftExpThisLevel = 0;
                settings.ExplorationExpThisLevel = 0;
                settings.ExplorationItemsUsedThisLevel = 0;
                settings.Dirty = true;
            }
            else
            {
                Console.WriteLine($"This shouldn't be happening");
                //Out.SendMessage($"Something went wrong regarding leveling up", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }

            castingComponent?.UpdateSequences();

            foreach (GameNPC npc in GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                Out.SendNPCsQuestEffect(npc, npc.GetQuestIndicator(this));
            }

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

            var thidCap = Properties.Old_Thid_MaxRealmLevel;

            // Check if player is in Thidranki and has exceeded MaxRealmLevel
            if (CurrentZone != null && CurrentZone.ID == 299)
            {
                CheckBattlegroundRealmLevelCap(thidCap);
            }
        }

        /// <summary>
        /// Checks if the player has exceeded the MaxRealmLevel cap for the current battleground
        /// </summary>
        private void CheckBattlegroundRealmLevelCap(int maxRealmLevel)
        {
            if (CurrentRegion == null) return;
            if (Client.Account.PrivLevel > (uint)ePrivLevel.Player) return;

            var pRRank = maxRealmLevel / 10 + 1;

            if (RealmLevel >= maxRealmLevel)
            {
                // Check if a timer is already running
                if (_thidrankiRemovalTimer != null)
                {
                    // Timer already exists, inform player about existing countdown
                    Out.SendMessage($"You have exceeded the maximum realm rank ({pRRank}) allowed in this battleground!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    return;
                }

                string message = $"You have exceeded the maximum realm rank ({pRRank}) allowed in this battleground! You will be removed in 30 minutes.";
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
                if (_owner.CurrentZone == null || _owner.CurrentZone.ID != 299)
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

        public override void ProcessDeath(GameObject killer, PerformanceMeasurer performanceMeasurer)
        {
            base.ProcessDeath(killer, performanceMeasurer);

            OnDoAction(EPlayerAction.PlayerDeath, new PlayerDeathEventArgs(this, killer));
        }
        
        public override bool Quit(bool forced)
        {
            // Logout clears group size memory immediately.
            ResetGroupSizeCache();

            // Stop the removal timer if it's running
            _thidrankiRemovalTimer?.Stop();
            _thidrankiRemovalTimer = null;

            if (CurrentZone != null && CurrentZone.ID == 299 && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
            {
                int thidRRCap = Properties.Old_Thid_MaxRealmLevel;
                if (Level >= 36 || RealmLevel >= thidRRCap)
                {
                    log.Info($"Player {Name} (ID: {ObjectId}) quit in Thidranki over cap (Level={Level}, RR={RealmLevel}). Setting position to bind point.");
                    DBCharacter.Xpos = BindXpos;
                    DBCharacter.Ypos = BindYpos;
                    DBCharacter.Zpos = BindZpos;
                    DBCharacter.Region = BindRegion;
                    DBCharacter.Direction = BindHeading;
                }
            }

            return base.Quit(forced);
        }
        
        public override void Release(eReleaseType releaseCommand, bool forced)
        {
            // Death + release clears group size memory immediately.
            ResetGroupSizeCache();

            base.Release(releaseCommand, forced);

            if (CurrentZone != null && CurrentZone.ID == 299 && Client.Account.PrivLevel <= (uint)ePrivLevel.Player)
            {
                int thidRRCap = Properties.Old_Thid_MaxRealmLevel;
                if (Level >= 36 || RealmLevel >= thidRRCap)
                {
                    Out.SendMessage("You have exceeded the maximum allowed level or realm rank in Thidranki. You have been moved to your bind point.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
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
        public MacroSpecialization MacroSpecialization = null;
        public List<DBCharacterXRealmHonorSkill> RealmHonorSkills = new List<DBCharacterXRealmHonorSkill>();

        public bool IsRecording { get; private set; }
        private readonly List<string> _recordedSteps = new();
        private ushort _recordingFirstIcon;

        private const int MaxMacroSteps = 13;
        private const int MaxMacros = 15;
 
        public override async Task LoadFromDatabaseAsync(DataObject obj)
        {

            await base.LoadFromDatabaseAsync(obj);

            OnQuestsChanged();
            Macros = GameServer.Database.SelectObjects<DBMacro>(DB.Column("PlayerID").IsEqualTo(ObjectId)).ToList();
            LoadMacroData();

            if (this is FakePlayer == false)
            {
                ExploreList = GameServer.Database.SelectObjects<DBPlayerExplored>(DB.Column("PlayerID").IsEqualTo(this.DBCharacter.ObjectId)).Select(a => a.EntityID).ToList();
                //Things with AccountName in will be shared across all characters
                //!!! make sure AccountName is indexed in the database
                var accountExploreList = GameServer.Database.SelectObjects<DBPlayerExplored>(DB.Column("AccountName").IsEqualTo(this.DBCharacter.AccountName)).Select(a => a.EntityID).ToList();
                ExploreList.AddRange(accountExploreList);
                foreach (var grp in ExplorationAreaControllerNPC.Areas.Where(a => a !=  null && a.CurrentZone != null).GroupBy(a => a.CurrentZone.ID))
                {
                    this.ExploreZones[grp.Key] = new ExploreZoneProgress()
                    {

                        current = grp.Where(a => ExploreList.Contains(a.InternalID)).Count(),
                        max = grp.Count()
                    };
                }

                foreach (Zone dungeonZone in WorldMgr.Zones.Values.Where(zone => zone != null && zone.IsDungeon))
                {
                    string dungeonZoneKey = DiscoverArea.GetDungeonZoneExploreKey(dungeonZone.ID);
                    this.ExploreZones[dungeonZone.ID] = new ExploreZoneProgress()
                    {
                        current = ExploreList.Contains(dungeonZoneKey) ? 1 : 0,
                        max = 1
                    };
                }
                
                LoadParticipantData();

                if (CurrentZone?.IsDungeon == true)
                {
                    DiscoverArea.TryDiscoverDungeonZone(this, CurrentZone, out _);
                }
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

        public int GetRealmHonorSkillTier(ERealmHonorSkills skill)
        {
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
                MacroSpell spell = new MacroSpell(macro.Name, 100000 + SpellMacros.Count, (ushort)macro.Icon, 1 + SpellMacros.Count, tooltipId, eSpellType.Macro);
                spell.Macro = macro;
                SpellMacros.Add(spell);
            }
            MacroSpecialization = new MacroSpecialization("Sequence", "Sequence", 1);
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
            return basebase;
        }
        public virtual void OnChangeRegion(ushort newRegionId)
        {
            if (newRegionId == 238)
            {
                StopAllEffects(false);
            }
            else
            {
                //Porting out of thid, remove all buffs
                if (CurrentRegionID == 238 && newRegionId != 238)
                {
                    StopAllEffects(true);
                }
            }

            // Set realm switching timer when entering RvR regions
            if (ServerProperties.Properties.REALM_SWITCHING_ENABLED && Client?.Account != null)
            {
                Region newRegion = WorldMgr.GetRegion(newRegionId);
                if (newRegion?.IsRvR == true)
                {
                    DbAccount playerAccount = Client.Account;

                    // Only set if no timer is currently active OR if timer expired
                    if (playerAccount.Realm_Timer_Last_Combat == DateTime.MinValue ||
                        playerAccount.Realm_Timer_Realm == 0 ||
                        RealmSwitchingTimer.GetTimeLeftOnTimer(this) <= 0)
                    {
                        playerAccount.Realm_Timer_Last_Combat = DateTime.UtcNow;
                        playerAccount.Realm_Timer_Realm = (int)this.Realm;
                        GameServer.Database.SaveObject(playerAccount);

                        if (ServerProperties.Properties.LOG_REALM_SWITCHING)
                        {
                            log.Info($"Player {Name} ({Client.Account.Name}) entered RvR region {newRegionId} in {Realm}, setting realm switching timer");
                        }
                    }
                }
            }

            // Realm Switching Check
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
            if (CurrentZone.IsRvR && Client?.Account != null)
            {
                DbAccount playerAccount = Client.Account;
                 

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
                WebSocket.SendUpdateQuestProgress(quest);
            }
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            //Console.WriteLine($"Whisper receive {str}");
            if (source == this) {
                Dictionary<string, BTDialogMenu> menuActions = this.TempProperties.GetProperty<Dictionary<string, BTDialogMenu>>("currentmenu");
                if (menuActions != null && menuActions.ContainsKey(str))
                {
                    menuActions[str].Action(this, menuActions[str]);
                }
            }
            return base.WhisperReceive(source, str);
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
            return base.HasAbilityToUseItem(item);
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
