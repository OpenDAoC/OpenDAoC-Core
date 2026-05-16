using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static DOL.GS.API.Player;

namespace Blackthorn.GS
{
    /// <summary>
    /// Static manager class for handling group task quest functionality without a service
    /// </summary>
    public static class GroupTaskQuestManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static CreatureTypeRuleCache _creatureTypeRules = CreatureTypeRuleCache.Empty;
        
        static GroupTaskQuestManager()
        {
            // Initialize the quest in database on first access
        }

        public static void InitializeCreatureTypeRuleCache(IList<DbMobCreatureTypeRule> rules)
        {
            _creatureTypeRules = CreatureTypeRuleCache.Build(rules);

            if (log.IsInfoEnabled)
                log.Info($"Loaded {_creatureTypeRules.RuleCount} mob creature type rules.");
        }

        static bool IsEnabledForPlayer(Group group)
        {
            if (group?.Leader == null) return false;

            if (DOL.GS.ServerProperties.Properties.GROUP_TASK_QUEST_ENABLED)
            {
                return true;
            }
            var allowedAccounts = DOL.GS.ServerProperties.Properties.GROUP_TASK_QUEST_ENABLED_ACCOUNTS.Split(";").ToList();

            return allowedAccounts.Contains(group.Leader.Client.Account.Name.ToLower());
        }
        
        /// <summary>
        /// Handle group task quest when a member joins
        /// </summary>
        public static void HandleMemberJoin(Group group, GameLiving living)
        {
            if (!IsEnabledForPlayer(group)) return;
            if (living is not BTPlayer btPlayer) return;

            // If this is the second member joining (group size becomes 2), create a group quest
            if (group.MemberCount == 2)
            {
                CreateGroupTaskQuest(group);
            }
            else if (group.MemberCount > 2 && group.GroupTaskQuest != null)
            {
                // Add existing player to existing group quest
                AddPlayerToGroupTaskQuest(group, btPlayer, group.GroupTaskQuest);
            }
        }

        /// <summary>
        /// Handle group task quest when a member leaves
        /// </summary>
        public static void HandleMemberLeave(Group group, GameLiving living)
        {
            if (!IsEnabledForPlayer(group)) return;
            if (living is not BTPlayer btPlayer) return;

            // If group size drops below 2, remove the group quest
            if (group.MemberCount < 2)
            {
                RemoveGroupTaskQuest(group);
            }
            else
            {
                // Remove player from existing group quest
                RemovePlayerFromGroupTaskQuest(group, btPlayer);
            }
        }

        /// <summary>
        /// Create a new group task quest for the given group
        /// </summary>
        public static void CreateGroupTaskQuest(Group group)
        {
            if (!IsEnabledForPlayer(group)) return;
            if (group == null || group.MemberCount < 2) return;


            if (group.LastGotGroupTaskQuestTime + 180000 > GameLoop.GameLoopTime)
            {
                group.Leader?.Out.SendMessage("You must wait before getting a new Group Task Objective again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            try
            {
                // Remove any existing quest for this group
                RemoveGroupTaskQuest(group);

                // Generate objectives based on group members
                var objective = GenerateObjectiveForGroup(group);
                if (objective == null)
                {
                    group.Leader.Out.SendMessage($"A group task is not available for your group in this area, move to a different area and then use the '/grouptask reroll' command", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    log.Warn($"Failed to generate objectives for group with {group.MemberCount} members");
                    return;
                }

                // Create the quest instance
                var groupQuest = CreateGroupQuestInstance(group, objective);
                if (groupQuest == null) return;

                // Set the group's quest reference
                SetGroupTaskQuest(group, groupQuest);

                // Add quest to all group members
                foreach (var player in group.GetPlayersInTheGroup())
                {
                    if (player is BTPlayer btPlayer)
                    {
                        AddPlayerToGroupTaskQuest(group, btPlayer, groupQuest);
                    }
                }

                log.Info($"Created group quest for group with {group.MemberCount} members");
            }
            catch (Exception ex)
            {
                log.Error($"Error creating group quest: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Generate quest objectives based on group member levels and nearby monsters by creature type
        /// </summary>
        public static GroupQuestObjective GenerateObjectiveForGroup(Group group)
        {
            if (group == null) return null;


            BTPlayer highestLevelPlayer = null;
            foreach (var grpMember in group.GetPlayersInTheGroup())
            {
                if (highestLevelPlayer == null || grpMember.LevelToUse > highestLevelPlayer.LevelToUse)
                {
                    highestLevelPlayer = grpMember as BTPlayer;
                }
            }

            ConColor conThreshold = ConColor.YELLOW;
            if (group.MemberCount >= 5)
            {
                conThreshold = ConColor.RED;
            } else if (group.MemberCount >= 3)
            {
                conThreshold = ConColor.ORANGE;
            }
            else if (group.MemberCount >= 2)
            {
                conThreshold = ConColor.YELLOW;
            }
            //conThreshold = ConColor.RED;

            int groupQuestLevel = ConLevels.GetLevelFromCharacterConLevel(highestLevelPlayer.LevelToUse, (int)conThreshold);


            var players = group.GetPlayersInTheGroup().OfType<BTPlayer>().ToList();
            if (players.Count < 2) return null;

            // Calculate average level and level range
            int minLevel = groupQuestLevel;
            int maxLevel = groupQuestLevel + 1; //move to serverprop

            // Use the leader's location as reference point
            var leader = group.Leader as BTPlayer;
            if (leader == null) return null;

            // Find suitable monsters in the area
            var suitableMonsters = FindSuitableMonstersNearby(leader, minLevel, maxLevel);
          
            if (suitableMonsters.Count == 0) return null;

            var objectives = new List<GroupQuestObjective>();

            // Group monsters by body type
           /* var monstersByBodyType = suitableMonsters
                .Where(m => !m.IsNamed) // Only regular mobs for type-based objectives
                .GroupBy(m => GetCreatureTypeNames(m))
                .Where(g => g.Count() >= 10) 
                .ToList();*/

            Dictionary<string, List<GameNPC>> monstersByBodyType = new Dictionary<string, List<GameNPC>>();
            foreach (GameNPC npc in suitableMonsters)
            {
                var npcTypeNames = GetCreatureTypeNames(npc);
                if (npcTypeNames.Count == 0) continue;
                string type = npcTypeNames[0];
                if (type == "none") continue;
                if (!monstersByBodyType.ContainsKey(type))
                {
                    monstersByBodyType[type] = new List<GameNPC>();
                }
                monstersByBodyType[type].Add(npc);
                /*
                foreach (var type in npcTypeNames)
                {
                    if (!monstersByBodyType.ContainsKey(type))
                    {
                        monstersByBodyType[type] = new List<GameNPC>();
                    }
                    monstersByBodyType[type].Add(npc);
                }*/

            }
            monstersByBodyType = monstersByBodyType.Where(a => a.Value.Count >= 10).ToDictionary(a => a.Key, a => a.Value);



            // Generate 1-3 objectives based on group size
            int objectiveCount = 1;// Math.Min(3, Math.Max(1, group.MemberCount / 2));

            // Create type-based objectives
            var usedTypes = new HashSet<string>();
            for (int i = 0; i < objectiveCount && i < monstersByBodyType.Count; i++)
            {
                var killCount = CalculateKillCount(group.MemberCount, false);
                var availableTypes = monstersByBodyType.Where(g => !usedTypes.Contains(g.Key) && g.Value.Count >= killCount / 4).ToList();
                if (availableTypes.Count == 0) break;

                var selectedType = availableTypes[Util.Random(availableTypes.Count - 1)];
                
                // Calculate level range for this creature type
                var creaturesOfType = selectedType.Value.ToList();
                int typeMinLevel = creaturesOfType.Min(c => c.Level);
                int typeMaxLevel = creaturesOfType.Max(c => c.Level);
                
                objectives.Add(new GroupQuestObjective
                {
                    MobType = selectedType.Key.ToLower(), 
                    TargetCount = killCount,
                    CurrentCount = 0,
                    MinLevel = Math.Max(1, typeMinLevel - 2),
                    MaxLevel = typeMaxLevel + 2,
                    IsNamed = false,
                    IsCreatureType = true, // New flag to indicate this is a creature type objective,
                    Creatures = creaturesOfType,
                    MinColor = conThreshold
                });
                
                usedTypes.Add(selectedType.Key);
            }

            /*
            // If we have room and there are named mobs, add one named objective
            if (objectives.Count < objectiveCount)
            {
                var namedMobs = suitableMonsters.Where(m => m.IsNamed).ToList();
                if (namedMobs.Count > 0)
                {
                    var selectedNamed = namedMobs[Util.Random(namedMobs.Count - 1)];
                    var killCount = CalculateKillCount(group.MemberCount, true);
                    
                    objectives.Add(new GroupQuestObjective
                    {
                        MobName = selectedNamed.Name,
                        TargetCount = killCount,
                        CurrentCount = 0,
                        MinLevel = Math.Max(1, selectedNamed.Level - 1),
                        MaxLevel = selectedNamed.Level + 1,
                        IsNamed = true,
                        IsCreatureType = false
                    });
                    
                }
            }*/

            return objectives.FirstOrDefault();
        }

        /// <summary>
        /// Get a friendly creature type name based on body type
        /// </summary>
        public static List<string> GetCreatureTypeNames(GameNPC mob)
        { 
            if (mob == null)
                return new List<string>();

            List<string> names = new List<string>()
            {
            };

            _creatureTypeRules.AddMatches(mob, names);

            if (names.Count > 0)
                return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            string bodyType = ((NpcTemplateMgr.eBodyType)mob.BodyType).ToString().ToLower();
            if (mob.Name.StartsWith("tomte"))
            {
                names.Add("tomte");
            }
            if (mob.Name.Contains("goblin") || mob.Model == 579)
            {
                names.Add("goblin");
            }
            if (mob.Name.Contains("bandit"))
            {
                names.Add("bandit");
            }
            if (mob.Name.Contains("zombie"))
            {
                names.Add("zombie");
            }
            if (mob.Name.Contains("troll"))
            {
                names.Add("troll");
            }
            if (mob.Name.Contains(" lich"))
            {
                names.Add("lich");
            }
            if (mob.Name.Contains("skeleton") || mob.Name.Contains("skeletal"))
            {
                names.Add("skeleton");
            }
            if (mob.Name.Contains(" frog"))
            {
                names.Add("frog");
            }
            if (mob.Name.Contains(" beetle"))
            {
                names.Add("beetle");
            }
            if (mob.Name.Contains(" sprite"))
            {
                names.Add("sprite");
            }
            if (mob.Name.Contains(" initiate"))
            {
                names.Add("initiate");
            }
            if (mob.Name.Contains(" fanatic"))
            {
                names.Add("fanatic");
            }
            if (mob.Name.Contains(" spider"))
            {
                names.Add("spider");
            }
            if (mob.Name.Contains(" telamon") || mob.Name.Contains("telamon "))
            {
                names.Add("telamon");
            }
            if (mob.Name.Contains(" necyomancer"))
            {
                names.Add("necyomancer");
            }
            if (mob.Name.Contains("svartalf"))
            {
                names.Add("svartalf");
            }
            if (mob.Name.Contains("arachite") || mob.Model == 405 || mob.Model == 406)
            {
                names.Add("arachite");
            }
            if (mob.Name.Contains("leprechaun"))
            {
                names.Add("leprechaun");
            }
            if (mob.Name.Contains("wolf"))
            {
                names.Add("wolve");
            }
            if (mob.Name.Contains("boar"))
            {
                names.Add("boar");
            }
            if (mob.Name.Contains("hound") || mob.Name.Contains(" dog") || mob.Name.Contains("dog "))
            {
                names.Add("hound");
            }
            if (mob.Flags.HasFlag(GameNPC.eFlags.GHOST))
            {
                names.Add("ghost");
            }
            if (mob.Flags.HasFlag(GameNPC.eFlags.FLYING) || mob.Model == 644)
            {
                names.Add("flying creature");
            }
            switch (mob.Model)
            {
                case 110:
                    names.Add("zombie");
                    break;
                case 24:
                    names.Add("skeleton");
                    break;
                case 587:
                    names.Add("ant");
                    break;
                case 577:
                case 470:
                case 591:
                    names.Add("crab");
                    break;
                case 105:
                    names.Add("lizard");
                    break;
                case 657:
                    names.Add("fiend");
                    break;
                case 567:
                case 568:
                    names.Add("rat");
                    break;
                case 1704:
                case 98:
                    names.Add("tree");
                    break;
                case 25:
                    names.Add("skeleton");
                    break;
                case 135:
                    names.Add("lynx");
                    break;
                case 465:
                case 134:
                case 100:
                    names.Add("cat");
                    break;
                case 626:
                    names.Add("hound");
                    break;
                case 117:
                case 59:
                case 641:
                    names.Add("spider");
                    break;
                case 441:
                    names.Add("ghost");
                    break;
                case 101:
                case 569:
                case 96:
                    names.Add("bear");
                    break;
                case 29:
                case 30:
                    names.Add("snake");
                    break;
                case 391:
                    names.Add("vendo");
                    break;
                case 99:
                    names.Add("boar");
                    break;
                case 966:
                    names.Add("wisp");
                    break;
                case 913:
                    names.Add("cloud");
                    break;
                case 47:
                    names.Add("wolve");
                    break;
                case 2039:
                case 603:
                    names.Add("fairie");
                    break;
                case 103:
                    names.Add("pig");
                    break;
                case 2171:
                    names.Add("worm");
                    break;
                case 318:
                    names.Add("leprechaun");
                    break;
            }
           
            if (mob.BodyType > 0)
            {
                names.Add(bodyType);
            }
            return names;
            /*
            if (mob.Name.StartsWith("tomte"))
            {
                return "tomte";
            }
            if (mob.Name.Contains("goblin"))
            {
                return "goblin";
            }
            if (mob.Name.Contains("hound"))
            {
                return "goblin";
            }
            switch (mob.Model)
            {
                case 117:
                    return "spider";
                case 441:
                    return "ghost";
                case 101:
                case 569:
                case 96:
                    return "bear";
                case 29:
                    return "snake";
                case 391:
                    return "vendo";
                case 99:
                    return "boar";
                case 966:
                    return "wisp";
            }
            return "";*/
        }

        private sealed class CreatureTypeRuleCache
        {
            public static readonly CreatureTypeRuleCache Empty = new CreatureTypeRuleCache(
                Array.Empty<CreatureTypeTextRule>(),
                Array.Empty<CreatureTypeTextRule>(),
                new ConcurrentDictionary<ushort, string[]>(),
                new ConcurrentDictionary<uint, string[]>(),
                new ConcurrentDictionary<ushort, string[]>(),
                0);

            private readonly CreatureTypeTextRule[] _nameContainsRules;
            private readonly CreatureTypeTextRule[] _nameStartsWithRules;
            private readonly ConcurrentDictionary<ushort, string[]> _modelEqualsRules;
            private readonly ConcurrentDictionary<uint, string[]> _flagHasRules;
            private readonly ConcurrentDictionary<ushort, string[]> _bodyTypeEqualsRules;

            public int RuleCount { get; }

            private CreatureTypeRuleCache(
                CreatureTypeTextRule[] nameContainsRules,
                CreatureTypeTextRule[] nameStartsWithRules,
                ConcurrentDictionary<ushort, string[]> modelEqualsRules,
                ConcurrentDictionary<uint, string[]> flagHasRules,
                ConcurrentDictionary<ushort, string[]> bodyTypeEqualsRules,
                int ruleCount)
            {
                _nameContainsRules = nameContainsRules;
                _nameStartsWithRules = nameStartsWithRules;
                _modelEqualsRules = modelEqualsRules;
                _flagHasRules = flagHasRules;
                _bodyTypeEqualsRules = bodyTypeEqualsRules;
                RuleCount = ruleCount;
            }

            public static CreatureTypeRuleCache Build(IList<DbMobCreatureTypeRule> rules)
            {
                if (rules == null || rules.Count == 0)
                    return Empty;

                var validRules = rules
                    .Where(rule => rule.Enabled)
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.CreatureType))
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.MatchField))
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.MatchOperator))
                    .Where(rule => !string.IsNullOrWhiteSpace(rule.MatchValue))
                    .OrderBy(rule => rule.Priority)
                    .ThenBy(rule => rule.CreatureType)
                    .ToList();

                var nameContainsRules = new List<CreatureTypeTextRule>();
                var nameStartsWithRules = new List<CreatureTypeTextRule>();
                var modelEquals = new Dictionary<ushort, List<string>>();
                var flagHas = new Dictionary<uint, List<string>>();
                var bodyTypeEquals = new Dictionary<ushort, List<string>>();

                foreach (DbMobCreatureTypeRule rule in validRules)
                {
                    string field = rule.MatchField.Trim();
                    string op = rule.MatchOperator.Trim();
                    string value = rule.MatchValue.Trim();
                    string creatureType = rule.CreatureType.Trim().ToLowerInvariant();

                    if (field.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("Contains", StringComparison.OrdinalIgnoreCase))
                    {
                        nameContainsRules.Add(new CreatureTypeTextRule(value.ToLowerInvariant(), creatureType));
                        continue;
                    }

                    if (field.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("StartsWith", StringComparison.OrdinalIgnoreCase))
                    {
                        nameStartsWithRules.Add(new CreatureTypeTextRule(value.ToLowerInvariant(), creatureType));
                        continue;
                    }

                    if (field.Equals("Model", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("Equals", StringComparison.OrdinalIgnoreCase) &&
                        ushort.TryParse(value, out ushort model))
                    {
                        AddDictionaryValue(modelEquals, model, creatureType);
                        continue;
                    }

                    if (field.Equals("Flags", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("HasFlag", StringComparison.OrdinalIgnoreCase) &&
                        TryParseNpcFlag(value, out uint flag))
                    {
                        AddDictionaryValue(flagHas, flag, creatureType);
                        continue;
                    }

                    if (field.Equals("BodyType", StringComparison.OrdinalIgnoreCase) &&
                        op.Equals("Equals", StringComparison.OrdinalIgnoreCase) &&
                        TryParseBodyType(value, out ushort bodyType))
                    {
                        AddDictionaryValue(bodyTypeEquals, bodyType, creatureType);
                    }
                }

                return new CreatureTypeRuleCache(
                    nameContainsRules.ToArray(),
                    nameStartsWithRules.ToArray(),
                    ToConcurrentDictionary(modelEquals),
                    ToConcurrentDictionary(flagHas),
                    ToConcurrentDictionary(bodyTypeEquals),
                    validRules.Count);
            }

            public void AddMatches(GameNPC mob, List<string> names)
            {
                string name = mob.Name?.ToLowerInvariant() ?? string.Empty;

                foreach (CreatureTypeTextRule rule in _nameStartsWithRules)
                {
                    if (name.StartsWith(rule.MatchValue))
                        names.Add(rule.CreatureType);
                }

                foreach (CreatureTypeTextRule rule in _nameContainsRules)
                {
                    if (name.Contains(rule.MatchValue))
                        names.Add(rule.CreatureType);
                }

                if (_modelEqualsRules.TryGetValue(mob.Model, out string[] modelTypes))
                    names.AddRange(modelTypes);

                uint flags = (uint)mob.Flags;
                foreach (KeyValuePair<uint, string[]> rule in _flagHasRules)
                {
                    if ((flags & rule.Key) == rule.Key)
                        names.AddRange(rule.Value);
                }

                if (_bodyTypeEqualsRules.TryGetValue(mob.BodyType, out string[] bodyTypes))
                    names.AddRange(bodyTypes);
            }

            private static void AddDictionaryValue<TKey>(Dictionary<TKey, List<string>> dictionary, TKey key, string value)
            {
                if (!dictionary.TryGetValue(key, out List<string> values))
                {
                    values = new List<string>();
                    dictionary[key] = values;
                }

                if (!values.Contains(value, StringComparer.OrdinalIgnoreCase))
                    values.Add(value);
            }

            private static ConcurrentDictionary<TKey, string[]> ToConcurrentDictionary<TKey>(Dictionary<TKey, List<string>> source)
            {
                return new ConcurrentDictionary<TKey, string[]>(
                    source.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()));
            }

            private static bool TryParseNpcFlag(string value, out uint flag)
            {
                if (uint.TryParse(value, out flag))
                    return true;

                if (Enum.TryParse(value, true, out GameNPC.eFlags parsedFlag))
                {
                    flag = (uint)parsedFlag;
                    return true;
                }

                flag = 0;
                return false;
            }

            private static bool TryParseBodyType(string value, out ushort bodyType)
            {
                if (ushort.TryParse(value, out bodyType))
                    return true;

                if (Enum.TryParse(value, true, out NpcTemplateMgr.eBodyType parsedBodyType))
                {
                    bodyType = (ushort)parsedBodyType;
                    return true;
                }

                bodyType = 0;
                return false;
            }
        }

        private readonly struct CreatureTypeTextRule
        {
            public CreatureTypeTextRule(string matchValue, string creatureType)
            {
                MatchValue = matchValue;
                CreatureType = creatureType;
            }

            public string MatchValue { get; }
            public string CreatureType { get; }
        }

        /// <summary>
        /// Find suitable monsters near the given player
        /// </summary>
        private static List<GameNPC> FindSuitableMonstersNearby(BTPlayer player, int minGroupLevel, int maxGroupLevel)
        {
            if (player?.CurrentRegion == null) return new List<GameNPC>();

            List<GameNPC> npcsNearby = new List<GameNPC>();
            int minNpcs = 60;
            for (int radius = 15000; radius <= 60000; radius += 15000)
            {
                // Get NPCs in a large radius around the player
                npcsNearby = player.GetNPCsInRadius(radius)
                    .Where(npc => IsValidQuestTarget(player, npc, minGroupLevel, maxGroupLevel))
                    .ToList();

                if (npcsNearby.Count > minNpcs) break;
            }

            if (npcsNearby.Count < minNpcs)
            {
                for (int radius = 15000; radius <= 60000; radius += 15000)
                {
                    // Get NPCs in a large radius around the player
                    npcsNearby = player.GetNPCsInRadius(radius)
                        .Where(npc => IsValidQuestTarget(player, npc, minGroupLevel, maxGroupLevel + 3))
                        .ToList();

                    if (npcsNearby.Count > minNpcs) break;
                }
            }

            
           // npcsNearby.Clear();

            return npcsNearby;
        }

        /// <summary>
        /// Check if an NPC is a valid quest target
        /// </summary>
        private static bool IsValidQuestTarget(BTPlayer player, GameNPC npc, int minGroupLevel, int maxGroupLevel)
        {
            if (npc == null) return false;

            // Skip special NPCs
            if (npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET)) return false;
            if (npc.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME)) return false;
            if (npc is GameGuard || npc is GameMerchant || npc is GameTrainer) return false;
            if (npc is BattleGuardianNPC || npc is NPCArea || npc is ZonePointTarget) return false;

            // Skip pets and controlled NPCs
            if (npc.Brain is DOL.AI.Brain.IControlledBrain) return false;

            // Check level appropriateness (within 5 levels of group range)
            // int levelDiff = Math.Min(Math.Abs(npc.Level - minGroupLevel), Math.Abs(npc.Level - maxGroupLevel));
            //if (levelDiff > 5) return false;

            if (npc.Level < minGroupLevel || npc.Level > maxGroupLevel) return false;

            // Must be attackable
            if (!GameServer.ServerRules.IsAllowedToAttack(player, npc, true)) return false;

            return true;
        }

        /// <summary>
        /// Calculate how many kills are needed based on group size and mob type
        /// </summary>
        private static int CalculateKillCount(int groupSize, bool isNamed)
        {
            if (isNamed)
            {
                // Named mobs: 1-3 kills depending on group size
                return 1;// Math.Min(3, Math.Max(1, groupSize / 2));
            }
            else
            {
                // Regular mobs: scale with group size
                return DOL.GS.ServerProperties.Properties.GROUP_TASK_QUEST_MOB_COUNT;// groupSize * DOL.GS.ServerProperties.Properties.GROUP_TASK_QUEST_MOB_COUNT_MULT;// Math.Min(100, Math.Max(10, groupSize * 8));
            }
        }

        /// <summary>
        /// Create a group quest instance
        /// </summary>
        private static GroupTaskQuest CreateGroupQuestInstance(Group group, GroupQuestObjective objective)
        {
            try
            {
                // Get the base quest from database
                var baseQuest = GameObject.DataQuestCache.OfType<GroupTaskQuest>().FirstOrDefault();
                if (baseQuest == null)
                {
                    log.Error("GroupTaskQuest not found in cache");
                    return null;
                }

                // Create character quest record for tracking
                var charQuest = new DbCharacterXRewardQuest
                {
                    Character_ID = group.Leader.InternalID,
                    DataQuestID = GroupTaskQuest.GROUP_TASK_QUEST_ID,
                    Step = 1,
                    Count = 0
                };

                // Create the quest instance
                var groupQuest = new GroupTaskQuest(group.Leader, charQuest, baseQuest)
                {
                    Objective = objective,
                    AssociatedGroup = group,
                    CreatedAt = DateTime.UtcNow
                };
                if (objective != null && groupQuest.CurrentGoal != null && objective.Creatures.Count > 0)
                {
                    if (groupQuest.CurrentGoal is Step_GroupTaskObjectives groupTaskStep)
                    {
                        groupTaskStep.Objective = objective;
                        groupTaskStep.Target = objective.TargetCount;
                    }

                    GameNPC creature = objective.Creatures[0];
                    groupQuest.CurrentGoal.XOffset = creature.X - creature.CurrentZone.XOffset;
                    groupQuest.CurrentGoal.YOffset = creature.Y - creature.CurrentZone.YOffset;
                    groupQuest.CurrentGoal.ZoneID = creature.CurrentZone.ID;


                    groupQuest.Markers = objective.Creatures.Where(a => a.CurrentZone != null).Select(npc => new BTUIMapMarker()
                    {
                        id = $"quest_step_goal_{groupQuest.CurrentGoal.ID}",
                        name = $"{groupQuest.CurrentGoal.Description}",
                        type = EMapMarkerType.QuestStepGoal.GetStringValue(),
                        x = npc.X - (npc.CurrentZone.XOffset),
                        y = npc.Y - (npc.CurrentZone.YOffset),
                        z = npc.Z,
                        zoneId = npc.CurrentZone.ID,
                        objectId = npc.InternalID
                    }).ToList();
                }

                    return groupQuest;
            }
            catch (Exception ex)
            {
                log.Error($"Error creating group quest instance: {ex.Message}", ex);
                return null;
            }
        }

        /// <summary>
        /// Add quest to a player
        /// </summary>
        private static void AddPlayerToGroupTaskQuest(Group group, BTPlayer player, GroupTaskQuest quest)
        {
            if (player == null || group.GroupTaskQuest == null) return;
            if (!IsEnabledForPlayer(group)) return;


            try
            {
                // Create character quest record for this player
                var charQuest = new DbCharacterXRewardQuest
                {
                    Character_ID = player.InternalID,
                    DataQuestID = GroupTaskQuest.GROUP_TASK_QUEST_ID,
                    Step = 1,
                    Count = 0
                };

                foreach (var existingQuest in player.QuestList.Keys)
                {
                    if (existingQuest is GroupTaskQuest gtq)
                    {
                        gtq.AbortQuest();
                    }
                }

                // Create the quest instance for this player
                var playerQuest = new GroupTaskQuest(player, charQuest, quest)
                {
                    AssociatedGroup = group.GroupTaskQuest.AssociatedGroup,
                    Objective = quest.Objective,
                    CreatedAt = group.GroupTaskQuest.CreatedAt
                };
                (playerQuest.CurrentGoal as Step_GroupTaskObjectives).Objective = group.GroupTaskQuest.Objective;
                playerQuest.CurrentGoal.XOffset = quest.CurrentGoal.XOffset;
                playerQuest.CurrentGoal.YOffset = quest.CurrentGoal.YOffset;
                playerQuest.CurrentGoal.ZoneID = quest.CurrentGoal.ZoneID;
                playerQuest.CurrentGoal.Target = group.GroupTaskQuest.Objective.TargetCount;
                playerQuest.Markers = quest.Markers;


                player.AddQuest(playerQuest);
                player.OnQuestsChanged();
                player.WebSocket.SendRefetchQuests();

                player.Out.SendQuestListUpdate();

                // Send notification
                player.Out.SendMessage($"Group quest assigned! Objectives: {group.GroupTaskQuest.Objective.Description}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            catch (Exception ex)
            {
                log.Error($"Error adding quest to player {player.Name}: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Remove a player from a group quest
        /// </summary>
        private static void RemovePlayerFromGroupTaskQuest(Group group, BTPlayer player)
        {
            if (!IsEnabledForPlayer(group)) return;
            if (player?.QuestList == null) return;

            // Remove any group task quests from the player
            var groupQuests = player.QuestList.Keys.OfType<GroupTaskQuest>().ToList();
            foreach (var quest in groupQuests)
            {
                quest.AbortQuest();
            }

            player.Out.SendQuestListUpdate();
            player.Out.SendMessage("You have left the group quest.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Remove group quest entirely
        /// </summary>
        private static void RemoveGroupTaskQuest(Group group)
        {
            if (group.GroupTaskQuest == null) return;

            // Remove quest from all remaining group members
            foreach (var player in group.GetPlayersInTheGroup())
            {
                if (player is BTPlayer btPlayer)
                {
                    RemovePlayerFromGroupTaskQuest(group, btPlayer);
                }
            }

            SetGroupTaskQuest(group, null);
            log.Info($"Removed group quest for disbanded/small group");
        }

        /*
        /// <summ
        /// ary>
        /// Reroll objectives for an existing group
        /// </summary>
        public static bool RerollGroupQuest(Group group)
        {
            if (group == null || group.MemberCount < 2) return false;

            try
            {
                // Generate new objectives
                var newObjective = GenerateObjectiveForGroup(group);
                if (newObjective == null) return false;

                // Update existing quest or create new one
                if (group.GroupTaskQuest != null)
                {
                    group.GroupTaskQuest.Objective = newObjective;
                    (group.GroupTaskQuest.CurrentGoal as Step_GroupTaskObjectives).Objective = newObjective;

                    // Update all group members
                    foreach (var player in group.GetPlayersInTheGroup())
                    {
                        if (player is BTPlayer btPlayer)
                        {
                            // Find and update the player's quest instance
                            var playerQuest = btPlayer.QuestList.Keys.FirstOrDefault(a => a is GroupTaskQuest) as GroupTaskQuest;


                            if (playerQuest != null)
                            {
                                playerQuest.Objective = newObjective;
                                (playerQuest.CurrentGoal as Step_GroupTaskObjectives).Objective = newObjective;
                                btPlayer.Out.SendQuestListUpdate();

                                btPlayer.Out.SendMessage($"Group objectives rerolled! New objectives: {playerQuest.Objective.Description}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            } else
                            {
                            }
                        }
                    }
                }
                else
                {
                    CreateGroupTaskQuest(group);
                }

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error rerolling group quest: {ex.Message}", ex);
                return false;
            }
        }*/

        /// <summary>
        /// Helper method to set the group's task quest (using reflection to access private field)
        /// </summary>
        private static void SetGroupTaskQuest(Group group, GroupTaskQuest quest)
        {
            if (!IsEnabledForPlayer(group)) return;
            group.GroupTaskQuest = quest;
            group.LastGotGroupTaskQuestTime = GameLoop.GameLoopTime;
        }
    }
}
