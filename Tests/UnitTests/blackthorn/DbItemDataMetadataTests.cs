using System.Reflection;
using DOL.Database;
using DOL.Database.Handlers;
using DOL.GS;

namespace Blackthorn.UnitTests;

public class DbItemDataMetadataTests
{
    private const string SampleMetadataJson = "{\"OriginalQuality\":95,\"OriginalLevel\":2,\"CurrentQuality\":98,\"CurrentLevel\":5,\"CraftedDate\":\"2026-05-03T13:25:32.3729873Z\",\"EnhancedDate\":null,\"AdditionalData\":{\"enhancementAwardsSkillPoints\":0,\"enhancementAwardsCompletionXp\":0,\"spellcraftEnhancementTier\":1,\"spellcraftEnhancementSpellSlot\":null,\"spellcraftEnhancementPassive\":\"damage_add\",\"spellcraftEnhancementStatSlot\":0,\"spellcraftEnhancementStatProperty\":0,\"spellcraftEnhancementStatValue\":0,\"completedEnhancementTypes\":[2,4,13],\"awardedEnhancementSkillPoints\":[2]}}";

    [Fact]
    public void Metadata_IsNativeJsonDataElement()
    {
        var tableHandler = new DataTableHandler(typeof(DbItemData));
        ElementBinding metadataBinding = tableHandler.FieldElementBindings.Single(binding => binding.ColumnName == nameof(DbItemData.Metadata));

        Assert.True(metadataBinding.IsJson);
        Assert.Equal(typeof(ItemMetadata), metadataBinding.ValueType);
        Assert.Equal(typeof(string), metadataBinding.DataColumnType);
        Assert.Equal(typeof(string), tableHandler.Table.Columns[nameof(DbItemData.Metadata)]!.DataType);
    }

    [Fact]
    public void JsonDataElement_UsesTextStorageToAvoidMySqlJsonConstraintOnLegacyRows()
    {
        var tableHandler = new DataTableHandler(typeof(DbItemData));
        ElementBinding metadataBinding = tableHandler.FieldElementBindings.Single(binding => binding.ColumnName == nameof(DbItemData.Metadata));

        Assert.Equal("LONGTEXT", GetDatabaseType(new MySqlObjectDatabase("Server=localhost;Database=test;User ID=test;Password=test"), metadataBinding, tableHandler));
        Assert.Equal("TEXT", GetDatabaseType(new SqliteObjectDatabase("Data Source=:memory:"), metadataBinding, tableHandler));
    }

    [Fact]
    public void RewardQuestMetadata_IsNativeJsonDataElement()
    {
        var tableHandler = new DataTableHandler(typeof(DBRewardQuest));
        ElementBinding metadataBinding = tableHandler.FieldElementBindings.Single(binding => binding.ColumnName == nameof(DBRewardQuest.Metadata));

        Assert.True(metadataBinding.IsJson);
        Assert.Equal(typeof(QuestMetadata), metadataBinding.ValueType);
        Assert.Equal(typeof(string), metadataBinding.DataColumnType);
        Assert.Equal("LONGTEXT", GetDatabaseType(new MySqlObjectDatabase("Server=localhost;Database=test;User ID=test;Password=test"), metadataBinding, tableHandler));
    }

    [Theory]
    [MemberData(nameof(RecoverableMetadataValues))]
    public void JsonDataElement_ParsesRecoverableStoredJsonShapes(string storedMetadata)
    {
        ItemMetadata metadata = DeserializeJsonValue<ItemMetadata>(storedMetadata);

        Assert.Equal(95, metadata.OriginalQuality);
        Assert.Equal(2, metadata.OriginalLevel);
        Assert.Equal(98, metadata.CurrentQuality);
        Assert.Equal(5, metadata.CurrentLevel);
        Assert.Equal(DateTime.Parse("2026-05-03T13:25:32.3729873Z").ToUniversalTime(), metadata.CraftedDate.ToUniversalTime());
        Assert.Null(metadata.EnhancedDate);
        Assert.Equal("damage_add", metadata.AdditionalData.SpellcraftEnhancementPassive);
        Assert.Equal(1, metadata.AdditionalData.SpellcraftEnhancementTier);
        Assert.Null(metadata.AdditionalData.SpellcraftEnhancementSpellSlot);
        Assert.False(metadata.AdditionalData.EnhancementAwardsSkillPoints);
        Assert.False(metadata.AdditionalData.EnhancementAwardsCompletionXp);
        Assert.Equal(new[] { 2, 4, 13 }, metadata.AdditionalData.CompletedEnhancementTypes);
        Assert.Equal(new[] { 2 }, metadata.AdditionalData.AwardedEnhancementSkillPoints);
    }

    [Fact]
    public void GetMetadata_ReturnsNativeMetadataObject()
    {
        var itemData = new DbItemData
        {
            Metadata = new ItemMetadata
            {
                OriginalQuality = 95
            }
        };

        Assert.Same(itemData.Metadata, itemData.GetMetadata());
        Assert.Equal(95, itemData.GetMetadata().OriginalQuality);
    }

    [Fact]
    public void SetMetadata_ReplacesMetadataInstanceSoDirtyDetectionCanSaveMutableUpdates()
    {
        var itemData = new DbItemData();
        ItemMetadata metadata = itemData.Metadata;

        itemData.SetMetadata(metadata);

        Assert.NotSame(metadata, itemData.Metadata);
    }

    [Fact]
    public void SetMetadata_PreservesRareAmplificationMetadata()
    {
        var itemData = new DbItemData();
        var metadata = new ItemMetadata();
        metadata.AdditionalData.RareAmplificationProcChanceApplied = true;
        metadata.AdditionalData.RareAmplificationChargeBonusApplied = true;
        metadata.AdditionalData.ProcAmplification.SpellType = eSpellType.DirectDamage.ToString();
        metadata.AdditionalData.ProcAmplification.BaselineValue = 95;
        metadata.AdditionalData.ProcAmplification.CommonContribution = 2;
        metadata.AdditionalData.ProcAmplification.RareContribution = 1;
        metadata.AdditionalData.ProcAmplification.ReforgeContribution = 2;

        itemData.SetMetadata(metadata);

        Assert.True(itemData.Metadata.AdditionalData.RareAmplificationProcChanceApplied);
        Assert.True(itemData.Metadata.AdditionalData.RareAmplificationChargeBonusApplied);
        Assert.Equal(eSpellType.DirectDamage.ToString(), itemData.Metadata.AdditionalData.ProcAmplification.SpellType);
        Assert.Equal(95, itemData.Metadata.AdditionalData.ProcAmplification.BaselineValue);
        Assert.Equal(2, itemData.Metadata.AdditionalData.ProcAmplification.CommonContribution);
        Assert.Equal(1, itemData.Metadata.AdditionalData.ProcAmplification.RareContribution);
        Assert.Equal(2, itemData.Metadata.AdditionalData.ProcAmplification.ReforgeContribution);
    }

    [Fact]
    public void AdditionalData_IsStronglyTyped()
    {
        var metadata = new ItemMetadata();
        metadata.AdditionalData.CompletedEnhancementTypes.AddRange(new[] { 2, 4, 13 });
        metadata.AdditionalData.SpellcraftEnhancementTier = 1;

        Assert.IsType<ItemMetadataAdditionalData>(metadata.AdditionalData);
        Assert.Equal(new[] { 2, 4, 13 }, metadata.AdditionalData.CompletedEnhancementTypes);
        Assert.Equal(1, metadata.AdditionalData.SpellcraftEnhancementTier);
    }

    public static IEnumerable<object[]> RecoverableMetadataValues()
    {
        string jsonString = System.Text.Json.JsonSerializer.Serialize(SampleMetadataJson);

        yield return new object[] { SampleMetadataJson };
        yield return new object[] { jsonString };
        yield return new object[] { "\"" + jsonString + "\"" };
        yield return new object[] { "//" + jsonString };
        yield return new object[] { "//" + "\"" + jsonString + "\"" };
    }

    private static T DeserializeJsonValue<T>(string value)
    {
        MethodInfo method = typeof(SqlObjectDatabase).GetMethod("DeserializeJsonValue", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (T)method.Invoke(null, new object[] { value, typeof(T) })!;
    }

    private static string GetDatabaseType(object database, ElementBinding binding, DataTableHandler tableHandler)
    {
        MethodInfo method = database.GetType().GetMethod("GetDatabaseType", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (string)method.Invoke(database, new object[] { binding, tableHandler })!;
    }
}
