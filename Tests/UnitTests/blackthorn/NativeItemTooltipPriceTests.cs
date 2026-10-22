using System.Globalization;
using System.Collections.Generic;
using System.Text;
using DOL.Database;
using DOL.GS;
using DOL.Language;

namespace DOL.UnitTests.Blackthorn;

[CollectionDefinition("Native tooltip translations", DisableParallelization = true)]
public sealed class NativeTooltipTranslationCollection { }

[Collection("Native tooltip translations")]
public sealed class NativeItemTooltipPriceTests
{
    private static DbInventoryItem Item(long price, int count = 1, int packSize = 1) =>
        new(new DbItemTemplate { Price = price, PackSize = packSize, IsDropable = true }) { Count = count };

    private static GameClient TooltipClient() => new(null)
    {
        Account = new DbAccount { Name = "native-tooltip-tests", Language = "EN", Characters = [] }
    };

    private static string[] StatsFields(DbInventoryItem item) =>
        NativeItemTooltipPrice.BuildStatsResponse(9, 40, item, 50, TooltipClient()).Trim('(', ')').Split(' ');

    private static string Decode(string hex) => hex == "-" ? "" : new UTF8Encoding(false, true).GetString(Convert.FromHexString(hex));

    [Fact]
    public void StatsProtocolHasIndependentEmptyFieldsAndPreservesPrice()
    {
        Assert.Equal("(BTItemInfo3 9 40 0 0 0 0 0 0 0 0 - 0 -)",
            NativeItemTooltipPrice.BuildStatsResponse(9, 40, null!, 50, TooltipClient()));
        Assert.Equal("(BTItemInfo3 9 40 1 1 0 0 0 1 0 0 - 0 -)",
            NativeItemTooltipPrice.BuildStatsResponse(9, 40, Item(200), 50, TooltipClient()));
    }

    [Fact]
    public void StatsIncludesEveryBonusSlotAndExtraBonus()
    {
        var item = new StatsProbe();
        for (int i = 1; i <= 10; i++)
        {
            typeof(DbInventoryItem).GetProperty("Bonus" + i + "Type")!.SetValue(item, i);
            typeof(DbInventoryItem).GetProperty("Bonus" + i)!.SetValue(item, i * 2);
        }
        item.ExtraBonusType = 11;
        item.ExtraBonus = 22;
        string[] fields = StatsFields(item);
        Assert.Equal("0", fields[12]);
        string[] lines = Decode(fields[13]).Split('\n');
        Assert.Equal(11, lines.Length);
        for (int i = 1; i <= 11; i++)
            Assert.Equal($"{i}:{i * 2}", lines[i - 1]);
    }

    [Theory]
    [InlineData(eProperty.Strength, 15)]
    [InlineData(eProperty.Resist_Heat, 7)]
    [InlineData(eProperty.Focus_Darkness, 50)]
    [InlineData(eProperty.StatCapBonus_First, 5)]
    [InlineData(eProperty.ResCapBonus_First, 2)]
    [InlineData(eProperty.Skill_Sword, 4)]
    [InlineData(eProperty.PowerPool, 8)]
    public void StatsReusesDelveNamesValuesUnitsAndFocus(eProperty property, int value)
    {
        using var language = LanguageMgr.UseTestDouble(new TooltipLanguage());
        var item = new AuthoritativeStatsProbe { Bonus1Type = (int)property, Bonus1 = value };
        string expected = item.ExpectedLine(TooltipClient(), property, value);
        Assert.Equal(expected, Decode(StatsFields(item)[13]));
        if (property == eProperty.Resist_Heat || property == eProperty.ResCapBonus_First)
            Assert.Contains("%", expected);
        if (property == eProperty.Focus_Darkness)
            Assert.Contains("50 lvls", expected);
    }

    [Fact]
    public void StatsDoesNotInventZeroBonuses()
    {
        var item = new StatsProbe { Bonus1Type = 1, Bonus1 = 0, ExtraBonusType = 0, ExtraBonus = 5 };
        Assert.Equal("-", StatsFields(item)[13]);
    }

    [Fact]
    public void StatsBoundsWholeLinesAndDescriptionIndependently()
    {
        var item = new StatsProbe
        {
            Description = new string('a', 299) + "\ud83d\udde1",
            Bonus1Type = 1, Bonus1 = 1, Bonus2Type = 2, Bonus2 = 2,
            LongLine = new string('\u00e9', 295)
        };
        string[] fields = StatsFields(item);
        Assert.Equal("1", fields[10]);
        Assert.Equal(new string('a', 299), Decode(fields[11]));
        Assert.Equal("1", fields[12]);
        Assert.Equal(new string('\u00e9', 295) + "\n", Decode(fields[13]));
        Assert.True(string.Join(" ", fields).Length < 2048);
        Assert.Equal("0", NativeItemTooltipPrice.BuildInfoResponse(9, 40, item, 50).Split(' ')[10]);
    }

    [Fact]
    public void StatsRejectsOversizedFirstLineRatherThanShowingPartialNumber()
    {
        var item = new StatsProbe { Bonus1Type = 1, Bonus1 = 20, LongLine = new string('a', 599) + "20" };
        string[] fields = StatsFields(item);
        Assert.Equal("1", fields[12]);
        Assert.Equal("-", fields[13]);
    }

    [Theory]
    [InlineData("DAMAGE_ADD", 1, "Spellcraft Damage Add")]
    [InlineData("unknown", 1, "Spellcraft Damage Shield")]
    [InlineData("", 2, "Spellcraft Health Regeneration")]
    public void EnhancementSelectionPreservesPassivePrecedenceAndSlotFallback(string passive, int slot, string expectedName)
    {
        var item = Item(200);
        item.Name = "test";
        item.ItemData = new DbItemData();
        var metadata = new ItemMetadata();
        metadata.AdditionalData.SpellcraftEnhancementTier = 1;
        metadata.AdditionalData.SpellcraftEnhancementPassive = passive;
        metadata.AdditionalData.SpellcraftEnhancementSpellSlot = slot;
        item.ItemData.SetMetadata(metadata);
        var spell = Assert.Single(SpellCrafting.GetSpellcraftEnhancementSpells(item));
        Assert.Equal(expectedName + " test", spell.Name);
    }

    private sealed class StatsProbe : GameInventoryItem
    {
        internal string? LongLine;
        internal StatsProbe() : base(new DbItemTemplate { IsDropable = true }) { }
        protected override void WriteBonusLine(List<string> list, GameClient client, int type, int value) =>
            list.Add(LongLine ?? $"{type}:{value}");
        protected override void WriteFocusLine(List<string> list, int type, int value) { }
    }

    private sealed class AuthoritativeStatsProbe : GameInventoryItem
    {
        internal AuthoritativeStatsProbe() : base(new DbItemTemplate { IsDropable = true }) { }
        internal string ExpectedLine(GameClient client, eProperty type, int value)
        {
            var lines = new List<string>();
            WriteBonusLine(lines, client, (int)type, value);
            WriteFocusLine(lines, (int)type, value);
            string result = Assert.Single(lines);
            int separator = result.IndexOf(" | ", StringComparison.Ordinal);
            return separator < 0 ? result : result.Substring(separator + 3);
        }
    }

    private sealed class TooltipLanguage : LanguageMgr
    {
        protected override bool TryGetRawTranslation(out DbLanguageSystem translationObject, string language, string id)
        {
            translationObject = new DbLanguageSystem
            {
                TranslationId = id,
                Text = id.EndsWith(".PowerPool", StringComparison.Ordinal) ? "% of power pool" : "pts"
            };
            translationObject.PrepareForFormatting();
            return true;
        }
    }

    [Theory]
    [InlineData(101, 3, 2, 50, 75)]
    [InlineData(1, 1, 1, 50, 1)]
    [InlineData(1, 3, 2, 50, 1)]
    [InlineData(100, 0, 0, 50, 50)]
    [InlineData(100, 5, 1, 75, 375)]
    public void AppraisalMatchesMerchantRounding(long price, int count, int packSize, int ratio, long expected)
    {
        Assert.Equal(expected, NativeItemTooltipPrice.CalculateAppraisal(Item(price, count, packSize), ratio));
    }

    [Fact]
    public void ResponseDistinguishesUnavailableUnsellableLockedAndWorthless()
    {
        Assert.Equal("(BTItemPrice1 9 40 0 0 0 0 0 0 0)", NativeItemTooltipPrice.BuildResponse(9, 40, null!, 50));
        var item = Item(100, 3);
        item.IsDropable = false;
        Assert.Equal("(BTItemPrice1 9 40 2 3 0 0 0 0 0)", NativeItemTooltipPrice.BuildResponse(9, 40, item, 50));
        item.IsLocked = true;
        Assert.Equal("(BTItemPrice1 9 40 3 3 0 0 0 0 0)", NativeItemTooltipPrice.BuildResponse(9, 40, item, 50));
        item.IsLocked = false;
        item.IsDropable = true;
        item.Price = 0;
        Assert.Equal("(BTItemPrice1 9 40 4 3 0 0 0 0 0)", NativeItemTooltipPrice.BuildResponse(9, 40, item, 50));
    }

    [Fact]
    public void HousingUsesActualFullRefundRatherThanStackAppraisal()
    {
        var item = Item(123456, 3);
        item.PackageID = "PlayerHousing";
        Assert.Equal("(BTItemPrice1 19 40 1 3 0 0 12 34 56)", NativeItemTooltipPrice.BuildResponse(19, 40, item, 50));
    }

    [Fact]
    public void ResponsePreservesLargePricesAndUsesAsciiUnderAnyCulture()
    {
        CultureInfo saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
            var item = Item(1234567890123);
            Assert.Equal("(BTItemPrice1 4294967295 79 1 1 123 456 789 1 23)",
                NativeItemTooltipPrice.BuildResponse(uint.MaxValue, 79, item, 100));
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public void InfoUsesEmptyDescriptionSentinelForMissingItem()
    {
        Assert.Equal("(BTItemInfo2 9 40 0 0 0 0 0 0 0 0 -)",
            NativeItemTooltipPrice.BuildInfoResponse(9, 40, null!, 50));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    public void InfoUsesEmptyDescriptionSentinel(string? description)
    {
        var item = Item(200);
        item.Description = description;
        Assert.Equal("(BTItemInfo2 9 40 1 1 0 0 0 1 0 0 -)",
            NativeItemTooltipPrice.BuildInfoResponse(9, 40, item, 50));
    }

    [Theory]
    [InlineData("Forged beneath the mountain.")]
    [InlineData("\u00c9p\u00e9e \u795e\u5668 \ud83d\udde1\ufe0f")]
    [InlineData("{{!color=255,0,0,255}}\r\nLore (BTItemInfo2)\t\0\u0001")]
    public void InfoTransportsDescriptionAsExactUtf8Data(string description)
    {
        var item = Item(200);
        item.Description = description;
        string response = NativeItemTooltipPrice.BuildInfoResponse(9, 40, item, 50);
        Assert.Equal("(BTItemInfo2 9 40 1 1 0 0 0 1 0 0 "
            + Convert.ToHexString(Encoding.UTF8.GetBytes(description)) + ")", response);
        Assert.Equal("(BTItemPrice1 9 40 1 1 0 0 0 1 0)",
            NativeItemTooltipPrice.BuildResponse(9, 40, item, 50));
    }

    [Theory]
    [InlineData(600, "", false)]
    [InlineData(600, "Z", true)]
    [InlineData(599, "\u00e9", true)]
    [InlineData(598, "\u00e9", false)]
    [InlineData(597, "\ud83d\udde1", true)]
    [InlineData(596, "\ud83d\udde1", false)]
    [InlineData(599, "\u795e", true)]
    [InlineData(10000, "", true)]
    public void InfoBoundsDescriptionAtCompleteUnicodeCharacters(int asciiLength, string suffix, bool truncated)
    {
        var item = Item(long.MaxValue);
        string description = new string('a', asciiLength) + suffix;
        item.Description = description;
        string response = NativeItemTooltipPrice.BuildInfoResponse(uint.MaxValue, 79, item, 1);
        Assert.True(response.Length < 2048);
        string[] fields = response.Trim('(', ')').Split(' ');
        Assert.Equal(truncated ? "1" : "0", fields[10]);
        byte[] bytes = Convert.FromHexString(fields[11]);
        Assert.True(bytes.Length <= NativeItemTooltipPrice.MaxDescriptionBytes);
        string decoded = new UTF8Encoding(false, true).GetString(bytes);
        Assert.StartsWith(decoded, description);
        if (!truncated)
            Assert.Equal(description, decoded);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(13, true)]
    [InlineData(21, true)]
    [InlineData(38, true)]
    [InlineData(40, true)]
    [InlineData(79, true)]
    [InlineData(0, false)]
    [InlineData(14, false)]
    [InlineData(39, false)]
    [InlineData(80, false)]
    [InlineData(250, false)]
    public void RequestOnlyAllowsPersonalEquipmentAndBackpack(int slot, bool expected)
    {
        Assert.Equal(expected, NativeItemTooltipPrice.IsSupportedSlot(slot));
    }
}
