using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using Blackthorn.GS.SpellDirector;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class SpellDirectorXmlLoaderTests
{
    private const string SpellXml = """
        <spell key="director-bolt" version="2" visibility="live" name="Director Bolt" level="17"
               type="DirectDamage" target="ENEMY" icon="123" tooltipId="124" clientEffect="125"
               range="1500" radius="350" value="12.5" damage="87.25" damageType="10"
               concentration="3" duration="11" frequency="25" pulse="4" pulsePower="5"
               power="6" castTime="2.5" recastDelay="9" resurrectHealth="20" resurrectMana="30"
               lifeDrainReturn="40" amnesiaChance="50" instrumentRequirement="2" group="7"
               effectGroup="8" subSpellId="990002" moveCast="true" uninterruptible="true"
               isFocus="true" sharedTimerGroup="12" isPrimary="true" isSecondary="true"
               allowBolt="true" packageId="director" inChamber="true" costPower="false"
               overrideRange="1700" isShearable="true" isDynamic="true">
          <description>Authored description</description>
          <message1>one</message1><message2>two</message2><message3>three</message3><message4>four</message4>
          <params><param name="AllowCoexisting" value="true" /><param name="MultipleSubSpells" value="990003" /></params>
        </spell>
        """;

    [Fact]
    public void ParsesEveryConfigurableSpellProperty()
    {
        SpellDirectorDefinition definition = SpellDirectorXmlLoader.Parse(SpellXml);
        Spell spell = definition.Spell;

        Assert.Equal(2, definition.Version); Assert.Equal(17, definition.RequiredLevel);
        Assert.InRange(spell.ID, 1_500_000_000, 1_999_999_999); Assert.Equal("director-bolt", definition.Key); Assert.Equal("Director Bolt", spell.Name); Assert.Equal(17, spell.Level);
        Assert.Equal(123, spell.Icon); Assert.Equal(124, spell.InternalID); Assert.Equal((ushort)125, spell.ClientEffect);
        Assert.Equal("Authored description", spell.Description); Assert.Equal(eSpellTarget.ENEMY, spell.Target); Assert.Equal(eSpellType.DirectDamage, spell.SpellType);
        Assert.Equal(1700, spell.Range); Assert.Equal(350, spell.Radius); Assert.Equal(12.5, spell.Value); Assert.Equal(87.25, spell.Damage);
        Assert.Equal((eDamageType)10, spell.DamageType); Assert.Equal((byte)3, spell.Concentration); Assert.Equal(11000, spell.Duration);
        Assert.Equal(2500, spell.Frequency); Assert.Equal(4, spell.Pulse); Assert.Equal(5, spell.PulsePower); Assert.Equal(0, spell.Power);
        Assert.Equal(0, spell.CastTime); Assert.Equal(9000, spell.RecastDelay); Assert.Equal(20, spell.ResurrectHealth); Assert.Equal(30, spell.ResurrectMana);
        Assert.Equal(40, spell.LifeDrainReturn); Assert.Equal(50, spell.AmnesiaChance); Assert.Equal("one", spell.Message1); Assert.Equal("four", spell.Message4);
        Assert.Equal(2, spell.InstrumentRequirement); Assert.Equal(7, spell.Group); Assert.Equal(8, spell.EffectGroup); Assert.Equal(990002, spell.SubSpellID);
        Assert.True(spell.MoveCast); Assert.True(spell.Uninterruptible); Assert.True(spell.IsFocus); Assert.Equal(12, spell.SharedTimerGroup);
        Assert.True(spell.IsPrimary); Assert.True(spell.IsSecondary); Assert.True(spell.AllowBolt); Assert.True(spell.InChamber);
        Assert.False(spell.CostPower); Assert.Equal(1700, spell.OverrideRange); Assert.True(spell.IsShearable); Assert.True(spell.IsDynamic);
        Assert.True(spell.AllowCoexisting); Assert.Contains(990003, spell.MultipleSubSpells);
    }

    [Fact]
    public void ParsesEmbeddedNpcSpells()
    {
        string xml = $"<npc id=\"mage\" name=\"Mage\" model=\"1\" level=\"1\"><spells>{SpellXml}</spells></npc>";
        NpcDirectorDefinition npc = NpcDirectorXmlLoader.Parse(xml);
        Assert.Single(npc.Spells); Assert.Equal("director-bolt", npc.Spells[0].Key);
    }

    [Fact]
    public void ParsesEmbeddedQuestSpells()
    {
        string xml = $"<quest id=\"q\" name=\"Q\" startNpcId=\"giver\"><spells>{SpellXml}</spells><steps><step id=\"one\"><objectives><timer duration=\"00:00:01\" /></objectives></step></steps></quest>";
        QuestDirectorDefinition quest = QuestDirectorXmlLoader.Parse(xml);
        Assert.Single(quest.Spells); Assert.Equal("director-bolt", quest.Spells[0].Key);
    }

    [Fact]
    public void GeneratesStableIdFromNameWhenIdAndKeyAreOmitted()
    {
        const string xml = "<spell name=\"Nameless Identifier\" type=\"Heal\" target=\"REALM\" />";
        SpellDirectorDefinition first = SpellDirectorXmlLoader.Parse(xml);
        SpellDirectorDefinition second = SpellDirectorXmlLoader.Parse(xml);
        Assert.Equal("Nameless Identifier", first.Key);
        Assert.Equal(first.Id, second.Id);
        Assert.InRange(first.Id, 1_500_000_000, 1_999_999_999);
    }

    [Fact]
    public void RejectsUnknownSpellTypesWithSourceLocation()
    {
        SpellDirectorLoadException error = Assert.Throws<SpellDirectorLoadException>(() =>
            SpellDirectorXmlLoader.Parse(SpellXml.Replace("DirectDamage", "NotAType"), "bad.spell.xml"));
        Assert.Contains("bad.spell.xml(", error.Message);
    }
}
