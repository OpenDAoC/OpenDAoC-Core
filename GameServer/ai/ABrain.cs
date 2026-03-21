using System;
using System.Text;
using DOL.Events;
using DOL.GS;
using static DOL.Database.DbArtifactBonus;

namespace DOL.AI
{
    /// <summary>
    /// This class is the base of all artificial intelligence in game objects
    /// </summary>
    public abstract class ABrain : IShardedServiceObject
    {
        public FSM FSM { get; set; }
        public virtual GameNPC Body { get; set; }
        public virtual int ThinkInterval { get; set; } = 2500;
        public long NextThinkTick { get; private set; }
        public bool IsActive => Body != null && Body.IsAlive && Body.ObjectState is GameObject.eObjectState.Active && Body.IsVisibleToPlayers;
        protected virtual int ThinkOffsetOnStart => Util.Random(750, 3000);

        // IServiceObject implementation.
        private readonly ShardedServiceObjectId _serviceObjectId = new(ServiceObjectType.Brain);
        public ServiceObjectId ServiceObjectId => _serviceObjectId;
        SchedulableServiceObjectId ISchedulableServiceObject.ServiceObjectId => _serviceObjectId;
        ShardedServiceObjectId IShardedServiceObject.ServiceObjectId => _serviceObjectId;

        /// <summary>
        /// Returns the string representation of the ABrain
        /// </summary>
        /// <returns></returns>
        public override string ToString()
        {
            return new StringBuilder()
                .Append("body name='").Append(Body==null?"(null)":Body.Name)
                .Append("' (id=").Append(Body==null?"(null)":Body.ObjectID.ToString())
                .Append("), active=").Append(IsActive)
                .Append(", ThinkInterval=").Append(ThinkInterval)
                .ToString();
        }

        public bool Schedule(long nextThinkTick)
        {
            if (!ServiceObjectStore.Schedule(this, nextThinkTick))
                return false;

            NextThinkTick = nextThinkTick;
            return true;
        }

        /// <summary>
        /// Starts the brain thinking
        /// </summary>
        /// <returns>true if started</returns>
        public virtual bool Start()
        {
            if (_serviceObjectId.IsRegistered)
                return false;

            // Offset the first think tick by a random amount so that not too many are grouped in one server tick.
            // We also delay the first think tick a bit because clients tend to send positive LoS checks when they shouldn't.
            return Schedule(GameLoop.GameLoopTime + ThinkOffsetOnStart);
        }

        /// <summary>
        /// Stops the brain thinking
        /// </summary>
        /// <returns>true if stopped</returns>
        public virtual bool Stop()
        {
            if (!ServiceObjectStore.Remove(this))
                return false;

            // Without `IsActive` check, charming a NPC that's returning to spawn would teleport it.
            if (!Body.IsNearSpawn && !IsActive)
                Body.MoveTo(Body.CurrentRegionID, Body.SpawnPoint.X, Body.SpawnPoint.Y, Body.SpawnPoint.Z, Body.SpawnHeading);

            Body.ClearObjectsInRadiusCache();
            FSM?.SetCurrentState(eFSMStateType.WAKING_UP);
            return true;
        }

        /// <summary>
        /// Stops the brain thinking, for use when being replaced by a new brain
        /// </summary>
        /// <returns>true if stopped</returns>
        public virtual bool Pause()
        {
            FSM?.SetCurrentState(eFSMStateType.IDLE);
            return ServiceObjectStore.Remove(this);
        }

        /// <summary>
        /// Receives all messages of the body
        /// </summary>
        /// <param name="e">The event received</param>
        /// <param name="sender">The event sender</param>
        /// <param name="args">The event arguments</param>
        public virtual void Notify(DOLEvent e, object sender, EventArgs args) { }

        /// <summary>
        /// This method is called whenever the brain does some thinking
        /// </summary>
        public abstract void Think();

        public abstract void KillFSM();
    }
}
