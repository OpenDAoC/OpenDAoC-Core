using System;
using System.Collections.Generic;

namespace DOL.GS
{
    public enum EInventoryContainer
    {
        // Backpack, equipment and personal vault all live in GamePlayer.Inventory and are pushed on the
        // same PartialInventoryUpdated stream, so they share one revision.
        CharacterInventory,
        AccountVault,
        HouseVault,
        ConsignmentMerchant
    }

    /// <summary>
    /// Identifies one inventory container as the launcher tracks it. Matches the identifying fields already
    /// carried by the update messages, so the client can key its own state the same way.
    /// </summary>
    public readonly struct InventoryContainerKey : IEquatable<InventoryContainerKey>
    {
        public readonly EInventoryContainer Container;

        // House number for house vaults and consignment merchants, 0 otherwise.
        public readonly int Id;

        // Vault index for house vaults, page index (0/1) for account vaults, 0 otherwise.
        public readonly int Index;

        private InventoryContainerKey(EInventoryContainer container, int id, int index)
        {
            Container = container;
            Id = id;
            Index = index;
        }

        public static InventoryContainerKey CharacterInventory { get; } = new(EInventoryContainer.CharacterInventory, id: 0, index: 0);

        public static InventoryContainerKey ForAccountVault(int pageIndex)
        {
            return new InventoryContainerKey(EInventoryContainer.AccountVault, id: 0, index: pageIndex);
        }

        public static InventoryContainerKey ForHouseVault(int houseNumber, int vaultIndex)
        {
            return new InventoryContainerKey(EInventoryContainer.HouseVault, id: houseNumber, index: vaultIndex);
        }

        public static InventoryContainerKey ForConsignmentMerchant(int houseNumber)
        {
            return new InventoryContainerKey(EInventoryContainer.ConsignmentMerchant, id: houseNumber, index: 0);
        }

        public bool Equals(InventoryContainerKey other)
        {
            return Container == other.Container && Id == other.Id && Index == other.Index;
        }

        public override bool Equals(object obj)
        {
            return obj is InventoryContainerKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine((int)Container, Id, Index);
        }
    }

    /// <summary>
    /// Per-player, per-container monotonic revision counter for launcher inventory state.
    /// <para>
    /// Every partial update carries the revision it produces plus the revision it must be applied on top of.
    /// A client whose last applied revision does not match the incoming PrevRevision has missed an update
    /// (dropped message, reconnect gap, or a push that was built while it had no connection) and refetches
    /// the container. The full fetch routes return the current revision so the client can re-anchor.
    /// </para>
    /// <para>
    /// Revisions are bumped even when no message is sent, so a gap the client never received is still
    /// visible to it as soon as the next update arrives.
    /// </para>
    /// </summary>
    public sealed class InventoryRevisionTracker
    {
        // Bumps happen on the game loop and reads happen from game loop posted actions, but the lock keeps
        // this safe if an update is ever pushed from elsewhere. Inventory changes are not a per-tick path.
        private readonly object _lock = new();
        private readonly Dictionary<InventoryContainerKey, int> _revisions = new();

        public int Current(in InventoryContainerKey key)
        {
            lock (_lock)
            {
                return _revisions.TryGetValue(key, out int revision) ? revision : 0;
            }
        }

        /// <summary>
        /// Advances the container's revision and reports the revision it replaces.
        /// </summary>
        public int Next(in InventoryContainerKey key, out int previous)
        {
            lock (_lock)
            {
                _revisions.TryGetValue(key, out previous);
                int revision = previous + 1;
                _revisions[key] = revision;
                return revision;
            }
        }
    }
}
