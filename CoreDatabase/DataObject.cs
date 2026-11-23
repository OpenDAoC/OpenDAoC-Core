using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using DOL.Database.Attributes;
using DOL.Database.UniqueID;

namespace DOL.Database
{
    public abstract class DataObject : ICloneable, IEquatable<DataObject>
    {
        private DataObject _snapshot;
        private bool _allowAdd = true;
        private bool _allowDelete = true;
        // Distinguish an ID that has never been requested from an explicitly
        // assigned null. Loaded rows normally replace this with their stored ID.
        private static readonly string UnassignedObjectId = new('\0', 1);
        private string _objectId = UnassignedObjectId;
        private int? _cachedHash;
        private bool _isDatabaseWriteProtected;

        public virtual bool UsesPreCaching => AttributeUtil.GetPreCachedFlag(GetType());

        [Browsable(false)]
        public virtual string TableName => AttributeUtil.GetTableName(GetType());

        [Browsable(false)]
        public bool IsPersisted { get; set; }

        /// <summary>
        /// Gets whether this object is prohibited from being added, saved, or deleted through the database.
        /// Objects loaded without relations are write-protected because they are only partially hydrated.
        /// </summary>
        [Browsable(false)]
        public bool IsDatabaseWriteProtected => _isDatabaseWriteProtected;

        [Browsable(false)]
        public virtual bool AllowAdd
        {
            get => _allowAdd;
            set => _allowAdd = value;
        }

        [Browsable(false)]
        public virtual bool AllowDelete
        {
            get => _allowDelete;
            set => _allowDelete = value;
        }

        [Browsable(false)]
        public string ObjectId
        {
            get
            {
                string id = Volatile.Read(ref _objectId);
                if (!ReferenceEquals(id, UnassignedObjectId)) return id;

                string generated = IdGenerator.GenerateID();
                id = Interlocked.CompareExchange(ref _objectId, generated, UnassignedObjectId);
                return ReferenceEquals(id, UnassignedObjectId) ? generated : id;
            }
            set
            {
                _objectId = value;
                _cachedHash = null; // Just in case. ObjectId should never be changed after creation.
            }
        }

        [Browsable(false)]
        public virtual bool Dirty { get; set; }

        [Browsable(false)]
        public virtual bool IsDeleted { get; set; }

        [DataElement(AllowDbNull = false, Index = false)]
        public DateTime LastTimeRowUpdated { get; set; }

        protected DataObject()
        {
            IsPersisted = false;
            AllowAdd = true;
            AllowDelete = true;
            IsDeleted = false;
        }

        /// <summary>Reads a column value from the snapshot of the last persisted row.</summary>
        public bool TryGetOriginalValue(ElementBinding binding, out object value)
        {
            value = _snapshot == null ? null : binding.GetValue(_snapshot);
            return _snapshot != null;
        }

        public void TakeSnapshot()
        {
            // Called when an object has been created and its properties initialized.
            // Creates a copy of itself to be able to keep track of dirty properties.
            _ = ObjectId; // A snapshot must retain the original object's identity.
            _snapshot = (DataObject) MemberwiseClone();
            _snapshot._snapshot = null;
            _snapshot.Dirty = false;
        }

        internal void ProtectFromDatabaseWrites()
        {
            _isDatabaseWriteProtected = true;
        }

        internal DataObject CreateDatabaseWriteProtectedCopy()
        {
            _ = ObjectId;
            var obj = (DataObject) MemberwiseClone();
            obj._snapshot = null;
            obj.Dirty = false;
            obj.ProtectFromDatabaseWrites();
            obj.TakeSnapshot();
            return obj;
        }

        public List<ElementBinding> GetDirtyBindings(DataTableHandler tableHandler)
        {
            // If there's no snapshot, we can't know what changed.
            if (_snapshot == null)
            {
                LastTimeRowUpdated = DateTime.UtcNow;
                return tableHandler.UpdateElementBindings.ToList();
            }

            List<ElementBinding> dirtyBindings = new();

            foreach (ElementBinding binding in tableHandler.UpdateElementBindings)
            {
                object currentValue = binding.GetValue(this);
                object originalValue = binding.GetValue(_snapshot);

                if (!Equals(currentValue, originalValue))
                    dirtyBindings.Add(binding);
            }

            if (dirtyBindings.Count > 0 && tableHandler.LastUpdatedBinding != null)
            {
                LastTimeRowUpdated = DateTime.UtcNow;
                if (!dirtyBindings.Contains(tableHandler.LastUpdatedBinding))
                    dirtyBindings.Add(tableHandler.LastUpdatedBinding);
            }

            return dirtyBindings;
        }

        public object Clone()
        {
            var obj = (DataObject) MemberwiseClone();
            obj.IsPersisted = false;
            obj.ObjectId = IdGenerator.GenerateID();
            obj._snapshot = null;
            return obj;
        }

        public override string ToString()
        {
            return $"DataObject: {TableName}, ObjectId{{{ObjectId}}}";
        }

        public override int GetHashCode()
        {
            if (_cachedHash.HasValue)
                return _cachedHash.Value;

            _cachedHash = ObjectId.GetHashCode();
            return _cachedHash.Value;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as DataObject);
        }

        public bool Equals(DataObject other)
        {
            if (other is null)
                return false;

            return ReferenceEquals(this, other) || ObjectId == other.ObjectId;
        }
    }
}
