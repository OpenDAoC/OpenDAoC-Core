using System.Collections.Generic;
using DOL.GS;
using DOL.GS.ServerRules;

namespace Blackthorn.UnitTests;

public sealed class GroupXpAuditTests
{
    private static List<GroupXpAuditEntry> UniformGroup(int memberCount)
    {
        List<GroupXpAuditEntry> entries = new();

        for (int i = 0; i < memberCount; i++)
        {
            entries.Add(new GroupXpAuditEntry
            {
                ProcessingIndex = i,
                GroupIndex = (byte) i,
                BaseXpBeforeCap = 1520,
                HighestLevelPlayerConColor = ConColor.Yellow
            });
        }

        return entries;
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasVaryingBaseXp_IsFalseWhenEveryMemberGetsTheSameBaseXp()
    {
        Assert.False(GroupXpAudit.HasVaryingBaseXp(UniformGroup(8)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasVaryingBaseXp_IsTrueWhenALaterMemberDiverges()
    {
        List<GroupXpAuditEntry> entries = UniformGroup(8);
        entries[7].BaseXpBeforeCap = 980;

        Assert.True(GroupXpAudit.HasVaryingBaseXp(entries));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasVaryingConColor_IsFalseWhenTheConColorHoldsForTheWholeKill()
    {
        Assert.False(GroupXpAudit.HasVaryingConColor(UniformGroup(8)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasVaryingConColor_IsTrueWhenTheHighestLevelPlayerLevelsMidKill()
    {
        // The leader is awarded first and dings, so every member after them sees the mob at a lower con color.
        List<GroupXpAuditEntry> entries = UniformGroup(8);

        for (int i = 1; i < entries.Count; i++)
            entries[i].HighestLevelPlayerConColor = ConColor.Blue;

        Assert.True(GroupXpAudit.HasVaryingConColor(entries));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Invariants_HoldForASingleMember()
    {
        List<GroupXpAuditEntry> entries = UniformGroup(1);

        Assert.False(GroupXpAudit.HasVaryingBaseXp(entries));
        Assert.False(GroupXpAudit.HasVaryingConColor(entries));
    }
}
