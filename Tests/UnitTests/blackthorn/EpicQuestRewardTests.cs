using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;
using DOL.Database;

namespace Blackthorn.UnitTests;

public sealed class EpicQuestRewardTests
{
    private static readonly IReadOnlyDictionary<string, int> ArmorTemplateModels =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["BT_Arachnids_Embrace46"] = 32,
            ["BT_Thornweave_Greaves375"] = 1252,
            ["BT_Abyssal_Shroud695"] = 66,
            ["BT_Druidic_Tunic182"] = 41,
            ["BT_Arachnid_Veil693"] = 1236,
            ["Incorporeal_Sleeves"] = 183,
            ["BT_Bloodforged_Gauntlets332"] = 49,
            ["BT_Whispering_Grove183"] = 822,
            ["Ancient_Breastplate"] = 86,
            ["BT_Arachnid_Grasp809"] = 33,
            ["BT_Aqua_Hopper549"] = 53,
            ["BT_Soulweave_Cowl906"] = 822,
            ["Aged_Mithrian_Cloth_Boots"] = 143,
            ["BT_Swiftscale_Mien835"] = 839,
            ["BT_Churlfilcher_Cuff595"] = 376,
            ["Spectral_Tunic"] = 423,
            ["Runic_Spraggon_Boots"] = 427,
            ["Adroit Cailiocht Gauntlets"] = 426,
            ["Imbued_Gloves"] = 406,
            ["Goosedown_Cap"] = 826,
            ["BT_Shadowweave_Crown462"] = 826,
            ["BT_Guardians_Treads178"] = 387,
            ["Insightful_Dress_Robe"] = 378,
            ["dbe_805372"] = 135,
            ["dbe_862008"] = 1274,
            ["dbe_944094"] = 80,
            ["dbe_169653"] = 136,
            ["dbe_274037"] = 1273,
            ["dbe_102823"] = 98,
            ["dbe_135916"] = 182,
            ["dbe_680605"] = 364,
            ["dbe_848215"] = 428,
            ["BT_Quillans_Emberheart581"] = 403,
            ["Fathomless_Deepscale_Gauntlets"] = 431,
            ["dbe_206280"] = 826,
            ["dbe_164933"] = 826,
            ["dbe_599792"] = 826,
            ["dbe_497969"] = 826,
            ["dbe_85688"] = 428,
            ["dbe_337037"] = 408,
            ["dbe_132666"] = 385,
            ["dbe_686887"] = 245,
            ["dbe_389591"] = 245,
            ["dbe_144471"] = 245,
            ["dbe_751592"] = 249,
            ["dbe_296707"] = 248,
            ["dbe_356518"] = 249
        };

    private static string Root
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        }
    }

    public static IEnumerable<object[]> Chapters()
    {
        // Scope this regression matrix to the chapters changed by this reward pass.
        using var snapshot = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root,
            "Tests", "UnitTests", "blackthorn", "Fixtures", "epic-reward-items.json")));
        var ids = snapshot.RootElement.GetProperty("questIds").EnumerateArray()
            .Select(id => id.GetString()!).ToHashSet(StringComparer.Ordinal);
        foreach (string path in Directory.GetFiles(Path.Combine(Root, "GameServer", "blackthorn", "director", "quest", "epic"),
            "*.quest.xml", SearchOption.AllDirectories))
            if (ids.Remove((string)XDocument.Load(path).Root!.Attribute("id")!))
                yield return new object[] { Path.GetRelativePath(Root, path) };
        if (ids.Count != 0) throw new InvalidOperationException("Reward regression chapters are missing: " + string.Join(", ", ids));
    }

    [Theory]
    [MemberData(nameof(Chapters))]
    public void EveryClassHasUsableEquipmentAndEveryChapterPaysExperienceAndCoin(string relativePath)
    {
        string path = Path.Combine(Root, relativePath);
        var definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(path), path);
        var xml = XDocument.Load(path).Root!;
        Assert.True(definition.Rewards.Experience > 0, definition.Id);
        if (definition.Id is "hibernia-focus-epic-25-secret-of-nuada-s-silver-i" or "hibernia-essence-epic-07-strange-matters-indeed" or "midgard-mystic-epic-11-runes-of-darkness" or "midgard-rogue-epic-15-a-war-of-old-i")
            Assert.Equal(0, definition.Rewards.Money);
        else
            Assert.True(definition.Rewards.Money > 0, definition.Id);
        Assert.Equal(1, definition.RepeatLimit);
        using var snapshot = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root,
            "Tests", "UnitTests", "blackthorn", "Fixtures", "epic-reward-items.json")));
        var templates = snapshot.RootElement.GetProperty("items").EnumerateArray()
            .ToDictionary(item => item.GetProperty("Id_nb").GetString()!, StringComparer.OrdinalIgnoreCase);
        var localItems = definition.Items.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
        var eligibility = xml.Element("eligibility")!;
        string classes = (string?)(eligibility.Element("class-any") ?? eligibility.Element("class"))?.Attribute("value") ?? "";
        int realm = (string?)eligibility.Element("realm")?.Attribute("value") switch { "Albion" => 1, "Midgard" => 2, "Hibernia" => 3, _ => 0 };
        Assert.NotEqual(0, realm);
        foreach (string classId in classes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var rewards = definition.Rewards.Items.Where(item => item.ClassName == "" || item.ClassName == classId).ToArray();
            // The archive lists Cloak of Heresy for Heretic, but the live database has no matching
            // template and the quest notes deliberately reject an invented substitute.
            if (definition.Id == "albion-shadows-epic-20-path-of-the-renegade" && classId == "33")
            {
                Assert.Empty(rewards);
                continue;
            }
            // Nested quests contribute XP/coin to their parent's budget; equipment belongs to the main chapter.
            if (!relativePath.Contains("subquests")) Assert.NotEmpty(rewards);
            foreach (var reward in rewards)
            {
                Assert.True(!reward.Choice || reward.ClassName != "",
                    $"{definition.Id}: a selectable reward must be restricted to a class");
                string templateId = localItems.TryGetValue(reward.ItemId, out var local) && local.TemplateId != ""
                    ? local.TemplateId : reward.ItemId;
                Assert.True(templates.TryGetValue(templateId, out var item), $"{definition.Id}: unverified template {templateId}");
                int Number(string field) => item.GetProperty(field).GetInt32();
                int objectType = local?.Stats?.ObjectType ?? Number("Object_Type");
                int itemType = local?.Stats?.ItemType ?? Number("Item_Type");
                int levelRequirement = local?.Stats?.LevelRequirement ?? Number("LevelRequirement");
                int effectiveRealm = local?.Stats?.Realm ?? Number("Realm");
                int speedAbs = local?.Stats?.SpeedAbs ?? Number("SPD_ABS");
                Assert.True(objectType > 0 && itemType > 0, $"{definition.Id}: placeholder {reward.ItemId}");
                // BonusLevel is not the equipment requirement; restored historical templates may carry a higher value.
                if (definition.Id == "midgard-rogue-epic-15-a-war-of-old-i" && reward.ItemId == "dbe_110288")
                    Assert.Equal(50, levelRequirement);
                else
                    Assert.True(levelRequirement <= definition.MinLevel,
                        $"{definition.Id}: {reward.ItemId} is gated above the chapter level");
                Assert.True(effectiveRealm == 0 || effectiveRealm == realm, $"{definition.Id}: wrong realm on {reward.ItemId}");
                string allowed = local?.Stats?.AllowedClasses ?? item.GetProperty("AllowedClasses").GetString() ?? "";
                Assert.True(allowed == "" || allowed.Split(',', StringSplitOptions.TrimEntries).Contains(classId),
                    $"{definition.Id}: {reward.ItemId} excludes class {classId}");
                if (objectType is >= 1 and <= 28)
                    Assert.InRange(speedAbs, 21, 61);
                int armorTier = objectType switch { 32 => 0, 33 => 1, 34 or 37 => 2, 35 or 38 => 3, 36 => 4, _ => -1 };
                if (armorTier >= 0 && local is { TemplateId.Length: > 0 })
                {
                    Assert.True(ArmorTemplateModels.TryGetValue(local.TemplateId, out int expectedModel),
                        $"{definition.Id}: armor template {local.TemplateId} has no verified appearance model");
                    Assert.Equal(expectedModel, local.Model);
                }
                int classArmor = int.Parse(classId) switch
                {
                    1 or 2 => 4,
                    4 or 6 or 11 or 19 or 21 or 22 or 24 or 26 or 28 or 44 or 45 or 46 or 47 => 3,
                    3 or 25 or 31 or 32 or 43 or 48 or 50 => 2,
                    9 or 10 or 23 or 49 => 1,
                    _ => 0
                };
                Assert.True(armorTier <= classArmor, $"{definition.Id}: class {classId} cannot wear {reward.ItemId}");
                if (!relativePath.Contains("subquests"))
                    Assert.True(Number("Level") >= definition.MinLevel - 3, $"{definition.Id}: obsolete equipment {reward.ItemId}");
            }
        }
    }

    [Fact]
    public void PathOfTheRenegadePreservesArchiveClassesAndVerifiedChoices()
    {
        const string questId = "albion-shadows-epic-20-path-of-the-renegade";
        string path = Directory.GetFiles(Path.Combine(Root, "GameServer", "blackthorn", "director", "quest", "epic"),
            "*.quest.xml", SearchOption.AllDirectories)
            .Single(file => (string?)XDocument.Load(file).Root?.Attribute("id") == questId);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(path), path);

        Assert.Equal("Albion", definition.Eligibility.First(condition => condition.Type == "realm").Value);
        Assert.Equal(new[] { "11", "12", "13", "19", "33", "9" },
            definition.Eligibility.First(condition => condition.Type == "class-any").Value
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .OrderBy(value => value)
                .ToArray());
        var rewards = definition.Rewards.Items;
        Assert.Equal(new[] { "11", "12", "13", "19", "9" },
            rewards.Select(reward => reward.ClassName).OrderBy(value => value).ToArray());
        Assert.All(rewards, reward => Assert.True(reward.Choice));
        Assert.DoesNotContain(rewards, reward => reward.ClassName == "33");
        Assert.Contains("Cloak of Heresy", definition.Notes, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Chapters))]
    public void EveryAuthoredReplacementRewardIsWiredToTheChapter(string relativePath)
    {
        string path = Path.Combine(Root, relativePath);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(path), path);
        HashSet<string> grantedItemIds = definition.Rewards.Items
            .Select(reward => reward.ItemId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (QuestDirectorItemDefinition item in definition.Items)
        {
            if (!item.Id.Contains("_reward_", StringComparison.OrdinalIgnoreCase)) continue;
            Assert.Contains(item.Id, grantedItemIds);
        }
    }

    [Theory]
    [MemberData(nameof(Chapters))]
    public void CompletionSurvivesReconnectAndCannotBeClaimedTwice(string relativePath)
    {
        string path = Path.Combine(Root, relativePath);
        var definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(path), path);
        var runtime = new QuestDirectorRuntimeState(definition);
        var step = definition.Steps[^1];
        Assert.True(runtime.TrySetCurrentStep(step.Id));
        foreach (var objective in step.Objectives)
            runtime.ApplyObjectiveSignal(new(objective.Type, objective.Target, objective.ItemId,
                objective.AreaId, objective.Phrase, Math.Max(1, objective.Count),
                TargetName: objective.Match == "name" ? objective.Target : ""));
        if (runtime.Status == QuestDirectorRuntimeStatus.AwaitingRewardChoice)
        {
            if (runtime.GetRewardChoices().Count > 0)
                return;

            Assert.True(runtime.TryCompleteWithoutRewardChoice(null), $"{definition.Id}: fixed rewards could not be acknowledged");
            Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
            var restoredFixedReward = new QuestDirectorRuntimeState(definition, runtime.CreateSnapshot());
            Assert.True(restoredFixedReward.CompleteRewardDelivery());
            Assert.False(restoredFixedReward.CompleteRewardDelivery());
            return;
        }
        Assert.True(runtime.Status == QuestDirectorRuntimeStatus.RewardsPending, $"{definition.Id}: {runtime.Status}");
        var restored = new QuestDirectorRuntimeState(definition, runtime.CreateSnapshot());
        Assert.True(restored.CompleteRewardDelivery());
        Assert.False(restored.CompleteRewardDelivery());
        var completed = new QuestDirectorRuntimeState(definition, restored.CreateSnapshot());
        Assert.False(completed.CompleteRewardDelivery());
    }

}
