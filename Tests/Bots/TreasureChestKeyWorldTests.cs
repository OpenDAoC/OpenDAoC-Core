using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void TreasureKeyMigrationPersistsLockedTemplatesAndCreatesSpecializedItems()
    {
        EnsureWorld();
        string id = "treasure_" + Guid.NewGuid().ToString("N") + "_key";
        var template = new DbItemTemplate { Id_nb = id, Name = "Legacy Treasure Chest Key", PackageID = "Treasure_chest_keys", ClassType = "", Description = "Legacy" };
        Assert.True(GameServer.Database.AddObject(template));
        Assert.False(template.AllowUpdate);
        TreasureChestKey.UpgradeTemplates(new List<DbItemTemplate> { template });
        var stored = GameServer.Database.SelectObjectsRaw<DbItemTemplate>($"`Id_nb` = '{id}'")[0];
        Assert.Equal(typeof(TreasureChestKey).FullName, stored.ClassType);
        Assert.Equal(LootChest.GetKeyDescription(id, template.Name), stored.Description);
        Assert.False(template.AllowUpdate);
        Assert.IsType<TreasureChestKey>(GameInventoryItem.Create(stored));
        Assert.IsType<TreasureChestKey>(GameInventoryItem.Create(new DbInventoryItem(stored)));
    }

    [Fact]
    public void ChestUpdatesPersistForLockedExistingKeyTemplates()
    {
        Region region = EnsureWorld();
        var chest = new LootChest { CurrentRegion = region, X = 40000, Y = 40000, Name = "Regression Treasure Chest" };
        string id = chest.KeyItemId;
        var template = new DbItemTemplate { Id_nb = id, Name = "Old Key", PackageID = "Treasure_chest_keys", ClassType = "", Description = "Old" };
        Assert.True(GameServer.Database.AddObject(template));
        try
        {
            chest.UpdateStuff();
            var stored = GameServer.Database.SelectObjectsRaw<DbItemTemplate>($"`Id_nb` = '{id}'")[0];
            Assert.Equal(typeof(TreasureChestKey).FullName, stored.ClassType);
            Assert.Equal("Regression Treasure Chest Key", stored.Name);
            Assert.Equal(LootChest.GetKeyDescription(id, stored.Name), stored.Description);
            Assert.False(template.AllowUpdate);
        }
        finally
        {
            chest.controller?.Delete();
        }
    }
}
