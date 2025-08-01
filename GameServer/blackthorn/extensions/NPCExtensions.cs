using Blackthorn.GS;
using DOL.Events;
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
            bool anyTriggered = false;
            BTPlayer player = null;
            if (eventArgs is InteractWithEventArgs interactArgs)
            {
                player = interactArgs.Source as BTPlayer;
            }
            foreach (Trigger trigger in triggers)
            {
                bool result = trigger.TryTrigger(player, eventArgs);
                if (result)
                {
                    anyTriggered = true;
                }
            }
            return anyTriggered;

        }
    }
}
