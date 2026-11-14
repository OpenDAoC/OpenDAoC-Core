using System.Numerics;
using System.Threading;

namespace DOL.GS
{
    public class MovementComponent : IServiceObject<MovementComponent>
    {
        private const int SUBZONE_RELOCATION_CHECK_INTERVAL = 2000; // Subzone update is forced by OnPositionUpdate, so this doesn't need to be very frequent.

        protected Vector3 _ownerPosition;
        private bool _relocationCheckPending;
        private long _nextRelocationCheckTick;
        private int _turningDisabledCount;

        public GameLiving Owner { get; }
        public ServiceObjectId ServiceObjectId { get; }
        public short CurrentSpeed { get; set; }
        public short MaxSpeedBase { get; set; } // Currently unused for players.
        public long LastMovementTick { get; private set; }
        public virtual short MaxSpeed => (short) Owner.GetModified(eProperty.MaxSpeed);
        public bool IsMoving => CurrentSpeed != 0;
        public bool IsTurningDisabled => Interlocked.CompareExchange(ref _turningDisabledCount, 0, 0) > 0 && !Owner.effectListComponent.ContainsEffectForEffectType(eEffect.SpeedOfSound);

        protected MovementComponent(GameLiving owner)
        {
            Owner = owner;
            ServiceObjectId = ServiceObjectFactory.CreateId(this);
        }

        public static MovementComponent Create(GameLiving living)
        {
            if (living is GameNPC npc)
                return new NpcMovementComponent(npc);
            else if (living is GamePlayer player)
                return new PlayerMovementComponent(player);
            else
                return new MovementComponent(living);
        }

        public virtual void Tick()
        {
            if (Owner.ObjectState is not GameObject.eObjectState.Active)
            {
                RemoveFromServiceObjectStore();
                return;
            }

            TickInternal();
        }

        public virtual void ForceUpdatePosition()
        {
            // Must be called every time the entity is teleported or moved by other means than this component.
            _ownerPosition = new(Owner.X, Owner.Y, Owner.Z);
        }

        /// <summary>Returns the movement position only while it agrees with the current logical position.</summary>
        internal bool TryGetPrecisePosition(out Vector3 position)
        {
            Vector3 cached = _ownerPosition;
            // Direct moves can precede ForceUpdatePosition. Never reuse fractions from
            // a stale location, non-finite packet, or overflowing integer conversion.
            if (float.IsFinite(cached.X) && float.IsFinite(cached.Y) && float.IsFinite(cached.Z) &&
                cached.X >= int.MinValue && cached.X < 2147483648f &&
                cached.Y >= int.MinValue && cached.Y < 2147483648f &&
                cached.Z >= int.MinValue && cached.Z < 2147483648f &&
                (int)cached.X == Owner.X && (int)cached.Y == Owner.Y && (int)cached.Z == Owner.Z)
            {
                position = cached;
                return true;
            }

            position = default;
            return false;
        }

        protected virtual void TickInternal()
        {
            if (!_relocationCheckPending && !GameServiceUtils.ShouldTick(_nextRelocationCheckTick))
                return;

            Owner.SubZoneObject.CheckForRelocation();
            _nextRelocationCheckTick = GameLoop.GameLoopTime + SUBZONE_RELOCATION_CHECK_INTERVAL;
            _relocationCheckPending = false;
        }

        protected void UpdateLastMovementTick()
        {
            _relocationCheckPending = true;
            LastMovementTick = GameLoop.GameLoopTime;
        }

        public virtual void DisableTurning(bool add)
        {
            if (add)
                Interlocked.Increment(ref _turningDisabledCount);
            else
                Interlocked.Decrement(ref _turningDisabledCount);
        }

        protected void AddToServiceObjectStore()
        {
            ServiceObjectId.Register();
        }

        protected virtual void RemoveFromServiceObjectStore()
        {
            ServiceObjectId.Unregister();
        }
    }
}
