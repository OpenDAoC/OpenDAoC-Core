using DOL.Database;
using DOL.GS;
using System;

namespace DOL.Events
{
    /// <summary>
    /// Holds the arguments for the CollectFromStaticItem event of GamePlayer
    /// </summary>
    public class CollectFromStaticItemEventArgs : EventArgs
    {
        private GamePlayer m_player;
        private GameObject m_target;
        private DbItemTemplate m_item;

        /// <summary>
        /// Constructs a new CollectFromStaticItemEventArgs
        /// </summary>
        /// <param name="player">the player collecting the item</param>
        /// <param name="target">the static item being collected from</param>
        /// <param name="item">the item template being collected</param>
        public CollectFromStaticItemEventArgs(GamePlayer player, GameObject target, DbItemTemplate item)
        {
            m_player = player;
            m_target = target;
            m_item = item;
        }

        /// <summary>
        /// Gets the player collecting the item
        /// </summary>
        public GamePlayer Player
        {
            get { return m_player; }
        }

        /// <summary>
        /// Gets the static item being collected from
        /// </summary>
        public GameObject Target
        {
            get { return m_target; }
        }

        /// <summary>
        /// Gets the item template being collected
        /// </summary>
        public DbItemTemplate Item
        {
            get { return m_item; }
        }
    }
} 