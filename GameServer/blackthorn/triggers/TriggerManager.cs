using DOL.Database;
using DOL.Events;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class TriggerManager
    {
        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            Load();
        }

        public static HashSet<Trigger> Triggers
        {
            get;
            set;
        } = new HashSet<Trigger>();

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
            { EPlayerAction.KillMob, typeof(EnemyKilledEventArgs) }
        };
        public static void Load()
        {
            Triggers = new HashSet<Trigger>();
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
                Triggers.Add(trigger);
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
    }
}
