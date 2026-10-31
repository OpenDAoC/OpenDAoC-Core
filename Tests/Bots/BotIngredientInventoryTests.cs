using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotIngredientInventoryTests
{
    private sealed class Inventory : GameLivingInventory
    {
        protected override eInventorySlot GetValidInventorySlot(eInventorySlot slot)
            => slot is >= eInventorySlot.FirstBackpack and <= eInventorySlot.LastBackpack ? slot : base.GetValidInventorySlot(slot);

        internal void Put(int slot, string id, int count)
        {
            lock (Lock)
                m_items[(eInventorySlot)slot] = new DbInventoryItem(new DbItemTemplate { Id_nb = id }) { Count = count };
        }
        internal void Remove(int slot) { lock (Lock) m_items.Remove((eInventorySlot)slot); }
    }

    private static int Count(Inventory inventory, string id, eInventorySlot first = eInventorySlot.FirstBackpack,
        eInventorySlot last = eInventorySlot.LastBackpack)
        => inventory.CountItems(first, last, id, static (item, template) => BotEconomyPolicy.MatchesId(item.Id_nb, template));

    private static int Reference(Inventory inventory, string id)
    {
        int count = 0;
        foreach (DbInventoryItem item in inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            if (BotEconomyPolicy.MatchesId(item.Id_nb, id)) count += item.Count;
        return count;
    }

    [Fact]
    public void CountsPreserveMatchingAndSlotBoundaries()
    {
        Inventory inventory = new();
        int slot = (int)eInventorySlot.FirstBackpack;
        inventory.Put(slot++, "iron", 3);
        inventory.Put(slot++, "IRON#crafted", 7);
        inventory.Put(slot++, "ironwood", 19);
        inventory.Put(slot++, "iron#crafted#extra", 11);
        inventory.Put((int)eInventorySlot.RightHandWeapon, "iron", 50);
        inventory.Put((int)eInventorySlot.LastBackpack, "IRON#", 2);
        Assert.Equal(23, Count(inventory, "iron"));
        Assert.Equal(18, Count(inventory, "iron#crafted"));
        Assert.Equal(19, Count(inventory, "IRONWOOD"));
        Assert.Equal(0, Count(inventory, null));
        Assert.Equal(23, Count(inventory, "iron", eInventorySlot.LastBackpack, eInventorySlot.FirstBackpack));
        Assert.Equal(0, Count(inventory, "iron", eInventorySlot.Invalid, eInventorySlot.LastBackpack));
    }

    [Fact]
    public void CountsReflectSubsequentInventoryChanges()
    {
        Inventory inventory = new();
        int slot = (int)eInventorySlot.FirstBackpack;
        inventory.Put(slot, "iron", 3);
        Assert.Equal(3, Count(inventory, "iron"));
        inventory.Put(slot, "IRON#replacement", 12);
        Assert.Equal(12, Count(inventory, "iron"));
        inventory.Remove(slot);
        Assert.Equal(0, Count(inventory, "iron"));
    }

    [Fact]
    public void SeededInventoriesMatchThePreviousSnapshotCount()
    {
        string[] ids = ["iron", "IRON#crafted", "ironwood", "iron#crafted#extra", "ÆGIS#unique", "Σ#unique", "𐐀#unique", "", "#unique", "unrelated"];
        string[] queries = ["iron", "IRON", "iron#crafted", "ironwood", "ægis", "ς", "𐐨", "", null, "missing"];
        Random random = new(92311);
        for (int iteration = 0; iteration < 100; iteration++)
        {
            Inventory inventory = new();
            for (int slot = (int)eInventorySlot.FirstBackpack; slot <= (int)eInventorySlot.LastBackpack; slot++)
                if (random.Next(3) != 0) inventory.Put(slot, ids[random.Next(ids.Length)], random.Next(1, 201));
            foreach (string query in queries) Assert.Equal(Reference(inventory, query), Count(inventory, query));
        }
    }

    [Fact]
    public void WarmCountsAllocateNoManagedObjects()
    {
        Inventory inventory = new();
        inventory.Put((int)eInventorySlot.FirstBackpack, "IRON#crafted", 7);
        for (int i = 0; i < 1000; i++) Count(inventory, "iron");
        long before = GC.GetAllocatedBytesForCurrentThread();
        int total = 0;
        for (int i = 0; i < 10_000; i++) total += Count(inventory, "iron");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(70_000, total);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void ConcurrentCountsDoNotObservePartiallyUpdatedStacks()
    {
        Inventory inventory = new();
        int first = (int)eInventorySlot.FirstBackpack;
        inventory.Put(first, "iron", 50);
        inventory.Put(first + 1, "IRON#crafted", 50);
        Parallel.Invoke(
            () =>
            {
                for (int i = 0; i < 1000; i++)
                    lock (inventory.Lock)
                    {
                        inventory.Put(first, "iron", i % 100);
                        inventory.Put(first + 1, "IRON#crafted", 100 - i % 100);
                    }
            },
            () => { for (int i = 0; i < 1000; i++) Assert.Equal(100, Count(inventory, "iron")); });
    }
}
