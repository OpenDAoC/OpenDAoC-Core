using DOL.GS;
using System;

namespace Blackthorn.GS
{
    /// <summary>
    /// Event arguments for when a player enters an NPC area
    /// </summary>
    public class EnterNPCAreaEventArgs : EventArgs
    {
        /// <summary>
        /// The NPC area that was entered
        /// </summary>
        public NPCArea Area { get; private set; }

        /// <summary>
        /// Creates a new EnterNPCAreaEventArgs instance
        /// </summary>
        /// <param name="area">The NPC area that was entered</param>
        public EnterNPCAreaEventArgs(NPCArea area)
        {
            Area = area;
        }
    }
    
    /// <summary>
    /// Event arguments for when a player leaves an NPC area
    /// </summary>
    public class LeaveNPCAreaEventArgs : EventArgs
    {
        /// <summary>
        /// The NPC area that was left
        /// </summary>
        public NPCArea Area { get; private set; }

        /// <summary>
        /// Creates a new LeaveNPCAreaEventArgs instance
        /// </summary>
        /// <param name="area">The NPC area that was left</param>
        public LeaveNPCAreaEventArgs(NPCArea area)
        {
            Area = area;
        }
    }
}
