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
            // Nested quests contribute XP/coin to their parent's budget; equipment belongs to the main chapter.
            if (!relativePath.Contains("subquests")) Assert.NotEmpty(rewards);
            foreach (var reward in rewards)
            {
                Assert.False(reward.Choice);
                string templateId = localItems.TryGetValue(reward.ItemId, out var local) && local.TemplateId != ""
                    ? local.TemplateId : reward.ItemId;
                Assert.True(templates.TryGetValue(templateId, out var item), $"{definition.Id}: unverified template {templateId}");
                int Number(string field) => item.GetProperty(field).GetInt32();
                Assert.True(Number("Object_Type") > 0 && Number("Item_Type") > 0, $"{definition.Id}: placeholder {reward.ItemId}");
                // BonusLevel is not the equipment requirement; restored historical templates may carry a higher value.
                Assert.True(Number("LevelRequirement") <= definition.MinLevel,
                    $"{definition.Id}: {reward.ItemId} is gated above the chapter level");
                Assert.True(Number("Realm") == 0 || Number("Realm") == realm, $"{definition.Id}: wrong realm on {reward.ItemId}");
                string allowed = item.GetProperty("AllowedClasses").GetString() ?? "";
                Assert.True(allowed == "" || allowed.Split(',', StringSplitOptions.TrimEntries).Contains(classId),
                    $"{definition.Id}: {reward.ItemId} excludes class {classId}");
                if (Number("Object_Type") is >= 1 and <= 28)
                    Assert.InRange(Number("SPD_ABS"), 21, 61);
                int armorTier = Number("Object_Type") switch { 32 => 0, 33 => 1, 34 or 37 => 2, 35 or 38 => 3, 36 => 4, _ => -1 };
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
        Assert.True(runtime.Status == QuestDirectorRuntimeStatus.RewardsPending, $"{definition.Id}: {runtime.Status}");
        var restored = new QuestDirectorRuntimeState(definition, runtime.CreateSnapshot());
        Assert.True(restored.CompleteRewardDelivery());
        Assert.False(restored.CompleteRewardDelivery());
        var completed = new QuestDirectorRuntimeState(definition, restored.CreateSnapshot());
        Assert.False(completed.CompleteRewardDelivery());
    }

}
