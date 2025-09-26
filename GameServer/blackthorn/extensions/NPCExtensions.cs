using System;
using Blackthorn.GS;
using DOL.Events;

namespace DOL.GS
{
    public static class NPCExtensions
    {
        public static bool OnDoAction(this GameNPC npc, EPlayerAction action, EventArgs eventArgs)
        {
            if (TriggerManager.Triggers == null)
                return false;

            bool anyTriggered = false;
            BTPlayer player = null;

            if (eventArgs is InteractWithEventArgs interactArgs)
                player = interactArgs.Source as BTPlayer;

            if (!TriggerManager.TryGetTriggers(ETriggerOwnerType.NPC, action, out var temp))
            {
                foreach (Trigger trigger in temp)
                {
                    if (trigger.DBTrigger.OwnerID == npc.InternalID)
                        anyTriggered |= trigger.TryTrigger(player, eventArgs);
                }
            }

            return anyTriggered;
        }
    }
}
