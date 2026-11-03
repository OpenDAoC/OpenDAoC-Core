using DOL.Database;
using DOL.GS;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class FeatureFlagServiceTests
{
    // --- Key mapping ---

    [Fact]
    [Trait("Category", "Unit")]
    public void ValidateMappings_AllEnumMembersMappedUniquely()
    {
        Assert.True(FeatureFlagService.ValidateMappings());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SupportedFlags_ContainsEveryEnumMemberExactlyOnce()
    {
        FeatureFlagKey[] enumMembers = Enum.GetValues<FeatureFlagKey>();
        Assert.Equal(enumMembers.Length, FeatureFlagService.SupportedFlags.Count);
        Assert.Equal(enumMembers.Length, FeatureFlagService.SupportedFlags.Distinct().Count());
        foreach (FeatureFlagKey flag in enumMembers)
            Assert.Contains(flag, FeatureFlagService.SupportedFlags);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetKey_ReturnsStableLowercaseKeys()
    {
        Assert.Equal("new-crafting-ui", FeatureFlagService.GetKey(FeatureFlagKey.NewCraftingUi));
        Assert.Equal("improved-quest-tracker", FeatureFlagService.GetKey(FeatureFlagKey.ImprovedQuestTracker));
        Assert.Equal("bypass-staff-login", FeatureFlagService.GetKey(FeatureFlagKey.BypassStaffLogin));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryGetFlagKey_ResolvesKnownKeys()
    {
        Assert.True(FeatureFlagService.TryGetFlagKey("new-crafting-ui", out FeatureFlagKey flag));
        Assert.Equal(FeatureFlagKey.NewCraftingUi, flag);

        Assert.True(FeatureFlagService.TryGetFlagKey("improved-quest-tracker", out FeatureFlagKey other));
        Assert.Equal(FeatureFlagKey.ImprovedQuestTracker, other);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryGetFlagKey_RejectsUnsupportedKeys()
    {
        Assert.False(FeatureFlagService.TryGetFlagKey("unknown-key", out _));
        Assert.False(FeatureFlagService.TryGetFlagKey(null, out _));
        Assert.False(FeatureFlagService.TryGetFlagKey(string.Empty, out _));
    }

    // --- Snapshot evaluation ---

    [Fact]
    [Trait("Category", "Unit")]
    public void MasterSwitchDisabled_DisablesEveryone()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi, isActive: false, minPrivLevel: 1) },
            characterGrants: new[] { CharacterGrant("new-crafting-ui", "char-a") },
            accountGrants: new[] { AccountGrant("new-crafting-ui", "acc-a") });

        Assert.False(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 10, "char-a"));
        Assert.False(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 10, null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CharacterGrant_EnablesOnlyTheGrantedCharacter()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi) },
            characterGrants: new[] { CharacterGrant("new-crafting-ui", "char-a") });

        Assert.True(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 1, "char-a"));
        Assert.False(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 1, "char-b"));
        Assert.False(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 1, null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AccountGrant_EnablesEveryCharacterOnThatAccount()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.ImprovedQuestTracker) },
            accountGrants: new[] { AccountGrant("improved-quest-tracker", "acc-a") });

        Assert.True(snapshot.IsEnabled(FeatureFlagKey.ImprovedQuestTracker, "acc-a", 1, "char-x"));
        Assert.True(snapshot.IsEnabled(FeatureFlagKey.ImprovedQuestTracker, "acc-a", 1, "char-y"));
        Assert.True(snapshot.IsEnabled(FeatureFlagKey.ImprovedQuestTracker, "acc-a", 1, null));
        Assert.False(snapshot.IsEnabled(FeatureFlagKey.ImprovedQuestTracker, "acc-b", 1, "char-x"));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(2, 5, true)]
    public void PrivilegeThreshold_AppliesAtAndAboveConfiguredLevel(int threshold, int privLevel, bool expected)
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi, minPrivLevel: threshold) });

        Assert.Equal(expected, snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", (uint)privLevel, "char-a"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NoPrivilegeThreshold_DoesNotEnableAnyone()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi) });

        Assert.False(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 10, "char-a"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void OverlappingGrants_RemovalOfOneRuleKeepsAccessFromAnother()
    {
        DbFeatureFlag flag = Flag(FeatureFlagKey.NewCraftingUi);

        FeatureFlagSnapshot withBoth = Snapshot(
            flags: new[] { flag },
            characterGrants: new[] { CharacterGrant("new-crafting-ui", "char-a") },
            accountGrants: new[] { AccountGrant("new-crafting-ui", "acc-a") });

        Assert.True(withBoth.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 1, "char-a"));

        // Removing the character grant (rebuilding without it) must not remove
        // the access supplied by the account grant.
        FeatureFlagSnapshot withoutCharacterGrant = Snapshot(
            flags: new[] { flag },
            accountGrants: new[] { AccountGrant("new-crafting-ui", "acc-a") });

        Assert.True(withoutCharacterGrant.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 1, "char-a"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AccountOnlyEvaluation_IgnoresCharacterGrants()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi) },
            characterGrants: new[] { CharacterGrant("new-crafting-ui", "char-a") });

        Assert.False(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 1, null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Snapshot_IgnoresUnmappedFlagRows()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { new DbFeatureFlag { Key = "not-a-real-flag", IsActive = true, Revision = 1 } });

        Assert.Empty(snapshot.GetConfigurations());
        Assert.False(snapshot.IsEnabled(FeatureFlagKey.NewCraftingUi, "acc-a", 1, null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UnknownEnumValue_EvaluatesDisabled()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi) });

        const FeatureFlagKey unknown = (FeatureFlagKey)999;
        Assert.False(snapshot.IsEnabled(unknown, "acc-a", 10, "char-a"));

        FeatureFlagEvaluation evaluation = snapshot.Evaluate(unknown, "acc-a", 10, "char-a");
        Assert.False(evaluation.Enabled);
        Assert.False(evaluation.IsActive);
        Assert.Empty(evaluation.MatchedRules);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Evaluate_ReportsMatchingRules()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi, minPrivLevel: 3) },
            characterGrants: new[] { CharacterGrant("new-crafting-ui", "char-a") },
            accountGrants: new[] { AccountGrant("new-crafting-ui", "acc-a") });

        FeatureFlagEvaluation evaluation = snapshot.Evaluate(FeatureFlagKey.NewCraftingUi, "acc-a", 4, "char-a");

        Assert.True(evaluation.Enabled);
        Assert.True(evaluation.IsActive);
        Assert.Equal(new[] { "character", "account", "privilege" }, evaluation.MatchedRules);
        Assert.Equal(3, evaluation.MinPrivLevel);
        Assert.Equal("new-crafting-ui", evaluation.Key);
        Assert.Equal("NewCraftingUi", evaluation.EnumName);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Evaluate_MasterSwitchOff_ReportsRulesButStaysDisabled()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi, isActive: false, minPrivLevel: 1) });

        FeatureFlagEvaluation evaluation = snapshot.Evaluate(FeatureFlagKey.NewCraftingUi, "acc-a", 2, null);

        Assert.False(evaluation.Enabled);
        Assert.False(evaluation.IsActive);
        Assert.Equal(new[] { "privilege" }, evaluation.MatchedRules);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Evaluate_NoMatchingRules_ReportsEmptyRules()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi, isActive: true) });

        FeatureFlagEvaluation evaluation = snapshot.Evaluate(FeatureFlagKey.NewCraftingUi, "acc-a", 1, null);

        Assert.False(evaluation.Enabled);
        Assert.Empty(evaluation.MatchedRules);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Revision_AggregatesTheHighestFlagRevision()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[]
            {
                Flag(FeatureFlagKey.NewCraftingUi, revision: 3),
                Flag(FeatureFlagKey.ImprovedQuestTracker, revision: 7)
            });

        Assert.Equal(7, snapshot.Revision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetConfiguration_ReportsGrantCountsAndMetadata()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi, minPrivLevel: 2, revision: 5) },
            characterGrants: new[]
            {
                CharacterGrant("new-crafting-ui", "char-a"),
                CharacterGrant("new-crafting-ui", "char-b")
            },
            accountGrants: new[] { AccountGrant("new-crafting-ui", "acc-a") });

        FeatureFlagConfig config = snapshot.GetConfiguration("new-crafting-ui");

        Assert.NotNull(config);
        Assert.Equal("new-crafting-ui", config.Key);
        Assert.Equal("NewCraftingUi", config.EnumName);
        Assert.True(config.IsActive);
        Assert.Equal(2, config.MinPrivLevel);
        Assert.Equal(2, config.CharacterGrantCount);
        Assert.Equal(1, config.AccountGrantCount);
        Assert.Equal(5, config.Revision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetConfiguration_ReturnsNullForUnsupportedKey()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi) });

        Assert.Null(snapshot.GetConfiguration("unknown-key"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GrantLists_AreReturnedSorted()
    {
        FeatureFlagSnapshot snapshot = Snapshot(
            flags: new[] { Flag(FeatureFlagKey.NewCraftingUi) },
            characterGrants: new[]
            {
                CharacterGrant("new-crafting-ui", "char-b"),
                CharacterGrant("new-crafting-ui", "char-a")
            },
            accountGrants: new[]
            {
                AccountGrant("new-crafting-ui", "B-account"),
                AccountGrant("new-crafting-ui", "a-account")
            });

        Assert.Equal(new[] { "char-a", "char-b" }, snapshot.GetCharacterGrants("new-crafting-ui"));
        Assert.Equal(new[] { "a-account", "B-account" }, snapshot.GetAccountGrants("new-crafting-ui"));
    }

    private static FeatureFlagSnapshot Snapshot(
        IEnumerable<DbFeatureFlag> flags = null,
        IEnumerable<DbFeatureFlagCharacter> characterGrants = null,
        IEnumerable<DbFeatureFlagAccount> accountGrants = null)
    {
        return new FeatureFlagSnapshot(
            flags ?? Array.Empty<DbFeatureFlag>(),
            characterGrants ?? Array.Empty<DbFeatureFlagCharacter>(),
            accountGrants ?? Array.Empty<DbFeatureFlagAccount>());
    }

    private static DbFeatureFlag Flag(FeatureFlagKey key, bool isActive = true, int? minPrivLevel = null, int revision = 1)
    {
        return new DbFeatureFlag
        {
            Key = FeatureFlagService.GetKey(key),
            IsActive = isActive,
            MinPrivLevel = minPrivLevel ?? 0,
            Revision = revision
        };
    }

    private static DbFeatureFlagCharacter CharacterGrant(string key, string characterId)
    {
        return new DbFeatureFlagCharacter { FlagKey = key, CharacterId = characterId };
    }

    private static DbFeatureFlagAccount AccountGrant(string key, string accountName)
    {
        return new DbFeatureFlagAccount { FlagKey = key, AccountName = accountName };
    }
}
