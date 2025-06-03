using Blackthorn.GS;
using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
namespace DOL.GS
{
    public static class NPCExtensions
    {
        public static bool OnDoAction(this GameNPC npc, EPlayerAction action, EventArgs eventArgs)
        {
            if (TriggerManager.Triggers == null) return false;


            //  List<Trigger> triggers = TriggerManager.GetTriggers(ETriggerOwnerType.AllPlayers, action);
            //   triggers.AddRange(TriggerManager.GetTriggers(ETriggerOwnerType.QuestStep, action).Where(a => CurrentQuestStepIDs.Contains(a.OwnerIDInt)));
            List<Trigger> triggers = TriggerManager.GetTriggers(ETriggerOwnerType.NPC, action).Where(a => a.DBTrigger.OwnerID == npc.InternalID).ToList();
            Console.WriteLine($"{npc.Name} has {triggers.Count} triggers");
            bool anyTriggered = false;
            foreach (Trigger trigger in triggers)
            {
                bool result = trigger.TryTrigger(null, eventArgs);
                if (result)
                {
                    anyTriggered = true;
                }
            }
            return anyTriggered;

        }
    }
}
