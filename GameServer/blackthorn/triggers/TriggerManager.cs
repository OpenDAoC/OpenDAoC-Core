using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class TriggerManager
    {
        public static bool Loaded = false;

        static TriggerManager()
        {

            Load();
            Loaded = true;
        }
         

        public static HashSet<Trigger> Triggersdeprec
        {
            get;
            set;
        } = new HashSet<Trigger>();
         
        public static Dictionary<ETriggerOwnerType, Dictionary<EPlayerAction, List<Trigger>>> Triggers
        {
            get;
            set;
        } = new Dictionary<ETriggerOwnerType, Dictionary<EPlayerAction, List<Trigger>>>();

        public static Dictionary<EPlayerAction, Type> ACTIONxTYPE = new Dictionary<EPlayerAction, Type>
        {
            { EPlayerAction.UseAbility, typeof(UseAbilityEventArgs) },
            { EPlayerAction.LevelUp, typeof(LevelUpEventArgs) },
            { EPlayerAction.InteractWithNPC, typeof(InteractWithEventArgs) },
            { EPlayerAction.ChangeRegion, typeof(MoveToEventArgs) },
            { EPlayerAction.ChooseCraftSkill, typeof(ChooseCraftingSkillEventArgs) },
            { EPlayerAction.CraftItem, typeof(ChooseCraftingSkillEventArgs) }, // Correct this if needed
            { EPlayerAction.EnhanceItem, typeof(EnhanceEventArgs) },
            { EPlayerAction.ItemAdded, typeof(ItemAddedArgs) },
            { EPlayerAction.SalvageItem, typeof(SalvageEventArgs) },
            { EPlayerAction.UseCommand, typeof(ExecuteCommandEventArgs) },
            { EPlayerAction.UseItem, typeof(UseItemEventArgs) },
            { EPlayerAction.KillMob, typeof(EnemyKilledEventArgs) },
            { EPlayerAction.GiveItemToNPC, typeof(ReceiveItemEventArgs) },
            { EPlayerAction.WhisperToNPC, typeof(WhisperEventArgs) },
            { EPlayerAction.GiveItemToNPCAutoDestroy, typeof(ReceiveItemEventArgs) },
            { EPlayerAction.EnterNPCArea, typeof(EnterNPCAreaEventArgs) },
            { EPlayerAction.LeaveNPCArea, typeof(LeaveNPCAreaEventArgs) },
            { EPlayerAction.InteractWithObject, typeof(InteractEventArgs) },
            { EPlayerAction.LootItem, typeof(LootItemEventArgs) },
            { EPlayerAction.DamageEnemy, typeof(DamageEnemyEventArgs) },
            { EPlayerAction.GiveQuest, typeof(GiveQuestEventArgs) },
            { EPlayerAction.QuestStepFininshed, typeof(QuestStepFininshedEventArgs) },
            { EPlayerAction.BuyItemFromMerchant, typeof(BuyItemFromMerchantEventArgs) },
        };

        public static List<Trigger> GetTriggers(ETriggerOwnerType ownerType, EPlayerAction actionType)
        {
            if (!Triggers.ContainsKey(ownerType)) return new List<Trigger>();
            if (!Triggers[ownerType].ContainsKey(actionType)) return new List<Trigger>();
            return Triggers[ownerType][actionType];
        }
        public static void Load()
        {
            if (Loaded) return;
             
            Triggers = new Dictionary<ETriggerOwnerType, Dictionary<EPlayerAction, List<Trigger>>>();
            var dbTriggers = GameServer.Database.SelectAllObjects<DBTrigger>();
            var dbTriggerResults = GameServer.Database.SelectAllObjects<DBTriggerResult>();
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




        }
        public static ConcurrentDictionary<string, Trigger> IDXTrigger
        {
            get;
            set;
        } = new ConcurrentDictionary<string, Trigger>();
        public static void AddTrigger(Trigger trigger)
        {
            EPlayerAction action = BTUtils.PlayerActionFromString(trigger.DBTrigger.Type);
            if (action == EPlayerAction.None)
            {
                Console.WriteLine($"Cant add trigger, no type found {trigger.DBTrigger.ObjectId}");
                return;
            }
            
            ETriggerOwnerType triggerOwnerType = BTUtils.TriggerOwnerTypeFromString(trigger.DBTrigger.OwnerType);
            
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

            //only adding triggers w/ a dbtrigger might cause issues
            if (trigger.DBTrigger != null)
            {
                IDXTrigger.AddOrUpdate(trigger.DBTrigger.ObjectId, trigger, (key, oldValue) => trigger);
            }
        }
    }
}
