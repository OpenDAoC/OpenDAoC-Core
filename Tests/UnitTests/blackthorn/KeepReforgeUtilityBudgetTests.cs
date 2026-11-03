using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeUtilityBudgetTests
{
    [Theory]
    [InlineData(eObjectType.Scale, true)]
    [InlineData(eObjectType.Scale, false)]
    [InlineData(eObjectType.TwoHandedWeapon, true)]
    [InlineData(eObjectType.TwoHandedWeapon, false)]
    [Trait("Category", "Unit")]
    public void CraftedItems_AreRejectedByEligibilityAndStatValidation(eObjectType objectType, bool crafted)
    {
        var item = new DbInventoryItem
        {
            IsCrafted = crafted,
            Object_Type = (int)objectType,
            Level = 50,
            Bonus1Type = (int)eProperty.Strength,
            Bonus1 = 10,
            Utility = 20,
        };

        bool eligible = KeepReforgeService.IsEligibleItem(item, out string error);
        KeepReforgeValidationResult validation = KeepReforgeService.ValidateStats(
            item, [new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 10 }]);

        Assert.Equal(!crafted, eligible);
        Assert.Equal(!crafted, validation.success);
        if (crafted)
        {
            Assert.Equal("Crafted items cannot be reforged", error);
            Assert.Equal(error, validation.error);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetUpgradedReforgeProcChance_TreatsZeroAsDefaultTenPercent()
    {
        Assert.Equal(11, KeepReforgeService.GetUpgradedReforgeProcChance(0));
        Assert.Equal(11, KeepReforgeService.GetUpgradedReforgeProcChance(10));
        Assert.Equal(13, KeepReforgeService.GetUpgradedReforgeProcChance(12));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetUpgradedReforgeMaxCharges_OnlyIncreasesChargeCapacity()
    {
        Assert.Equal(0, KeepReforgeService.GetUpgradedReforgeMaxCharges(0));
        Assert.Equal(15, KeepReforgeService.GetUpgradedReforgeMaxCharges(10));
        Assert.Equal(25, KeepReforgeService.GetUpgradedReforgeMaxCharges(20));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasReforgeProcUpgradeApplied_DetectsPreviousKeepReforgeMarkers()
    {
        var creatorMarked = new DbInventoryItem { Creator = "Reforged at Caer Benowyc by Smith" };
        var descriptionMarked = new DbInventoryItem { Description = "Reforged in Caer Benowyc.\nOriginal description." };
        var breadcrumbMarked = new DbInventoryItem();
        breadcrumbMarked.AddBreadcrumb("Keep Reforged");

        Assert.True(KeepReforgeService.HasReforgeProcUpgradeApplied(creatorMarked));
        Assert.True(KeepReforgeService.HasReforgeProcUpgradeApplied(descriptionMarked));
        Assert.True(KeepReforgeService.HasReforgeProcUpgradeApplied(breadcrumbMarked));
        Assert.False(KeepReforgeService.HasReforgeProcUpgradeApplied(new DbInventoryItem { Creator = "Original Crafter" }));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyReforgeProcUpgrade_DoesNotStackWhenAlreadyApplied()
    {
        var chargedItem = new DbInventoryItem
        {
            Charges = 1,
            MaxCharges = 15,
            Charges1 = 1,
            MaxCharges1 = 10,
        };
        var procItem = new DbInventoryItem
        {
            ProcSpellID = 123,
            ProcChance = 11,
        };

        InvokeApplyReforgeProcUpgrade(chargedItem, alreadyApplied: true);
        InvokeApplyReforgeProcUpgrade(procItem, alreadyApplied: true);

        Assert.Equal(15, chargedItem.MaxCharges);
        Assert.Equal(10, chargedItem.MaxCharges1);
        Assert.Equal(11, procItem.ProcChance);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyReforgeProcUpgrade_CooksProcAndChargeValues()
    {
        Spell rareDamage = CreateSpell(990020, "107 Direct Damage", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 107);
        Spell cookedDamage = CreateSpell(990021, "109 Direct Damage", eSpellType.DirectDamage, value: 0, durationSeconds: 0, damage: 109);
        Spell rareHaste = CreateSpell(990022, "26% Haste", eSpellType.CombatSpeedBuff, value: 26, durationSeconds: 60);
        Spell cookedHaste = CreateSpell(990023, "27% Haste", eSpellType.CombatSpeedBuff, value: 27, durationSeconds: 60);
        var item = new DbInventoryItem
        {
            ProcSpellID = rareDamage.ID,
            ProcChance = 10,
            SpellID = rareHaste.ID,
            Charges = 1,
            MaxCharges = 20,
        };

        WithIndexedSpells([rareDamage, cookedDamage, rareHaste, cookedHaste], () =>
        {
            InvokeApplyReforgeProcUpgrade(item, alreadyApplied: false);
        });

        Assert.Equal(cookedDamage.ID, item.ProcSpellID);
        Assert.Equal(11, item.ProcChance);
        Assert.Equal(cookedHaste.ID, item.SpellID);
        Assert.Equal(25, item.MaxCharges);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_AllowsExistingStatsWhenCachedUtilityIsRoundedDown()
    {
        var item = new DbInventoryItem
        {
            Name = "Rounded Utility Hauberk",
            Level = 50,
            Item_Type = (int)eInventorySlot.TorsoArmor,
            Object_Type = (int)eObjectType.Scale,
            Bonus1Type = (int)eProperty.Strength,
            Bonus1 = 53,
            Bonus2Type = (int)eProperty.Resist_Body,
            Bonus2 = 10,
            Utility = 55.30,
        };

        List<KeepReforgeStatLine> currentStats = KeepReforgeService.GetCurrentStatLines(item);

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(item, currentStats);

        Assert.True(result.success, result.error);
        Assert.Equal(55.33, result.finalUtility);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCurrentStatLines_DefaultsAllSkillsToLocked()
    {
        var item = new DbInventoryItem
        {
            Name = "Skillful Helm",
            Level = 50,
            Item_Type = (int)eInventorySlot.HeadArmor,
            Object_Type = (int)eObjectType.Scale,
            Bonus1Type = (int)eProperty.AllSkills,
            Bonus1 = 3,
            Utility = 15,
        };

        List<KeepReforgeStatLine> currentStats = KeepReforgeService.GetCurrentStatLines(item);

        Assert.Single(currentStats);
        Assert.True(currentStats[0].locked);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_RejectsLockedStatChangedFromOriginalValue()
    {
        var item = new DbInventoryItem
        {
            Name = "Bound Helm",
            Level = 50,
            Item_Type = (int)eInventorySlot.HeadArmor,
            Object_Type = (int)eObjectType.Scale,
            Bonus1Type = (int)eProperty.AllSkills,
            Bonus1 = 3,
            Utility = 15,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[]
            {
                new KeepReforgeStatLine
                {
                    property = (int)eProperty.AllSkills,
                    value = 4,
                    locked = true,
                },
            });

        Assert.False(result.success);
        Assert.Contains("original value", result.error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_RejectsMoreStatLinesThanOriginalItemHad()
    {
        var item = new DbInventoryItem
        {
            Name = "Two Slot Helm",
            Level = 50,
            Item_Type = (int)eInventorySlot.HeadArmor,
            Object_Type = (int)eObjectType.Scale,
            Bonus1Type = (int)eProperty.Strength,
            Bonus1 = 3,
            Bonus2Type = (int)eProperty.Constitution,
            Bonus2 = 3,
            Utility = 100,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[]
            {
                new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 3 },
                new KeepReforgeStatLine { property = (int)eProperty.Constitution, value = 3 },
                new KeepReforgeStatLine { property = (int)eProperty.Dexterity, value = 3 },
            });

        Assert.False(result.success);
        Assert.Contains("original slots", result.error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_ChargesUtilityForAcuity()
    {
        var item = new DbInventoryItem
        {
            Name = "Seer Helm",
            Level = 50,
            Item_Type = (int)eInventorySlot.HeadArmor,
            Object_Type = (int)eObjectType.Scale,
            Bonus1Type = (int)eProperty.Acuity,
            Bonus1 = 75,
            Utility = 50,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[] { new KeepReforgeStatLine { property = (int)eProperty.Acuity, value = 75 } });

        Assert.True(result.success, result.error);
        Assert.Equal(50.00, result.finalUtility);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UtilityCalculation_IsSharedByItemTemplateAndGameInventoryItem()
    {
        var template = new DbItemTemplate
        {
            Name = "Vexclaw Style Mitts",
            Level = 50,
            Bonus1Type = (int)eProperty.Resist_Cold,
            Bonus1 = 10,
            Bonus2Type = (int)eProperty.Resist_Spirit,
            Bonus2 = 10,
            Bonus3Type = (int)eProperty.MaxMana,
            Bonus3 = 8,
            Bonus4Type = (int)eProperty.Constitution,
            Bonus4 = 12,
        };

        var inventoryItem = new GameInventoryItem(new DbInventoryItem(template));
        double templateUtility = ItemUtilityCalculator.GetTotalUtility(template);

        Assert.Equal(64.00, Math.Round(templateUtility, 2));
        Assert.Equal(templateUtility, inventoryItem.GetTotalUtility());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_ChargesUtilityForAllArcherySkills()
    {
        var item = new DbInventoryItem
        {
            Name = "Bowmaster Helm",
            Level = 50,
            Item_Type = (int)eInventorySlot.HeadArmor,
            Object_Type = (int)eObjectType.Scale,
            Bonus1Type = (int)eProperty.AllArcherySkills,
            Bonus1 = 10,
            Utility = 50,
        };

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item,
            new[] { new KeepReforgeStatLine { property = (int)eProperty.AllArcherySkills, value = 10 } });

        Assert.True(result.success, result.error);
        Assert.Equal(50.00, result.finalUtility);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eInventorySlot.Cloak)]
    [InlineData(eInventorySlot.Neck)]
    [InlineData(eInventorySlot.Waist)]
    [InlineData(eInventorySlot.LeftBracer)]
    [InlineData(eInventorySlot.RightBracer)]
    [InlineData(eInventorySlot.LeftRing)]
    [InlineData(eInventorySlot.RightRing)]
    [InlineData(eInventorySlot.Jewelry)]
    public void IsEligibleItem_RejectsJewelry(eInventorySlot slot)
    {
        var item = new DbInventoryItem
        {
            Name = $"{slot} of Testing",
            Level = 50,
            Item_Type = (int)slot,
            Object_Type = (int)eObjectType.Magical,
            Bonus1Type = (int)eProperty.Strength,
            Bonus1 = 10,
            Utility = 20,
        };

        bool eligible = KeepReforgeService.IsEligibleItem(item, out string error);

        Assert.False(eligible);
        Assert.Equal("That item type cannot be reforged", error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AssignStats_ClearsInheritedExtraBonusSlot()
    {
        var item = new DbInventoryItem
        {
            Name = "Hidden Cap Greatsword",
            Level = 50,
            Item_Type = (int)eInventorySlot.TwoHandWeapon,
            Object_Type = (int)eObjectType.TwoHandedWeapon,
            ExtraBonusType = (int)eProperty.QuiCapBonus,
            ExtraBonus = 25,
        };

        InvokeAssignStats(
            item,
            new List<KeepReforgeStatLine>
            {
                new() { property = (int)eProperty.Quickness, value = 25 },
            });

        Assert.Equal(0, item.ExtraBonusType);
        Assert.Equal(0, item.ExtraBonus);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetBonusLines_KeepsNegativeAndUnreforgeableBonusesUnlessFiltered()
    {
        var item = CreatePlateItem(bonuses: new[]
        {
            (eProperty.Strength, 15),
            (eProperty.Dexterity, -5),
            (eProperty.MeleeSpeed, 3),
        });

        List<KeepReforgeStatLine> all = KeepReforgeService.GetBonusLines(item: item, reforgeableOnly: false);
        List<KeepReforgeStatLine> reforgeable = KeepReforgeService.GetCurrentStatLines(item: item);

        Assert.Equal(new[] { (int)eProperty.Strength, (int)eProperty.Dexterity, (int)eProperty.MeleeSpeed }, all.Select(line => line.property));
        Assert.Equal(-5, all[1].value);
        Assert.Equal(new[] { (int)eProperty.Strength }, reforgeable.Select(line => line.property));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_SkipsFocusLinesThatTheReforgeKeeps()
    {
        DbInventoryItem staff = CreateFocusStaff();

        KeepReforgeValidationResult result = KeepReforgeService.ValidateStats(
            item: staff,
            requestedStats: KeepReforgeService.GetBonusLines(item: staff, reforgeableOnly: false));

        Assert.True(result.success, result.error);
        Assert.Equal(new[] { (int)eProperty.Intelligence }, result.stats.Select(line => line.property));
        Assert.Equal(new[] { (int)eProperty.AllFocusLevels }, KeepReforgeService.GetKeptLines(item: staff).Select(line => line.property));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(50, true)]
    [InlineData(49, false)]
    [InlineData(0, false)]
    public void TemplateReforgedItem_RequiresFocusLinesToStayAsTheyWere(int focusValue, bool valid)
    {
        DbInventoryItem staff = CreateFocusStaff();
        var source = new JObject
        {
            ["bonus1Type"] = (int)eProperty.Intelligence,
            ["bonus1"] = 15,
            ["bonus2Type"] = (int)eProperty.AllFocusLevels,
            ["bonus2"] = focusValue,
        };

        bool result = TemplateReforgedItem.TryValidate(
            source: source,
            reforgeBase: TemplateReforgedItem.CreateBase(item: staff),
            lines: out _,
            error: out string error);

        Assert.True(result == valid, error);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateReforgedItem_RejectsFocusLinesTheOriginalDidNotHave()
    {
        var item = CreatePlateItem(bonuses: new[] { (eProperty.Strength, 15) });
        var source = new JObject
        {
            ["bonus1Type"] = (int)eProperty.Strength,
            ["bonus1"] = 15,
            ["bonus2Type"] = (int)eProperty.AllFocusLevels,
            ["bonus2"] = 50,
        };

        bool result = TemplateReforgedItem.TryValidate(
            source: source,
            reforgeBase: TemplateReforgedItem.CreateBase(item: item),
            lines: out _,
            error: out _);

        Assert.False(result);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateStats_RejectsStatsBeyondTheOriginalUtility()
    {
        var item = CreatePlateItem(bonuses: new[] { (eProperty.Strength, 15), (eProperty.Resist_Body, 5) });

        KeepReforgeValidationResult withinBudget = KeepReforgeService.ValidateStats(item: item, requestedStats: new[]
        {
            new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 30 },
        });
        KeepReforgeValidationResult overBudget = KeepReforgeService.ValidateStats(item: item, requestedStats: new[]
        {
            new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 30 },
            new KeepReforgeStatLine { property = (int)eProperty.Resist_Body, value = 5 },
        });

        Assert.True(withinBudget.success, withinBudget.error);
        Assert.False(overBudget.success);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_RoundTripsCraftedItemsThroughOneFieldList()
    {
        var source = new JObject
        {
            ["id_nb"] = "crafted_chatlog_1",
            ["name"] = "Reforged Mithril Helm",
            ["quality"] = 99,
            ["reforged"] = true,
            ["bonus2Type"] = (int)eProperty.Strength,
            ["bonus2"] = 15,
        };

        StoredItem stored = Store(source: source);
        var loaded = (Dictionary<string, object>)TemplateItemStorage.Load(stored: JObject.FromObject(stored.Data), slot: 21);

        Assert.Equal("Reforged Mithril Helm", loaded["name"]);
        Assert.Equal(99, loaded["quality"]);
        Assert.Equal(51, loaded["level"]);
        Assert.Equal(true, loaded["reforged"]);
        Assert.Equal((int)eProperty.Strength, loaded["bonus2Type"]);
        Assert.Equal(15, loaded["bonus2"]);
        Assert.Equal(21, loaded["slot"]);
        Assert.Equal("crafted_chatlog_1", loaded["objectId"]);

        // A save's reply loads the same item straight from what it stored, without the JSON.
        var direct = (Dictionary<string, object>)TemplateItemStorage.LoadSaved(stored: stored.Data, slot: 21);
        Assert.Equal(expected: loaded.Count, actual: direct.Count);
        foreach (KeyValuePair<string, object> field in loaded)
            Assert.Equal(expected: field.Value, actual: direct[field.Key]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_KeepsAnUnchangedItemWithoutLookingItUpAgain()
    {
        var previous = new JObject
        {
            ["id_nb"] = "Unique_sold_since",
            [TemplateItemStorage.SnapshotKey] = JObject.FromObject(new AppInventoryItem { id_nb = "Unique_sold_since", name = "Sold Helm" }),
        };

        StoredItem stored = Store(source: new JObject { ["id_nb"] = "Unique_sold_since" }, previous: previous);
        Assert.Same(previous, stored.Data);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateReforgedItem_LoadReturnsTheItemItselfWhenStoredLinesRepeatAProperty()
    {
        var stored = new JObject
        {
            ["id_nb"] = "Unique_repeat",
            ["reforged"] = true,
            ["bonus1Type"] = (int)eProperty.Strength,
            ["bonus1"] = 5,
            ["bonus2Type"] = (int)eProperty.Strength,
            ["bonus2"] = 5,
            [TemplateItemStorage.SnapshotKey] = JObject.FromObject(new AppInventoryItem { id_nb = "Unique_repeat", name = "Helm", bonus1Type = (int)eProperty.Dexterity, bonus1 = 9 }),
            ["base"] = JObject.FromObject(new TemplateReforgeBase { id_nb = "Unique_repeat", name = "Helm", bonuses = new List<TemplateReforgeBonus>() }),
        };

        AppInventoryItem loaded = TemplateReforgedItem.Load(stored);

        Assert.IsNotType<TemplateReforgedItem>(loaded);
        Assert.Equal((int)eProperty.Dexterity, loaded.bonus1Type);
        Assert.Equal(9, loaded.bonus1);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_ReforgesAStoredUniqueAgainstItsStoredRecordOnceTheItemIsGone()
    {
        JObject previous = CreateStoredUnique(id_nb: "Unique_gone");
        var withinBudget = new JObject
        {
            ["id_nb"] = "Unique_gone",
            ["reforged"] = true,
            ["bonus1Type"] = (int)eProperty.Dexterity,
            ["bonus1"] = 15,
        };
        var overBudget = new JObject
        {
            ["id_nb"] = "Unique_gone",
            ["reforged"] = true,
            ["bonus1Type"] = (int)eProperty.Dexterity,
            ["bonus1"] = 30,
        };

        StoredItem accepted = Store(source: withinBudget, previous: previous);
        StoredItem rejected = Store(source: overBudget, previous: previous);

        Assert.Null(accepted.ReforgeRejection);
        Assert.False(accepted.Missing);
        var data = Assert.IsType<JObject>(accepted.Data);
        Assert.True(TemplateReforgedItem.IsReforged(data: data));
        Assert.Equal((int)eProperty.Dexterity, data["bonus1Type"]!.Value<int>());
        Assert.NotNull(data[TemplateItemStorage.SnapshotKey]);
        Assert.NotNull(data[TemplateItemStorage.BaseKey]);

        // A rejected reforge keeps the item, unreforged, and says why rather than failing the save.
        Assert.Contains("utility", rejected.ReforgeRejection);
        var kept = Assert.IsType<JObject>(rejected.Data);
        Assert.False(TemplateReforgedItem.IsReforged(data: kept));
        Assert.NotNull(kept[TemplateItemStorage.SnapshotKey]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasBreadcrumb_FindsTheKeepReforgeMarker()
    {
        var item = new DbInventoryItem();
        item.AddBreadcrumb("Keep Reforged");

        Assert.True(item.HasBreadcrumb(message: "keep reforged"));
        Assert.False(item.HasBreadcrumb(message: "Enhanced"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_FindsAStoredUniqueMovedToAnotherSlot()
    {
        JObject stored = CreateStoredUnique(id_nb: "Unique_moved_ring");

        StoredItem kept = StoreAt(
            source: new JObject { ["id_nb"] = "Unique_moved_ring" },
            stored: new Dictionary<int, JToken> { [(int)eInventorySlot.LeftRing] = stored, [(int)eInventorySlot.Cloak] = "plain_cloak" },
            sentIds: new Dictionary<int, string> { [SavedSlot] = "Unique_moved_ring" });

        Assert.False(condition: kept.Missing);
        Assert.Same(expected: stored, actual: kept.Data);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void IsGenerated_FollowsEveryKindOfRandomDropThroughTheKeepForgeCopy()
    {
        var regular = new DbItemUnique { Name = "Regular", PackageID = GeneratedUniqueItem.GeneratedPackageId, Description = GeneratedUniqueItem.GeneratedDescriptionMarker + "Wizard" };
        var endgame = new DbItemUnique { Name = "Endgame", PackageID = GeneratedUniqueItem.EndgamePackageId, Description = GeneratedUniqueItem.EndgameDescriptionMarker + "Wizard" };
        var beforePackageIds = new DbItemUnique { Name = "Before package ids", Description = GeneratedUniqueItem.GeneratedDescriptionMarker + "Wizard" };

        foreach (DbItemUnique drop in new[] { regular, endgame, beforePackageIds })
        {
            // The keep forge copies its source into a new unique item and prepends its own description line.
            var forged = new DbInventoryItem(template: new DbItemUnique(template: drop));
            InvokePrependReforgeDescription(item: forged, keepName: "Caer Benowyc");

            Assert.StartsWith("Reforged in Caer Benowyc.\n", forged.Description);
            Assert.True(GeneratedUniqueItem.IsGenerated(template: forged.Template), drop.Name);
        }

        var forgedCraft = new DbInventoryItem(template: new DbItemUnique(template: new DbItemUnique { Name = "Crafted" }));
        InvokePrependReforgeDescription(item: forgedCraft, keepName: "Caer Benowyc");
        Assert.False(GeneratedUniqueItem.IsGenerated(template: forgedCraft.Template));
    }

    private static void InvokePrependReforgeDescription(DbInventoryItem item, string keepName)
    {
        typeof(KeepReforgeService)
            .GetMethod("PrependReforgeDescription", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { item, new DbKeepReforgeOrder { KeepName = keepName } });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_KeepsTheLastGoodReforgeWhenAnEditIsRefused()
    {
        JObject goodReforge = CreateStoredUnique(id_nb: "Unique_kept");
        goodReforge["reforged"] = true;
        goodReforge["bonus1Type"] = (int)eProperty.Dexterity;
        goodReforge["bonus1"] = 15;
        var overBudget = new JObject
        {
            ["id_nb"] = "Unique_kept",
            ["reforged"] = true,
            ["bonus1Type"] = (int)eProperty.Dexterity,
            ["bonus1"] = 30,
        };

        StoredItem stored = Store(source: overBudget, previous: goodReforge);

        Assert.Same(goodReforge, stored.Data);
        Assert.True(stored.KeptPreviousReforge);
        Assert.True(stored.Corrected);
        Assert.Contains("utility", stored.ReforgeRejection);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_KeepsEachRingsOwnReforgeWhenTwoCopiesAreReforgedDifferently()
    {
        JObject leftRing = CreateStoredUnique(id_nb: "Unique_twin_ring");
        leftRing["reforged"] = true;
        leftRing["bonus1Type"] = (int)eProperty.Dexterity;
        leftRing["bonus1"] = 15;
        JObject rightRing = CreateStoredUnique(id_nb: "Unique_twin_ring");
        rightRing["reforged"] = true;
        rightRing["bonus1Type"] = (int)eProperty.Constitution;
        rightRing["bonus1"] = 15;
        var overBudget = new JObject
        {
            ["id_nb"] = "Unique_twin_ring",
            ["reforged"] = true,
            ["bonus1Type"] = (int)eProperty.Dexterity,
            ["bonus1"] = 30,
        };

        StoredItem inRightSlot = StoreInSlot(source: overBudget, previousInSlot: rightRing, previous: new JToken[] { leftRing, rightRing });
        StoredItem slotUnknown = StoreInSlot(source: overBudget, previousInSlot: null, previous: new JToken[] { leftRing, rightRing });

        Assert.Same(expected: rightRing, actual: inRightSlot.Data);
        Assert.True(condition: inRightSlot.KeptPreviousReforge);
        // With two reforges to choose from and none in this slot, neither is guessed at.
        Assert.False(condition: slotUnknown.KeptPreviousReforge);
        Assert.False(condition: TemplateReforgedItem.IsReforged(data: Assert.IsType<JObject>(@object: slotUnknown.Data)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_LeavesAPlainSlotPlainWhenItsTwinIsReforged()
    {
        JObject leftRing = CreateStoredUnique(id_nb: "Unique_plain_twin");
        leftRing["reforged"] = true;
        leftRing["bonus1Type"] = (int)eProperty.Dexterity;
        leftRing["bonus1"] = 15;
        JObject rightRing = CreateStoredUnique(id_nb: "Unique_plain_twin");
        var overBudget = new JObject
        {
            ["id_nb"] = "Unique_plain_twin",
            ["reforged"] = true,
            ["bonus1Type"] = (int)eProperty.Dexterity,
            ["bonus1"] = 30,
        };

        StoredItem stored = StoreInSlot(source: overBudget, previousInSlot: rightRing, previous: new JToken[] { leftRing, rightRing });

        Assert.False(condition: stored.KeptPreviousReforge);
        Assert.False(condition: TemplateReforgedItem.IsReforged(data: Assert.IsType<JObject>(@object: stored.Data)));
        Assert.NotNull(@object: stored.ReforgeRejection);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TemplateItemStorage_ANewCopyDoesNotTakeTheReforgeOfACopyStillInTheTemplate()
    {
        JObject leftRing = CreateStoredUnique(id_nb: "Unique_new_copy");
        leftRing["reforged"] = true;
        leftRing["bonus1Type"] = (int)eProperty.Dexterity;
        leftRing["bonus1"] = 15;
        var overBudget = new JObject
        {
            ["id_nb"] = "Unique_new_copy",
            ["reforged"] = true,
            ["bonus1Type"] = (int)eProperty.Dexterity,
            ["bonus1"] = 30,
        };
        const int leftSlot = SavedSlot + 1;

        // The left ring is still saved in its slot, so its reforge is its own, not the new copy's.
        StoredItem stillThere = StoreAt(
            source: overBudget,
            stored: new Dictionary<int, JToken> { [leftSlot] = leftRing },
            sentIds: new Dictionary<int, string> { [SavedSlot] = "Unique_new_copy", [leftSlot] = "Unique_new_copy" });
        // The left ring has moved to this slot, so its reforge comes with it.
        StoredItem moved = StoreAt(
            source: overBudget,
            stored: new Dictionary<int, JToken> { [leftSlot] = leftRing },
            sentIds: new Dictionary<int, string> { [SavedSlot] = "Unique_new_copy" });

        Assert.False(condition: stillThere.KeptPreviousReforge);
        Assert.False(condition: TemplateReforgedItem.IsReforged(data: Assert.IsType<JObject>(@object: stillThere.Data)));
        Assert.True(condition: moved.KeptPreviousReforge);
        Assert.Same(expected: leftRing, actual: moved.Data);
    }

    private const int SavedSlot = 1;

    /// <summary>Saves <paramref name="source"/> into an empty slot, with <paramref name="previous"/> stored in other slots this save no longer holds.</summary>
    private static StoredItem Store(JObject source, params JToken[] previous)
    {
        return StoreInSlot(source: source, previousInSlot: null, previous: previous);
    }

    /// <summary>Saves <paramref name="source"/> into a slot that stored <paramref name="previousInSlot"/>, with <paramref name="previous"/> in other slots.</summary>
    private static StoredItem StoreInSlot(JObject source, JToken previousInSlot, params JToken[] previous)
    {
        Dictionary<int, JToken> stored = new();
        int otherSlot = SavedSlot + 1;
        foreach (JToken item in previous)
        {
            if (!ReferenceEquals(objA: item, objB: previousInSlot))
                stored[otherSlot++] = item;
        }

        if (previousInSlot != null)
            stored[SavedSlot] = previousInSlot;

        return StoreAt(source: source, stored: stored, sentIds: new Dictionary<int, string> { [SavedSlot] = source["id_nb"]?.ToString() });
    }

    private static StoredItem StoreAt(JObject source, Dictionary<int, JToken> stored, Dictionary<int, string> sentIds)
    {
        Dictionary<int, JObject> sent = new(sentIds.Count);
        foreach (KeyValuePair<int, string> sentId in sentIds)
            sent[sentId.Key] = sentId.Key == SavedSlot ? source : new JObject { ["id_nb"] = sentId.Value };

        TemplateSaveContext context = new(stored: stored, sent: sent);
        return TemplateItemStorage.Complete(
            pending: TemplateItemStorage.Prepare(source: source, slot: SavedSlot, context: context),
            lookup: null);
    }

    private static JObject CreateStoredUnique(string id_nb)
    {
        return new JObject
        {
            ["id_nb"] = id_nb,
            [TemplateItemStorage.SnapshotKey] = JObject.FromObject(new AppInventoryItem { id_nb = id_nb, name = "Gone Helm", object_type = (int)eObjectType.Plate, level = 50, unique = true }),
            [TemplateItemStorage.BaseKey] = JObject.FromObject(new TemplateReforgeBase
            {
                id_nb = id_nb,
                name = "Gone Helm",
                objectType = (int)eObjectType.Plate,
                level = 50,
                utility = 10,
                bonuses = new List<TemplateReforgeBonus> { new() { type = (int)eProperty.Strength, value = 15 } },
            }),
        };
    }

    private static DbInventoryItem CreateFocusStaff()
    {
        return new DbInventoryItem
        {
            Name = "Focus Staff",
            Level = 50,
            Item_Type = (int)eInventorySlot.TwoHandWeapon,
            Object_Type = (int)eObjectType.Staff,
            Bonus1Type = (int)eProperty.AllFocusLevels,
            Bonus1 = 50,
            Bonus2Type = (int)eProperty.Intelligence,
            Bonus2 = 15,
            Utility = 10,
        };
    }

    private static DbInventoryItem CreatePlateItem((eProperty property, int value)[] bonuses)
    {
        var template = new DbItemTemplate
        {
            Id_nb = "reforge_test_plate",
            Object_Type = (int)eObjectType.Plate,
            Level = 50,
            Bonus1Type = bonuses.Length > 0 ? (int)bonuses[0].property : 0,
            Bonus1 = bonuses.Length > 0 ? bonuses[0].value : 0,
            Bonus2Type = bonuses.Length > 1 ? (int)bonuses[1].property : 0,
            Bonus2 = bonuses.Length > 1 ? bonuses[1].value : 0,
            Bonus3Type = bonuses.Length > 2 ? (int)bonuses[2].property : 0,
            Bonus3 = bonuses.Length > 2 ? bonuses[2].value : 0,
        };
        double utility = 0;
        foreach ((eProperty property, int value) in bonuses)
            utility += KeepReforgeService.GetUtility(property: (int)property, value: value);
        template.Utility = utility;
        return new DbInventoryItem(template);
    }

    private static void InvokeAssignStats(DbInventoryItem item, List<KeepReforgeStatLine> stats)
    {
        typeof(KeepReforgeService)
            .GetMethod("AssignStats", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { item, stats });
    }

    private static void InvokeApplyReforgeProcUpgrade(DbInventoryItem item, bool alreadyApplied)
    {
        typeof(KeepReforgeService)
            .GetMethod("ApplyReforgeProcUpgrade", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { item, alreadyApplied });
    }

    private static Spell CreateSpell(int spellId, string name, eSpellType spellType, double value, int durationSeconds, eSpellTarget target = eSpellTarget.SELF, double damage = 0, int radius = 0)
    {
        return new Spell(new DbSpell
        {
            SpellID = spellId,
            Name = name,
            Target = target.ToString(),
            Type = spellType.ToString(),
            Damage = damage,
            Value = value,
            DamageType = (int)eDamageType.Natural,
            Duration = durationSeconds,
            Radius = radius
        }, requiredLevel: 1);
    }

    private static void WithIndexedSpells(IReadOnlyCollection<Spell> spells, Action action)
    {
        FieldInfo field = typeof(SkillBase).GetField("m_spellIndex", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingFieldException(nameof(SkillBase), "m_spellIndex");
        var index = (Dictionary<int, Spell>)(field.GetValue(null)
            ?? throw new InvalidOperationException("SkillBase spell index was not initialized."));

        var previousValues = new Dictionary<int, Spell>();
        foreach (Spell spell in spells)
        {
            if (index.TryGetValue(spell.ID, out Spell? existing) && existing != null)
                previousValues[spell.ID] = existing;
        }

        try
        {
            foreach (Spell spell in spells)
                index[spell.ID] = spell;

            action();
        }
        finally
        {
            foreach (Spell spell in spells)
            {
                if (previousValues.TryGetValue(spell.ID, out Spell? previous) && previous != null)
                    index[spell.ID] = previous;
                else
                    index.Remove(spell.ID);
            }
        }
    }
}
