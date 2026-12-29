using System;

namespace DOL.GS
{
    /// <summary>
    /// GameServer Manager to Handle World Data and Region events for this GameServer.
    /// </summary>
    public sealed class WorldManager
    {
        /// <summary>
        /// Reference to the World Weather Manager
        /// </summary>
        public WeatherManager WeatherManager { get; }
        
        /// <summary>
        /// Create a new instance of <see cref="WorldManager"/>
        /// </summary>
        public WorldManager(GameServer GameServerInstance)
        {
            ArgumentNullException.ThrowIfNull(GameServerInstance);
            WeatherManager = new();
        }
    }
}
