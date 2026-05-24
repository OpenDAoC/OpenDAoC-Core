using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS;

namespace Blackthorn.GS
{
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
            { EPlayerAction.BtTaskLootToggled, typeof(EventArgs) },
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

        static List<(EPlayerAction, MethodInfo)> PlayerDoActionFunctions = new List<(EPlayerAction, MethodInfo)>();

        public static bool TryStaticFunctions(EPlayerAction action, GameLiving living, EventArgs args)
        {
            object[] argsObj = new object[] { living, args };
            foreach (var item in PlayerDoActionFunctions)
            {
                if (item.Item2 == null) continue;
                if (item.Item1 != action) continue;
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
            foreach (DBTrigger dbTrigger in dbTriggers)
            {
                List<DBTriggerResult> results = dbTriggerResults.Where(a => a.TriggerID == dbTrigger.ObjectId).ToList();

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
                Console.WriteLine($"Cant add trigger, no type found {trigger.DBTrigger.ObjectId}");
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
