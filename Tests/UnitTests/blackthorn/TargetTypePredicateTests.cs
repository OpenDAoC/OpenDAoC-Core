using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests;

public sealed class TargetTypePredicateTests
{
    private const string KeepGuardPredicate = "args => args.Target is DOL.GS.Keeps.GameKeepGuard";

    private const string KeepGuardExceptLordPredicate =
        "args => args.Target is DOL.GS.Keeps.GameKeepGuard && args.Target is not DOL.GS.Keeps.GuardLord";

    [Fact]
    [Trait("Category", "Unit")]
    public void KeepGuardPredicate_TakesTheStaticPath()
    {
        // Runtime compilation costs a Roslyn script build per player, so this pattern must be
        // recognised rather than falling through to CSharpScript.
        var trigger = BuildKillTrigger(KeepGuardPredicate);

        Assert.True(trigger.UsesStaticActionPredicate);
        Assert.False(trigger.UsesDynamicActionPredicate);
        Assert.False(trigger.IsDisabled);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void KeepGuardExclusionPredicate_TakesTheStaticPath()
    {
        var trigger = BuildKillTrigger(KeepGuardExceptLordPredicate);

        Assert.True(trigger.UsesStaticActionPredicate);
        Assert.False(trigger.UsesDynamicActionPredicate);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(typeof(GuardFighter), true)]
    [InlineData(typeof(GuardArcher), true)]
    [InlineData(typeof(GuardCaster), true)]
    [InlineData(typeof(GuardLord), true)]
    [InlineData(typeof(GameNPC), false)]
    public void KeepGuardPredicate_MatchesEveryGuardSubclassAndNothingElse(Type targetType, bool expected)
    {
        var trigger = BuildKillTrigger(KeepGuardPredicate);
        var target = (GameLiving)Activator.CreateInstance(targetType)!;

        Assert.Equal(expected, trigger.ActionPredicate(new EnemyKilledEventArgs(target)));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(typeof(GuardFighter), true)]
    [InlineData(typeof(GuardLord), false)]
    [InlineData(typeof(GameNPC), false)]
    public void ExclusionPredicate_LeavesTheLordOut(Type targetType, bool expected)
    {
        var trigger = BuildKillTrigger(KeepGuardExceptLordPredicate);
        var target = (GameLiving)Activator.CreateInstance(targetType)!;

        Assert.Equal(expected, trigger.ActionPredicate(new EnemyKilledEventArgs(target)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UnresolvableTypeName_FallsBackToTheDynamicPath()
    {
        // A typo must not silently compile into a predicate that never matches.
        var trigger = BuildKillTrigger("args => args.Target is DOL.GS.Keeps.NotARealGuard");

        Assert.False(trigger.UsesStaticActionPredicate);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BareTypeNameWithoutNamespace_DoesNotResolve()
    {
        // DOL.GS.Keeps is not imported by the predicate compiler, so the name must be qualified.
        // It still must not be mistaken for a working static predicate.
        var trigger = BuildKillTrigger("args => args.Target is GameKeepGuard");

        Assert.False(trigger.UsesStaticActionPredicate);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MoreInvolvedPredicates_KeepTheDynamicPath()
    {
        var trigger = BuildKillTrigger(
            "args => args.Target is DOL.GS.Keeps.GameKeepGuard && args.Target.Level > 50");

        Assert.False(trigger.UsesStaticActionPredicate);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NameEqualityPredicates_AreUnaffected()
    {
        var trigger = BuildKillTrigger("""args => args.Target.Name == "fomorian cyclen" """.Trim());

        Assert.True(trigger.UsesStaticActionPredicate);
    }

    private static Trigger BuildKillTrigger(string actionPredicate)
    {
        var trigger = new Trigger(
            new DBTrigger
            {
                ObjectId = $"guard-kill-{actionPredicate.GetHashCode()}",
                OwnerType = "quest_step",
                OwnerID = "994001",
                Type = EPlayerAction.KillMob.GetStringValue(),
                Target = string.Empty,
                CustomActionPredicate = actionPredicate,
            },
            new List<DBTriggerResult>());
        trigger.Load();
        trigger.LoadPredicate();
        return trigger;
    }
}
