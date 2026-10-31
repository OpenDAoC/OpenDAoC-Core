using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.Database.Diagnostics;
using DOL.GS;
using DOL.GS.GameEvents;
using DOL.GS.Scripts;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    private sealed class MetadataCraftSkill : AbstractCraftingSkill
    {
        internal MetadataCraftSkill() { eSkill = eCraftingSkill.WeaponCrafting; }
        protected override bool IsPrimaryEnhancementSkill(eCraftingSkill skill) => false;
    }

    private static List<DbInventoryItem> BuildMetadataItems(GamePlayer player, bool unique = false, int pack = 1)
    {
        // The town lookup starts quest-generation services, whose keep setup needs this cache.
        if (typeof(GameNpcInventoryTemplate).GetField("m_npcEquipmentCache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null) == null)
            Assert.True(GameNpcInventoryTemplate.Init());
        GameServer.Database.RegisterDataObject(typeof(DbItemData));
        DbItemTemplate product = new()
        {
            Id_nb = "metadata_craft_" + Guid.NewGuid().ToString("N"), Name = "Metadata crafting fixture",
            Level = 50, Quality = 96, Realm = 1, Item_Type = (int)eInventorySlot.HeadArmor,
            Object_Type = (int)eObjectType.GenericItem, MaxCount = 1, PackSize = pack
        };
        Assert.True(GameServer.Database.AddObject(product));
        StartDbCache.AddOrUpdateItemTemplates(new[] { product });
        Recipe recipe = new(product, new List<Ingredient>(), eCraftingSkill.WeaponCrafting, 1, makeTemplated: !unique);
        new MetadataCraftSkill().BuildCraftedItem(player, recipe);
        return player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
    }

    private static void CleanupMetadataInventory(GamePlayer player)
    {
        foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            player.Inventory.RemoveItem(item);
        player.Inventory.SaveIntoDatabase(player.InternalID);
        TestWorld.RemovePlayer(player);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void CraftedMetadataIsSavedWithTheInventoryItem(bool unique, int pack)
    {
        GamePlayer player = TestWorld.CreatePlayer(EnsureWorld(), 40_000, 40_000);
        try
        {
            List<DatabaseDiagnosticEvent> metadataWrites = new();
            using IDisposable observer = DatabaseDiagnostics.BeginScope(operation =>
            {
                if (operation.TableName == "ItemData" && operation.Operation is "insert" or "update")
                    metadataWrites.Add(operation);
            });
            List<DbInventoryItem> items = BuildMetadataItems(player, unique, pack);
            Assert.Single(items);
            Assert.Equal(pack, items[0].Count);
            foreach (DbInventoryItem item in items)
            {
                Assert.False(item.IsPersisted);
                Assert.NotNull(item.ItemData);
                Assert.False(item.ItemData.IsPersisted);
                Assert.True(item.ItemData.Dirty);
                Assert.Equal(item.ObjectId, item.ItemData.ObjectId);
                Assert.Null(GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId));
            }
            Assert.Empty(metadataWrites);
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            DatabaseDiagnosticEvent inserted = Assert.Single(metadataWrites);
            Assert.Equal("insert", inserted.Operation);
            Assert.Equal(1, inserted.Rows);
            foreach (DbInventoryItem item in items)
            {
                DbInventoryItem loaded = GameServer.Database.FindObjectByKey<DbInventoryItem>(item.ObjectId);
                Assert.NotNull(loaded);
                Assert.NotNull(loaded.ItemData);
                Assert.True(item.ItemData.IsPersisted);
                Assert.Equal(player.Name, loaded.ItemData.CraftedBy);
                Assert.Equal(player.AccountName, loaded.ItemData.AccountCraftedBy);
                Assert.True(loaded.ItemData.IsCrafted);
                ItemMetadata metadata = loaded.ItemData.GetMetadata();
                Assert.Equal(item.Quality, metadata.OriginalQuality);
                Assert.Equal(item.Level, metadata.OriginalLevel);
                Assert.Equal(item.Quality, metadata.CurrentQuality);
                Assert.Equal(item.Level, metadata.CurrentLevel);
                Assert.NotEqual(default, metadata.CraftedDate);
            }
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            Assert.Single(metadataWrites); // No redundant metadata update after an unchanged save.
        }
        finally { CleanupMetadataInventory(player); }
    }

    [Fact]
    public void MetadataChangedBeforeFirstInventorySaveIsNotLost()
    {
        GamePlayer player = TestWorld.CreatePlayer(EnsureWorld(), 40_000, 40_000);
        try
        {
            DbInventoryItem item = Assert.Single(BuildMetadataItems(player));
            item.ItemData.EnhancedBy = "Fixture enhancer";
            item.ItemData.QualityAssessmentXP = 42;
            ItemMetadata metadata = QualityAssessmentService.GetItemMetadata(item);
            item.Quality = 99;
            QualityAssessmentService.UpdateItemMetadata(item, metadata);
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            DbItemData loaded = GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId);
            Assert.NotNull(loaded);
            Assert.Equal("Fixture enhancer", loaded.EnhancedBy);
            Assert.Equal(42, loaded.QualityAssessmentXP);
            Assert.Equal(96, loaded.GetMetadata().OriginalQuality);
            Assert.Equal(99, loaded.GetMetadata().CurrentQuality);
        }
        finally { CleanupMetadataInventory(player); }
    }

    [Fact]
    public void MetadataOnlyChangesAreSavedEvenWhenTheInventoryRowIsClean()
    {
        GamePlayer player = TestWorld.CreatePlayer(EnsureWorld(), 40_000, 40_000);
        try
        {
            DbInventoryItem item = Assert.Single(BuildMetadataItems(player));
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            Assert.False(item.Dirty);
            item.ItemData.QualityAssessmentXP = 71;
            Assert.False(item.Dirty);
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            Assert.Equal(71, GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId).QualityAssessmentXP);
        }
        finally { CleanupMetadataInventory(player); }
    }

    [Fact]
    public void UnsavedMetadataCanBeRetriedAfterTheInventoryRowWasSaved()
    {
        GamePlayer player = TestWorld.CreatePlayer(EnsureWorld(), 40_000, 40_000);
        try
        {
            DbInventoryItem item = Assert.Single(BuildMetadataItems(player));
            item.ItemData.AllowAdd = false;
            player.Inventory.SaveIntoDatabase(player.InternalID);
            Assert.True(item.IsPersisted);
            Assert.False(item.ItemData.IsPersisted);
            Assert.Null(GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId));
            item.ItemData.AllowAdd = true;
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            DbItemData loaded = GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId);
            Assert.NotNull(loaded);
            Assert.Equal(player.Name, loaded.CraftedBy);
        }
        finally { CleanupMetadataInventory(player); }
    }

    [Fact]
    public void DiscardingAnUnsavedCraftDoesNotLeaveMetadataBehind()
    {
        GamePlayer player = TestWorld.CreatePlayer(EnsureWorld(), 40_000, 40_000);
        try
        {
            DbInventoryItem item = Assert.Single(BuildMetadataItems(player));
            Assert.True(player.Inventory.RemoveItem(item));
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            Assert.Null(GameServer.Database.FindObjectByKey<DbInventoryItem>(item.ObjectId));
            Assert.Null(GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId));
        }
        finally { CleanupMetadataInventory(player); }
    }

    [Fact]
    public void DeletingASavedCraftStillDeletesItsMetadataRelation()
    {
        GamePlayer player = TestWorld.CreatePlayer(EnsureWorld(), 40_000, 40_000);
        try
        {
            DbInventoryItem item = Assert.Single(BuildMetadataItems(player));
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            Assert.NotNull(GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId));
            Assert.True(player.Inventory.RemoveItem(item));
            Assert.True(player.Inventory.SaveIntoDatabase(player.InternalID));
            Assert.Null(GameServer.Database.FindObjectByKey<DbItemData>(item.ObjectId));
        }
        finally { CleanupMetadataInventory(player); }
    }
}
