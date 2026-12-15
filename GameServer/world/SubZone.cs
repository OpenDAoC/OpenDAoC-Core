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
        private readonly WriteLockedLinkedList<GameObject>[] _objects = new WriteLockedLinkedList<GameObject>[Enum.GetValues<eGameObjectType>().Length];
        private readonly int _id; // Internal ID for locking order, non-deterministic.

        public Zone ParentZone { get; }

        public SubZone(Zone parentZone)
        {
            _id = Interlocked.Increment(ref _nextId);
            ParentZone = parentZone;

            for (int i = 0; i < _objects.Length; i++)
                _objects[i] = new();
        }

        public void AddObject(LinkedListNode<GameObject> node)
        {
            if (node.Value.SubZoneObject.CurrentSubZone == this)
                throw new ArgumentException("Object already in this subzone", nameof(node));

            _objects[(int) node.Value.GameObjectType].AddLast(node, OnAddObject, this);

            static void OnAddObject(LinkedListNode<GameObject> node, SubZone subZone)
            {
                node.Value.SubZoneObject.CurrentSubZone = subZone;
            }
        }

        public void RemoveObject(LinkedListNode<GameObject> node)
        {
            if (node.Value.SubZoneObject.CurrentSubZone != this)
                throw new ArgumentException("Object not in this subzone", nameof(node));

            _objects[(int) node.Value.GameObjectType].Remove(node, OnRemoveObject);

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
            WriteLockedLinkedList<GameObject>.Move(node, otherSubZone._objects[(int) objectType], _objects[(int) objectType], otherSubZone._id, _id, OnMoveObject, this);

            static void OnMoveObject(LinkedListNode<GameObject> node, SubZone subZone)
            {
                node.Value.SubZoneObject.CurrentSubZone = subZone;
            }
        }

        public WriteLockedLinkedList<GameObject> this[eGameObjectType objectType] => _objects[(int) objectType];
    }

    // This class serves two purposes:
    // * Wraps a `LinkedListNode<GameObject>`, representing a game object in a `SubZone`.
    // * Serves as an object to be added to `ServiceObjectStore` and consumed by `ZoneService`, to move the game object from one `SubZone` to another.
    public class SubZoneObject : IServiceObject<SubZoneObject>
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private bool _isInitiatingRelocation; // Guard. Only true for the duration of the `InitiateSubZoneRelocation` method execution.
        private bool _isRelocationPending;    // Persistent state flag indicating that the object will be processed by `ZoneService`.

        public LinkedListNode<GameObject> Node { get; }
        public ServiceObjectId ServiceObjectId { get; }
        public SubZone CurrentSubZone { get; set; }
        public Zone DestinationZone { get; private set; }
        public SubZone DestinationSubZone { get; private set; }
        public bool IsRelocationPending => _isRelocationPending;

        public SubZoneObject(GameObject obj)
        {
            Node = new(obj);
            ServiceObjectId = ServiceObjectFactory.CreateId(this);
        }

        public void HandleCriticalServiceException(Exception exception, string serviceName)
        {
            ServiceObjectId.Unregister();
            Node.Value?.HandleCriticalServiceException(exception, serviceName);
        }

        public void InitiateSubZoneRelocation(Zone destinationZone, SubZone destinationSubZone)
        {
            // Disallow concurrent calls.
            if (Interlocked.CompareExchange(ref _isInitiatingRelocation, true, false) != false)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Concurrent call to {nameof(InitiateSubZoneRelocation)} detected for {Node.Value}.");

                return;
            }

            try
            {
                DestinationZone = destinationZone;
                DestinationSubZone = destinationSubZone;

                // Early out if there's already a pending relocation.
                if (_isRelocationPending)
                    return;

                if (!ServiceObjectId.Register())
                {
                    // If adding failed, we must revert the state to be non-pending.
                    if (log.IsErrorEnabled)
                        log.Error($"SubZone relocation for {Node.Value} couldn't be added to {nameof(ServiceObjectStore)}.");

                    DestinationZone = null;
                    DestinationSubZone = null;
                    return;
                }

                _isRelocationPending = true;
            }
            finally
            {
                Interlocked.Exchange(ref _isInitiatingRelocation, false);
            }
        }

        public void OnSubZoneRelocation()
        {
            // Only meant to be called by the zone service.

            if (!_isRelocationPending)
                return;

            if (!ServiceObjectId.Unregister())
            {
                if (log.IsErrorEnabled)
                    log.Error($"SubZone relocation for {Node.Value} couldn't be removed from {nameof(ServiceObjectStore)}.");

                return;
            }

            _isRelocationPending = false;
            DestinationZone = null;
            DestinationSubZone = null;
        }

        public void CheckForRelocation()
        {
            Node.Value.CurrentZone?.CheckForRelocation(Node);
        }
    }
}
