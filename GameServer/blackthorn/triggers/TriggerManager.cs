using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;

namespace Blackthorn.GS
{
    public readonly record struct TriggerPredicateMemoryStats(
        int TriggerCount,
        int PlayerPredicateSourceCount,
        int ActionPredicateSourceCount,
        int CompiledPlayerPredicateCount,
        int StaticActionPredicateCount,
        int DynamicActionPredicateCount,
        int PredicateAssemblyCount,
        long EstimatedSourceBytes);

    public class TriggerManager
    {
        public static bool Loaded = false;

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        ); 
         

        public static HashSet<Trigger> Triggersdeprec
        {
            get;
            set;
        } = new HashSet<Trigger>();

        public static Dictionary<ETriggerOwnerType, Dictionary<EPlayerAction, List<Trigger>>> Triggers
        {
            get;
            set;
        } = new Dictionary<ETriggerOwnerType, Dictionary<EPlayerAction, List<Trigger>>>()
        {
            { ETriggerOwnerType.QuestStep, new Dictionary<EPlayerAction, List<Trigger>>() }
        };

        public static Dictionary<EPlayerAction, Type> ACTIONxTYPE = new Dictionary<EPlayerAction, Type>
        {
            { EPlayerAction.UseAbility, typeof(UseAbilityEventArgs) },
            { EPlayerAction.LevelUp, typeof(LevelUpEventArgs) },
            { EPlayerAction.InteractWithNPC, typeof(InteractWithEventArgs) },
            { EPlayerAction.ChangeRegion, typeof(MoveToEventArgs) },
            { EPlayerAction.ChangeZone, typeof(ChangeZoneEventArgs) },
            { EPlayerAction.ChooseCraftSkill, typeof(ChooseCraftingSkillEventArgs) },
            { EPlayerAction.CraftItem, typeof(ChooseCraftingSkillEventArgs) }, // Correct this if needed
            { EPlayerAction.EnhanceItem, typeof(EnhanceEventArgs) },
            { EPlayerAction.ItemAdded, typeof(ItemAddedArgs) },
            { EPlayerAction.SalvageItem, typeof(SalvageEventArgs) },
            { EPlayerAction.UseCommand, typeof(ExecuteCommandEventArgs) },
            { EPlayerAction.UseItem, typeof(UseItemEventArgs) },
            { EPlayerAction.KillMob, typeof(EnemyKilledEventArgs) },
            { EPlayerAction.KillPlayer, typeof(EnemyKilledEventArgs) },
            { EPlayerAction.GiveItemToNPC, typeof(ReceiveItemEventArgs) },
            { EPlayerAction.WhisperToNPC, typeof(WhisperEventArgs) },
            { EPlayerAction.Say, typeof(SayEventArgs) },
            { EPlayerAction.GiveItemToNPCAutoDestroy, typeof(ReceiveItemEventArgs) },
            { EPlayerAction.EnterNPCArea, typeof(EnterNPCAreaEventArgs) },
            { EPlayerAction.LeaveNPCArea, typeof(LeaveNPCAreaEventArgs) },
            { EPlayerAction.InteractWithObject, typeof(InteractEventArgs) },
            { EPlayerAction.LootItem, typeof(LootItemEventArgs) },
            { EPlayerAction.DamageEnemy, typeof(DamageEnemyEventArgs) },
            { EPlayerAction.GiveQuest, typeof(GiveQuestEventArgs) },
            { EPlayerAction.QuestStepFininshed, typeof(QuestStepFininshedEventArgs) },
            { EPlayerAction.BuyItemFromMerchant, typeof(BuyItemFromMerchantEventArgs) },
            { EPlayerAction.PlayerDeath, typeof(PlayerDeathEventArgs) },
            { EPlayerAction.GroupLeaderKillMob, typeof(EnemyKilledEventArgs) },
            { EPlayerAction.ConfigureBackupStyle, typeof(EventArgs) },
            { EPlayerAction.BtTaskCompleted, typeof(BtTaskEventArgs) },
            { EPlayerAction.CaptureScoutCamp, typeof(ScoutCampCapturedEventArgs) },
            { EPlayerAction.CaptureKeep, typeof(KeepCapturedEventArgs) },
        };

        public static bool TryGetTriggers(ETriggerOwnerType ownerType, EPlayerAction actionType, out List<Trigger> triggers)
        {
            triggers = null; 
            if (!Triggers.TryGetValue(ownerType, out var dict))
                return false;

            if (!dict.TryGetValue(actionType, out var list))
                return false;

            triggers = list;
            return true;
        }

        public static TriggerPredicateMemoryStats GetPredicateMemoryStats()
        {
            HashSet<Trigger> uniqueTriggers = new(ReferenceEqualityComparer.Instance);

            lock (_addTriggerLock)
            {
                foreach (Dictionary<EPlayerAction, List<Trigger>> ownerActions in Triggers.Values)
                {
                    foreach (List<Trigger> actionTriggers in ownerActions.Values)
                    {
                        foreach (Trigger trigger in actionTriggers)
                        {
                            if (trigger != null)
                                uniqueTriggers.Add(trigger);
                        }
                    }
                }

                foreach (Trigger trigger in IDXTrigger.Values)
                {
                    if (trigger != null)
                        uniqueTriggers.Add(trigger);
                }
            }

            foreach (RewardQuestTemplate questTemplate in GameObject.DataQuestCache)
                AddQuestTriggers(questTemplate, uniqueTriggers);

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                foreach (PlayerRewardQuestProgress quest in player.GetActiveQuests<PlayerRewardQuestProgress>())
                    AddQuestTriggers(quest, uniqueTriggers);
            }

            HashSet<string> predicateSources = new(ReferenceEqualityComparer.Instance);
            HashSet<Assembly> predicateAssemblies = new(ReferenceEqualityComparer.Instance);
            int playerPredicateSourceCount = 0;
            int actionPredicateSourceCount = 0;
            int compiledPlayerPredicateCount = 0;
            int staticActionPredicateCount = 0;
            int dynamicActionPredicateCount = 0;

            foreach (Trigger trigger in uniqueTriggers)
            {
                string playerSource = trigger.DBTrigger?.PlayerPredicate;
                if (!string.IsNullOrEmpty(playerSource))
                {
                    playerPredicateSourceCount++;
                    predicateSources.Add(playerSource);
                }

                string actionSource = trigger.DBTrigger?.CustomActionPredicate;
                if (!string.IsNullOrEmpty(actionSource))
                {
                    actionPredicateSourceCount++;
                    predicateSources.Add(actionSource);
                }

                if (trigger.PlayerPredicate != null)
                {
                    compiledPlayerPredicateCount++;
                    predicateAssemblies.Add(trigger.PlayerPredicate.Method.Module.Assembly);
                }

                if (trigger.UsesStaticActionPredicate)
                {
                    staticActionPredicateCount++;
                }
                else if (trigger.UsesDynamicActionPredicate && trigger.ActionPredicate != null)
                {
                    dynamicActionPredicateCount++;
                    predicateAssemblies.Add(trigger.ActionPredicate.Method.Module.Assembly);
                }
            }

            long estimatedSourceBytes = 0;
            foreach (string source in predicateSources)
                estimatedSourceBytes += EstimateStringBytes(source);

            return new TriggerPredicateMemoryStats(
                uniqueTriggers.Count,
                playerPredicateSourceCount,
                actionPredicateSourceCount,
                compiledPlayerPredicateCount,
                staticActionPredicateCount,
                dynamicActionPredicateCount,
                predicateAssemblies.Count,
                estimatedSourceBytes);
        }

        private static void AddQuestTriggers(RewardQuestBase quest, HashSet<Trigger> destination)
        {
            if (quest?.Goals == null)
                return;

            foreach (DQRQuestGoal goal in quest.Goals)
            {
                if (goal?.Triggers == null)
                    continue;

                foreach (Trigger trigger in goal.Triggers)
                {
                    if (trigger != null)
                        destination.Add(trigger);
                }
            }
        }

        private static long EstimateStringBytes(string value)
        {
            const long StringObjectBytes = 24;
            long bytes = StringObjectBytes + ((long)value.Length + 1) * sizeof(char);
            return (bytes + 7) & ~7L;
        }

        static List<(EPlayerAction, MethodInfo)> PlayerDoActionFunctions = new List<(EPlayerAction, MethodInfo)>();

        public static bool HasStaticFunctions(EPlayerAction action)
        {
            foreach (var item in PlayerDoActionFunctions)
            {
                if (item.Item2 != null && item.Item1 == action)
                    return true;
            }

            return false;
        }

        public static bool TryStaticFunctions(EPlayerAction action, GameLiving living, EventArgs args)
        {
            object[] argsObj = null;
            foreach (var item in PlayerDoActionFunctions)
            {
                if (item.Item2 == null) continue;
                if (item.Item1 != action) continue;
                argsObj ??= new object[] { living, args };
                Stopwatch watch = Stopwatch.StartNew();
                try
                {
                    item.Item2.Invoke(null, argsObj);
                }
                catch (Exception ex)
                {
                    log.Error($"TryStaticFunctions invoke failed - {ex.Message}");
                }
                watch.Stop();
            }
            return true;
        }
        public static bool Load()
        {
            if (Loaded) return true;
            log.Info($"TriggerManager loading");

            // You can filter to only your game assemblies if needed
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            PlayerDoActionFunctions = new List<(EPlayerAction, MethodInfo)>();
            foreach (var assembly in assemblies)
            {
                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(t => t != null).ToArray();
                }

                foreach (var type in types)
                {
                    var staticMethods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

                    foreach (var method in staticMethods)
                    {
                        var attr = (OnPlayerActionAttribute)method
                        .GetCustomAttributes(typeof(OnPlayerActionAttribute), false)
                        .FirstOrDefault();
                        if (attr !=null)
                        {
                            PlayerDoActionFunctions.Add((attr.Action, method));
                        }
                    }
                }
            }
            log.Info($"TriggerManager loaded assemblies");


            Triggers = new Dictionary<ETriggerOwnerType, Dictionary<EPlayerAction, List<Trigger>>>()
            {
                {  ETriggerOwnerType.QuestStep, new Dictionary<EPlayerAction, List<Trigger>>() }
            };
            log.Info($"TriggerManager loading dbtriggers/dbtriggerresults");
            var dbTriggers = GameServer.Database.SelectAllObjects<DBTrigger>();
            var dbTriggerResults = GameServer.Database.SelectAllObjects<DBTriggerResult>();
            log.Info($"TriggerManager dbstuff loaded");
            ILookup<string, DBTriggerResult> resultsByTriggerId = dbTriggerResults
                .Where(a => a.TriggerID != null)
                .ToLookup(a => a.TriggerID);
            foreach (DBTrigger dbTrigger in dbTriggers)
            {
                List<DBTriggerResult> results = dbTrigger.ObjectId == null
                    ? new List<DBTriggerResult>()
                    : resultsByTriggerId[dbTrigger.ObjectId].ToList();

                /*
                
                Type genericType = typeof(Trigger<>);
                Type[] typeArgs = { ACTIONxTYPE[BTUtils.PlayerActionFromString(dbTrigger.Type)] };
                Type closedGenericType = genericType.MakeGenericType(typeArgs);
                var trigger = Activator.CreateInstance(closedGenericType) as Trigger<ge>;
                */
                Trigger trigger = new Trigger(dbTrigger, results);
                trigger.Load();
                AddTrigger(trigger);

                /*

                EPlayerAction action = BTUtils.PlayerActionFromString(dbTrigger.Type);
                switch (action)
                {
                    case EPlayerAction.UseItem:
                        Triggers.Add(new Trigger<UseItemEventArgs>(dbTrigger, results) as Trigger<object>);
                        break;
                }
                 
                Trigger<UseItemEventArgs> trigger = new Trigger<UseItemEventArgs>(dbTrigger, results);*/

            }

            log.Info($"TriggerManager returning true");

            return true;

        }
        public static ConcurrentDictionary<string, Trigger> IDXTrigger
        {
            get;
            set;
        } = new ConcurrentDictionary<string, Trigger>();

        private static readonly object _addTriggerLock = new object();

        public static void AddTrigger(Trigger trigger)
        {
            EPlayerAction action = BTUtils.PlayerActionFromString(trigger.DBTrigger.Type);
            if (action == EPlayerAction.None)
            {
                return;
            }

            ETriggerOwnerType triggerOwnerType = BTUtils.TriggerOwnerTypeFromString(trigger.DBTrigger.OwnerType);

            lock (_addTriggerLock)
            {
                // Get or create the owner type dictionary
                if (!Triggers.TryGetValue(triggerOwnerType, out var ownerActions))
                {
                    ownerActions = new Dictionary<EPlayerAction, List<Trigger>>();
                    Triggers[triggerOwnerType] = ownerActions;
                }

                // Get or create the action list
                if (!ownerActions.TryGetValue(action, out var actionTriggers))
                {
                    actionTriggers = new List<Trigger>();
                    ownerActions[action] = actionTriggers;
                }
                actionTriggers.Add(trigger);
            }

            //only adding triggers w/ a dbtrigger might cause issues
            if (trigger.DBTrigger != null)
            {
                IDXTrigger.AddOrUpdate(trigger.DBTrigger.ObjectId, trigger, (key, oldValue) => trigger);
            }
        }

        public static void RemoveTriggers(Func<Trigger, bool> predicate)
        {
            if (predicate == null)
            {
                return;
            }

            lock (_addTriggerLock)
            {
                foreach (var ownerActions in Triggers.Values)
                {
                    foreach (var action in ownerActions.Keys.ToList())
                    {
                        ownerActions[action].RemoveAll(trigger => trigger == null || predicate(trigger));
                        if (ownerActions[action].Count == 0)
                        {
                            ownerActions.Remove(action);
                        }
                    }
                }

                foreach (var triggerEntry in IDXTrigger.ToArray())
                {
                    if (triggerEntry.Value == null || predicate(triggerEntry.Value))
                    {
                        IDXTrigger.TryRemove(triggerEntry.Key, out _);
                    }
                }
            }
        }
    }
}
