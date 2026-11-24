using System.Reflection;
using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;

namespace Blackthorn.UnitTests;

[CollectionDefinition("Item database rewards", DisableParallelization = true)]
public sealed class ItemDatabaseRewardCollection { }

[Collection("Item database rewards")]
public sealed class ItemDatabaseRewardTests
{
    private static QuestDirectorDefinition Quest(string id = "epic", string item = "reward") => QuestDirectorXmlLoader.Parse($"""
        <quest visibility="live" id="{id}" name="Epic Reward Quest" startNpcId="giver">
          <items><item id="intermediate" name="Quest prop" model="1" /></items>
          <steps><step id="hunt"><objectives><kill mobId="wolf" /></objectives></step></steps>
          <rewards><item itemId="{item}" count="1" /></rewards>
        </quest>
        """);

    private static DbItemTemplate Template(string id = "reward", eRealm realm = eRealm.Albion) => new()
    {
        Id_nb = id, Name = "Epic Reward", Realm = (byte)realm, Level = 50,
        Object_Type = (int)eObjectType.Magical, Item_Type = (int)eInventorySlot.Neck
    };

    private static List<ItemDatabaseItem> Filter(IEnumerable<ItemDatabaseItem> items, bool unlocked = false) =>
        ((IEnumerable<ItemDatabaseItem>)typeof(ItemDatabaseSearch)
            .GetMethod("ApplyFilters", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(new ItemDatabaseSearch(null!), [null, items, new MarketSearch.SearchData { levelMax = -1, unlockedItems = unlocked }])!).ToList();

    [Fact]
    public void SourcesIncludeOnlyLiveRewardsAndDeduplicateRepeatedRewards()
    {
        var live = Quest();
        var sources = ItemDatabaseRewardSources.Build([
            live, live, Quest("other", "REWARD"),
            Quest("draft", "draft-item") with { Visibility = DirectorVisibility.Draft },
            Quest("archived", "archived-item") with { Visibility = DirectorVisibility.Archived }
        ]);
        Assert.Single(sources);
        Assert.Equal(["epic", "other"], sources["reward"].Select(s => s.QuestId));
        Assert.DoesNotContain("intermediate", sources.Keys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FixedAndChoiceRewardsAreIncluded(bool choice)
    {
        var quest = Quest() with { Rewards = new(0, 0, 0, 0, [new("reward", 1, choice)]) };
        Assert.Single(ItemDatabaseRewardSources.Build([quest])["reward"]);
    }

    [Fact]
    public void ReloadAddsNewTemplatesUpdatesStatsAndRemovesOldSourcesWithoutDuplicates()
    {
        using var engine = new ItemSearchEngine();
        var sources = ItemDatabaseRewardSources.Build([Quest()]);
        engine.UpdateQuestRewards([Template()], sources);
        var before = Assert.Single(engine.Search(new ItemQuery { Realm = eRealm.Albion }));
        Assert.Single(before.QuestRewards);
        Assert.Equal("Epic Reward", new AppInventoryItem(before, new HashSet<ushort>()).name);
        var changed = Template(); changed.Name = "Updated Epic Reward";
        engine.UpdateQuestRewards([changed], sources);
        var after = Assert.Single(engine.Search(new ItemQuery { Realm = eRealm.Albion }));
        Assert.Equal("Updated Epic Reward", after.Name);
        Assert.Equal("Updated Epic Reward", new AppInventoryItem(after, new HashSet<ushort>()).name);
        Assert.NotSame(before, after);
        Assert.Equal("Epic Reward", before.Name);
        engine.UpdateQuestRewards([changed], ItemDatabaseRewardSources.Build([]));
        Assert.Empty(Filter(engine.Search(new ItemQuery())));
        Assert.Single(before.QuestRewards); // In-flight searches retain their snapshot.
    }

    [Fact]
    public void RewardTemplateRealmChangesRefreshRealmIndexes()
    {
        using var engine = new ItemSearchEngine();
        var sources = ItemDatabaseRewardSources.Build([Quest()]);
        engine.UpdateQuestRewards([Template()], sources);
        engine.UpdateQuestRewards([Template(realm: eRealm.Hibernia)], sources);
        Assert.Empty(engine.Search(new ItemQuery { Realm = eRealm.Albion }));
        Assert.Single(engine.Search(new ItemQuery { Realm = eRealm.Hibernia }));
    }

    [Theory]
    [InlineData(eRealm.Albion)]
    [InlineData(eRealm.Midgard)]
    [InlineData(eRealm.Hibernia)]
    public void RealmNeutralRewardsAreIndexedForEachRealm(eRealm realm)
    {
        using var engine = new ItemSearchEngine();
        engine.UpdateQuestRewards([Template(realm: eRealm.None)], ItemDatabaseRewardSources.Build([Quest()]));
        Assert.Single(engine.Search(new ItemQuery { Realm = realm }));
    }

    [Fact]
    public void SearchShowsRewardsAndDropsButHidesUnreferencedTemplates()
    {
        var reward = new ItemDatabaseItem(Template()) { QuestRewards = [new("epic", "Epic Reward Quest")] };
        var drop = new ItemDatabaseItem(Template("drop"));
        drop.MobsThatDrop.Add(new() { ZoneID = 1 });
        Assert.Equal([reward, drop], Filter([reward, drop, new(Template("internal"))]));
    }

    [Fact]
    public void DugSpeciesRevealsItsOwnDropsWhileTheTomeRevealsTheWholeZone()
    {
        var sword = new ItemDatabaseItem(Template("sword"));
        sword.MobsThatDrop.Add(new() { Name = "black wolf", ZoneID = 1, ZoneName = "Malmohus" });
        sword.MobsThatDrop.Add(new() { Name = "frost giant", ZoneID = 1, ZoneName = "Malmohus" });
        sword.MobsThatDrop.Add(new() { Name = "snow troll", ZoneID = 2, ZoneName = "Jamtland" });
        var dug = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Black Wolf" };

        Assert.False(sword.IsUnlocked(new HashSet<ushort>(), new HashSet<string>()));
        Assert.True(sword.IsUnlocked(new HashSet<ushort>(), dug));

        var byDig = new AppInventoryItem(sword, new HashSet<ushort>(), dug);
        Assert.False(byDig.locked);
        Assert.Equal(["black wolf"], byDig.MobsThatDrop.Select(m => m.Name));

        var byTome = new AppInventoryItem(sword, new HashSet<ushort> { 1 }, dug);
        Assert.Equal(["black wolf", "frost giant"], byTome.MobsThatDrop.Select(m => m.Name));
    }

    [Fact]
    public void RewardHasNoTomeRequirementWhileMonsterOnlyItemsRemainLocked()
    {
        var reward = new ItemDatabaseItem(Template()) { QuestRewards = [new("epic", "Epic Reward Quest")] };
        var drop = new ItemDatabaseItem(Template("drop"));
        drop.MobsThatDrop.Add(new() { ZoneID = 1 });
        Assert.Single(Filter([reward, drop], unlocked: true));
        Assert.True(reward.IsUnlocked(new HashSet<ushort>()));
        Assert.False(drop.IsUnlocked(new HashSet<ushort>()));
        Assert.True(drop.IsUnlocked(new HashSet<ushort> { 1 }));
        var dto = new AppInventoryItem(reward, new HashSet<ushort>());
        Assert.False(dto.locked);
        Assert.Equal("Epic Reward", dto.name);
        Assert.Single(dto.QuestRewards);
        Assert.True(new AppInventoryItem(drop, new HashSet<ushort>()).locked);
    }

    [Fact]
    public void NonDropRewardsReceiveProcAndChargeMetadata()
    {
        var field = typeof(ItemSpellTypeCache).GetField("_friendlyNameBySpellId", BindingFlags.Static | BindingFlags.NonPublic)!;
        object previous = field.GetValue(null)!;
        try
        {
            field.SetValue(null, new Dictionary<int, string> { [1234] = "Test Proc", [5678] = "Test Charge" });
            using var engine = new ItemSearchEngine();
            var template = Template(); template.ProcSpellID = 1234; template.SpellID = 5678;
            engine.UpdateQuestRewards([template], ItemDatabaseRewardSources.Build([Quest()]));
            var item = Assert.Single(engine.Search(new ItemQuery()));
            Assert.Equal("Test Proc", item.ProcType);
            Assert.Equal("Test Charge", item.ChargeType);
            var dto = new AppInventoryItem(item, new HashSet<ushort>());
            Assert.Equal("Test Proc", dto.procType);
            Assert.Equal("Test Charge", dto.chargeType);
        }
        finally { field.SetValue(null, previous); }
    }
}
