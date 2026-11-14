using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Logging;

namespace DOL.GS
{
    // A 'SubZone' inside a 'Zone', holding linked lists of 'GameObject'.
    public class SubZone
    {
        private static int _nextId = 0;
        private static readonly int ObjectTypeCount = Enum.GetValues<eGameObjectType>().Length;
        private readonly WriteLockedLinkedList<GameObject>[] _objects = new WriteLockedLinkedList<GameObject>[ObjectTypeCount];
        private readonly int _id; // Internal ID for locking order, non-deterministic.

        public Zone ParentZone { get; }

        public SubZone(Zone parentZone)
        {
            _id = Interlocked.Increment(ref _nextId);
            ParentZone = parentZone;
        }

        public void AddObject(LinkedListNode<GameObject> node)
        {
            if (node.Value.SubZoneObject.CurrentSubZone == this)
                throw new ArgumentException("Object already in this subzone", nameof(node));

            this[node.Value.GameObjectType].AddLast(node, OnAddObject, this);

            static void OnAddObject(LinkedListNode<GameObject> node, SubZone subZone)
            {
                node.Value.SubZoneObject.CurrentSubZone = subZone;
            }
        }

        public void RemoveObject(LinkedListNode<GameObject> node)
        {
            if (node.Value.SubZoneObject.CurrentSubZone != this)
                throw new ArgumentException("Object not in this subzone", nameof(node));

            this[node.Value.GameObjectType].Remove(node, OnRemoveObject);

            static void OnRemoveObject(LinkedListNode<GameObject> node)
            {
                node.Value.SubZoneObject.CurrentSubZone = null;
            }
        }

        public void AddObjectToThisAndRemoveFromOther(LinkedListNode<GameObject> node, SubZone otherSubZone)
        {
            if (node.Value.SubZoneObject.CurrentSubZone == this)
                throw new ArgumentException("Object already in this subzone", nameof(node));

            if (node.Value.SubZoneObject.CurrentSubZone != otherSubZone)
                throw new ArgumentException("Object not in the other subzone", nameof(otherSubZone));

            if (this == otherSubZone)
                throw new ArgumentException("Cannot move object to the same subzone", nameof(otherSubZone));

            eGameObjectType objectType = node.Value.GameObjectType;
            WriteLockedLinkedList<GameObject>.Move(node, otherSubZone[objectType], this[objectType], otherSubZone._id, _id, OnMoveObject, this);

            static void OnMoveObject(LinkedListNode<GameObject> node, SubZone subZone)
            {
                node.Value.SubZoneObject.CurrentSubZone = subZone;
            }
        }

        // Queries must not populate empty categories. Published lists are never
        // replaced, so readers and moves keep the same list and lock identities.
        internal WriteLockedLinkedList<GameObject> GetObjectsIfAllocated(eGameObjectType objectType)
            => Volatile.Read(ref _objects[(int) objectType]);

        public WriteLockedLinkedList<GameObject> this[eGameObjectType objectType]
        {
            get
            {
                WriteLockedLinkedList<GameObject> objects = GetObjectsIfAllocated(objectType);
                if (objects != null) return objects;
                WriteLockedLinkedList<GameObject> created = new();
                return Interlocked.CompareExchange(ref _objects[(int) objectType], created, null) ?? created;
            }
        }
    }

    // This class serves two purposes:
    // * Wraps a `LinkedListNode<GameObject>`, representing a game object in a `SubZone`.
    // * Serves as an object to be added to `ServiceObjectStore` and consumed by `ZoneService`, to move the game object from one `SubZone` to another.
    public class SubZoneObject : IServiceObject<SubZoneObject>
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private bool _isInitiatingTransition; // Guard. Only true for the duration of the `InitiateSubZoneTransition` method execution.
        private bool _isTransitionQueued;     // Persistent state flag indicating that the object will be processed by `ZoneService`.

        public LinkedListNode<GameObject> Node { get; }
        public ServiceObjectId ServiceObjectId { get; }
        public SubZone CurrentSubZone { get; set; }
        public Zone DestinationZone { get; private set; }
        public SubZone DestinationSubZone { get; private set; }

        public SubZoneObject(GameObject obj)
        {
            Node = new(obj);
            ServiceObjectId = ServiceObjectFactory.CreateId(this);
        }

        public void InitiateSubZoneTransition(Zone destinationZone, SubZone destinationSubZone)
        {
            // Disallow concurrent calls.
            if (Interlocked.CompareExchange(ref _isInitiatingTransition, true, false) != false)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Concurrent call to {nameof(InitiateSubZoneTransition)} detected for {Node.Value}.");

                return;
            }

            try
            {
                DestinationZone = destinationZone;
                DestinationSubZone = destinationSubZone;

                // Early out if there's already a pending transition.
                if (_isTransitionQueued)
                    return;

                if (!ServiceObjectId.Register())
                {
                    // If adding failed, we must revert the state to be non-pending.
                    if (log.IsErrorEnabled)
                        log.Error($"SubZone transition for {Node.Value} couldn't be added to {nameof(ServiceObjectStore)}.");

                    DestinationZone = null;
                    DestinationSubZone = null;
                    return;
                }

                _isTransitionQueued = true;
            }
            finally
            {
                Interlocked.Exchange(ref _isInitiatingTransition, false);
            }
        }

        public void OnSubZoneTransition()
        {
            // Only meant to be called by the zone service.

            if (!_isTransitionQueued)
                return;

            if (!ServiceObjectId.Unregister())
            {
                if (log.IsErrorEnabled)
                    log.Error($"SubZone transition for {Node.Value} couldn't be removed from {nameof(ServiceObjectStore)}.");

                return;
            }

            _isTransitionQueued = false;
            DestinationZone = null;
            DestinationSubZone = null;
        }

        public void CheckForRelocation()
        {
            Node.Value.CurrentZone?.CheckForRelocation(Node);
        }
    }
}
