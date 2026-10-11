using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class SpellcraftEnhancementPreviewTests
{
    [Fact]
    public void Preview_UsesRecipientSkillsInsteadOfCrafterSkills()
    {
        GamePlayer crafter = CreatePlayer(eCharacterClass.Valewalker);
        GamePlayer recipient = CreatePlayer(eCharacterClass.Champion);
        crafter.ItemBonus[eProperty.Skill_Arboreal] = 0;
        recipient.ItemBonus[eProperty.Skill_Arboreal] = 0;
        recipient.ItemBonus[eProperty.Skill_Blades] = 0;

        GameInventoryItem armor = CreateArmor("first");
        crafter.TempProperties.SetProperty(SpellCrafting.SC_ENHANCE_PROPERTY(1, armor), eProperty.Skill_Arboreal);
        EnhancementPreview preview = Preview(crafter, recipient, armor);

        Assert.Equal(SkillBase.GetPropertyName(eProperty.Skill_Blades), preview.statToAdd);
        Assert.Equal(3, preview.statToAddValue);
    }

    [Fact]
    public void Preview_UsesRecipientMainStatsAndExistingBonuses()
    {
        GamePlayer crafter = CreatePlayer(eCharacterClass.Valewalker);
        GamePlayer recipient = CreatePlayer(eCharacterClass.Champion);
        crafter.ItemBonus[eProperty.Intelligence] = 0;
        recipient.ItemBonus[eProperty.Strength] = 0;
        recipient.ItemBonus[eProperty.Intelligence] = 0;

        EnhancementPreview preview = Preview(crafter, recipient, CreateArmor("first"));

        Assert.Equal(SkillBase.GetPropertyName(eProperty.Strength), preview.statToAdd);
        Assert.True(preview.statToAddValue > 1);
    }

    [Fact]
    public void Preview_SelfEnhancementFallsBackToCrafter()
    {
        GamePlayer crafter = CreatePlayer(eCharacterClass.Valewalker);
        crafter.ItemBonus[eProperty.Skill_Arboreal] = 0;

        EnhancementPreview preview = Preview(crafter, null, CreateArmor("first"));

        Assert.Equal(SkillBase.GetPropertyName(eProperty.Skill_Arboreal), preview.statToAdd);
    }

    [Fact]
    public void Preview_CachePreservesAmountAndDoesNotLeakBetweenRecipients()
    {
        GamePlayer crafter = CreatePlayer(eCharacterClass.Valewalker);
        GamePlayer champion = CreatePlayer(eCharacterClass.Champion);
        GamePlayer valewalker = CreatePlayer(eCharacterClass.Valewalker);
        champion.ItemBonus[eProperty.Skill_Blades] = 0;
        valewalker.ItemBonus[eProperty.Skill_Arboreal] = 0;
        GameInventoryItem armor = CreateArmor("first");

        EnhancementPreview first = Preview(crafter, champion, armor);
        EnhancementPreview repeated = Preview(crafter, champion, armor);
        EnhancementPreview otherRecipient = Preview(crafter, valewalker, armor);

        Assert.Equal(first.statToAdd, repeated.statToAdd);
        Assert.Equal(3, repeated.statToAddValue);
        Assert.Equal(SkillBase.GetPropertyName(eProperty.Skill_Arboreal), otherRecipient.statToAdd);
    }

    [Fact]
    public void Preview_CacheDoesNotLeakBetweenItemsWithTheSameTemplate()
    {
        GamePlayer crafter = CreatePlayer(eCharacterClass.Valewalker);
        GamePlayer recipient = CreatePlayer(eCharacterClass.Champion);
        recipient.ItemBonus[eProperty.Skill_Blades] = 0;
        EnhancementPreview first = Preview(crafter, recipient, CreateArmor("first"));
        recipient.ItemBonus[eProperty.Skill_Blades] = 500;
        recipient.ItemBonus[eProperty.Skill_Blunt] = 0;

        EnhancementPreview second = Preview(crafter, recipient, CreateArmor("second"));

        Assert.Equal(SkillBase.GetPropertyName(eProperty.Skill_Blades), first.statToAdd);
        Assert.Equal(SkillBase.GetPropertyName(eProperty.Skill_Blunt), second.statToAdd);
    }

    [Fact]
    public void Preview_RecalculatesAmountWhenCrafterEffectivenessChanges()
    {
        GamePlayer crafter = CreatePlayer(eCharacterClass.Valewalker);
        GamePlayer recipient = CreatePlayer(eCharacterClass.Champion);
        recipient.ItemBonus[eProperty.Skill_Blades] = 0;
        GameInventoryItem armor = CreateArmor("first");
        EnhancementPreview first = Preview(crafter, recipient, armor);
        EnhancementPreview lessEffective = new() { Tier = 1, EffectiveTierDifference = 2 };

        SpellCrafting.PopulateSpellcraftStatPreview(crafter, recipient, armor, lessEffective);

        Assert.Equal(first.statToAdd, lessEffective.statToAdd);
        Assert.Equal(3, first.statToAddValue);
        Assert.Equal(2, lessEffective.statToAddValue);
    }

    private static EnhancementPreview Preview(GamePlayer crafter, GamePlayer? recipient, GameInventoryItem item)
    {
        EnhancementPreview preview = new() { Tier = 1, EffectiveTierDifference = 1 };
        SpellCrafting.PopulateSpellcraftStatPreview(crafter, recipient!, item, preview);
        return preview;
    }

    private static GamePlayer CreatePlayer(eCharacterClass characterClass)
    {
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "preview-test", Language = "EN", Characters = [] }
        };
        GamePlayer player = new(client, new DbCoreCharacter { Level = 10, Name = "preview-test" });
        Assert.True(player.SetCharacterClass((int)characterClass));
        for (int property = 1; property <= (int)eProperty.Skill_Last; property++)
            player.ItemBonus[(eProperty)property] = 500;
        return player;
    }

    private static GameInventoryItem CreateArmor(string objectId)
    {
        return new GameInventoryItem(new DbInventoryItem
        {
            ObjectId = objectId,
            Id_nb = "preview-test-armor",
            Name = "preview test armor",
            Object_Type = (int)eObjectType.Reinforced,
            Item_Type = (int)eInventorySlot.TorsoArmor,
            Level = 10,
            Quality = 94,
            MaxCount = 1
        });
    }
}
