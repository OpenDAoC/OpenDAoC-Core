using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

/// <summary>
/// Covers the normalization that lets hand-authored RewardQuestStep.TriggersJson omit the
/// bookkeeping fields the generator writes out in full.
/// </summary>
public sealed class RewardQuestStepTriggerJsonTests
{
    private const int StepId = 56787;

    [Fact]
    [Trait("Category", "Unit")]
    public void MinimalTriggersJson_IsNormalizedWithOwnerAndAdvanceTarget()
    {
        const string minimalJson = """
            [{"Trigger":{"Type":"KillMob","Target":"spectral hound"},"Results":[{"Type":"AdvanceQuestStep"}]}]
            """;

        var triggers = RewardQuestBase.DeserializeStepTriggers(StepId, minimalJson);

        var trigger = Assert.Single(triggers);

        // Owner is stamped from the step being loaded, so it never has to be written by hand.
        Assert.Equal("quest_step", trigger.DBTrigger.OwnerType);
        Assert.Equal(StepId.ToString(), trigger.DBTrigger.OwnerID);
        Assert.Equal(StepId, trigger.OwnerIDInt);
        Assert.Equal("KillMob", trigger.DBTrigger.Type);
        Assert.Equal("spectral hound", trigger.DBTrigger.Target);

        // A blank ObjectId is filled in, and results are re-pointed at it.
        Assert.False(string.IsNullOrWhiteSpace(trigger.DBTrigger.ObjectId));

        var result = Assert.Single(trigger.DBTriggerResults);
        Assert.Equal(trigger.DBTrigger.ObjectId, result.TriggerID);
        Assert.Equal("AdvanceQuestStep", result.Type);

        // An empty AdvanceQuestStep target defaults to the owning step.
        Assert.Equal(StepId.ToString(), result.Data);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TriggersJson_ExpandsTheStepIdToken()
    {
        const string tokenJson = """
            [{"Trigger":{"Type":"KillMob","Target":"wolf","CustomActionPredicate":"step {stepid}"},"Results":[{"Type":"AdvanceQuestStep","Data":"{stepid}","Data2":"{stepid}"}]}]
            """;

        var triggers = RewardQuestBase.DeserializeStepTriggers(StepId, tokenJson);
        var trigger = Assert.Single(triggers);

        Assert.Equal($"step {StepId}", trigger.DBTrigger.CustomActionPredicate);

        var result = Assert.Single(trigger.DBTriggerResults);
        Assert.Equal(StepId.ToString(), result.Data);
        Assert.Equal(StepId.ToString(), result.Data2);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EmptyTriggersJson_YieldsNoTriggers()
    {
        // A step with no triggers is valid: the quest falls back to trigger-table rows owned by it.
        Assert.Empty(RewardQuestBase.DeserializeStepTriggers(StepId, null));
        Assert.Empty(RewardQuestBase.DeserializeStepTriggers(StepId, "   "));
    }
}
