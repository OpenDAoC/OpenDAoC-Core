using System;
using DOL.Events;
using DOL.GS;

namespace DOL.Events
{
    /// <summary>
    /// Holds the arguments for the ChangeZone event
    /// </summary>
    public class ChangeZoneEventArgs : EventArgs
    {
        /// <summary>
        /// Constructs new ChangeZoneEventArgs
        /// </summary>
        /// <param name="player">The player changing zones</param>
        /// <param name="oldZone">The zone the player is leaving</param>
        /// <param name="newZone">The zone the player is entering</param>
        public ChangeZoneEventArgs(BTPlayer player, Zone oldZone, Zone newZone)
        {
            Player = player;
            OldZone = oldZone;
            NewZone = newZone;
        }

        /// <summary>
        /// The player changing zones
        /// </summary>
        public BTPlayer Player { get; }

        /// <summary>
        /// The zone the player is leaving
        /// </summary>
        public Zone OldZone { get; }

        /// <summary>
        /// The zone the player is entering
        /// </summary>
        public Zone NewZone { get; }
    }
}