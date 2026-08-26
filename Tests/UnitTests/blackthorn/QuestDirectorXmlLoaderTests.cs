using System;
using System.Collections.Generic;
using System.IO;
using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorXmlLoaderTests
{
    private sealed class CountingValidator : IQuestDirectorReferenceValidator
    {
        public int Calls { get; private set; }
        public bool Reject { get; set; }
        public void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
        {
            Calls++;
            if (Reject) throw new InvalidOperationException("deliberate validator rejection");
        }
    }

    private const string Valid = """
        <quest id="q" version="2" name="Quest" startNpcId="giver" minLevel="5" maxLevel="10">
          <summary>Summary</summary><story>Story</story>
          <items><item id="hobgoblin_whisker" model="393" name="Hobgoblin's Whisker" /></items>
          <state><variable name="choice" initial="none" /></state>
          <steps><step id="talk"><title>Swear the oath</title><description>Talk.</description><npc-behaviors><npc npcId="giver"><on-interact><actions><say-to-player target="event-player">Ask about the [Oath].</say-to-player></actions></on-interact><on-whisper phrase="Oath"><actions><emote name="Bow" /><say-to-player target="event-player">You remembered.</say-to-player></actions></on-whisper></npc></npc-behaviors><objectives><whisper-npc npcId="giver" phrase="Oath" /></objectives><on-complete><set-state target="choice" value="sworn" /></on-complete></step></steps>
          <rewards experience="100"><item itemId="reward" count="1" /></rewards>
        </quest>
        """;

    [Fact] public void ParsesTypedDefinition()
    {
        QuestDirectorDefinition q = QuestDirectorXmlLoader.Parse(Valid);
        Assert.Equal("Swear the oath", q.Steps[0].Title);
        Assert.Equal("q", q.Id); Assert.Equal(2, q.Version); Assert.Equal("talk", Assert.Single(q.Steps).Id);
        QuestDirectorItemDefinition item = Assert.Single(q.Items); Assert.Equal("hobgoblin_whisker", item.Id); Assert.Equal(393, item.Model); Assert.Equal("Hobgoblin's Whisker", item.Name);
        Assert.Equal("whisper-npc", Assert.Single(q.Steps[0].Objectives).Type); Assert.Equal(100, q.Rewards.Experience);
        QuestDirectorNpcBehavior behavior = Assert.Single(q.Steps[0].NpcBehaviors);
        Assert.Equal("giver", behavior.NpcId); Assert.Empty(behavior.DirectorId); Assert.Equal(2, behavior.Events.Count);
    }

    [Theory]
    [InlineData("draft", DirectorVisibility.Draft)]
    [InlineData("archived", DirectorVisibility.Archived)]
    [InlineData("live", DirectorVisibility.Live)]
    public void ParsesVisibility(string value, DirectorVisibility expected)
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace("<quest ", $"<quest visibility=\"{value}\" "));
        Assert.Equal(expected, definition.Visibility);
    }

    [Fact]
    public void VisibilityDefaultsToLiveAndRejectsUnknownValues()
    {
        Assert.Equal(DirectorVisibility.Live, QuestDirectorXmlLoader.Parse(Valid).Visibility);
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<quest ", "<quest visibility=\"hidden\" ")));
    }

    [Fact] public void OfferResponseHooksParseAndAcceptStateRunsBeforeTheFirstStep()
    {
        string xml = Valid.Replace(
            "<state>",
            "<on-accept><set-state target=\"accepted\" value=\"yes\" /><message>Welcome.</message></on-accept><on-decline><message>Perhaps later.</message></on-decline><state>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        Assert.Equal(2, definition.OnAccept.Count);
        Assert.Single(definition.OnDecline);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.Equal("yes", runtime.Variables["accepted"]);
    }

    [Theory]
    [InlineData("on-accept", "complete-quest")]
    [InlineData("on-accept", "fail-quest")]
    [InlineData("on-decline", "set-state")]
    [InlineData("on-decline", "start-timer")]
    [InlineData("on-decline", "abandon-quest")]
    public void RejectsInvalidOfferResponseActions(string hook, string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<state>", $"<{hook}><{action} /></{hook}><state>")));

    [Fact] public void CollectsDatabaseReferencesAcrossQuestAndInlineNpcLogic()
    {
        string xml = Valid
            .Replace("<state>", "<eligibility><quest-completed questId=\"previous\" /><has-item itemId=\"key\" /><in-area value=\"keep\" /><near-npc value=\"scout\" /></eligibility><state>")
            .Replace("<on-interact><actions>", "<on-interact><conditions><db-path-exists pathId=\"patrol-a\" /></conditions><actions><cast spellId=\"42\" /><spawn-npc-template templateId=\"77\" /><follow-db-path pathId=\"patrol-b\" />")
            .Replace("<on-whisper phrase=\"Oath\">", "<on-receive-item itemId=\"token\">")
            .Replace("</on-whisper>", "</on-receive-item>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorReferenceRequirements required = QuestDirectorReferenceRequirements.Collect(
            new Dictionary<string, QuestDirectorDefinition>(StringComparer.OrdinalIgnoreCase) { [definition.Id] = definition });

        Assert.Contains("giver", required.Givers);
        Assert.Contains("scout", required.Npcs);
        Assert.Contains("key", required.Items);
        Assert.Contains("token", required.Items);
        Assert.Contains("reward", required.Items);
        Assert.Contains("keep", required.Areas);
        Assert.Contains("previous", required.Quests);
        Assert.Contains("patrol-a", required.Paths);
        Assert.Contains("patrol-b", required.Paths);
        Assert.Contains(42, required.Spells);
        Assert.Contains(77, required.NpcTemplates);
    }

    [Fact] public void RejectsDuplicateQuestItemDefinitions() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("</items>", "<item id=\"hobgoblin_whisker\" model=\"394\" name=\"Duplicate\" /></items>")));

    [Fact] public void RejectsDuplicateRewardItems() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("</rewards>", "<item itemId=\"reward\" count=\"2\" choice=\"true\" /></rewards>")));

    [Fact] public void ParsesAndAppliesQuestAbandonCleanup()
    {
        string xml = Valid.Replace(
            "<rewards experience=\"100\">",
            "<on-abandon><set-state target=\"cleanup\" value=\"done\" /><remove-item itemId=\"hobgoblin_whisker\" count=\"1\" /><message>The oath is released.</message></on-abandon><rewards experience=\"100\">");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        Assert.Equal(3, definition.OnAbandon.Count);
        Assert.Contains("hobgoblin_whisker", QuestDirectorReferenceRequirements.Collect(
            new Dictionary<string, QuestDirectorDefinition> { [definition.Id] = definition }).Items);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.True(runtime.Abandon());
        Assert.Equal(QuestDirectorRuntimeStatus.Abandoned, runtime.Status);
        Assert.Equal("done", runtime.Variables["cleanup"]);
    }

    [Theory]
    [InlineData("complete-quest")]
    [InlineData("fail-quest")]
    [InlineData("abandon-quest")]
    public void RejectsRecursiveTerminalActionsInAbandonHook(string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<rewards experience=\"100\">", $"<on-abandon><{action} /></on-abandon><rewards experience=\"100\">")));

    [Fact] public void NamedTimerActionsDriveOnlyTheirMatchingTimerObjective()
    {
        string xml = Valid
            .Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<timer target=\"ambush-delay\" duration=\"00:00:02\" />")
            .Replace("<objectives>", "<on-start><start-timer target=\"ambush-delay\" value=\"00:00:02\" /></on-start><objectives>", StringComparison.Ordinal);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorAction timer = Assert.Single(definition.Steps[0].OnStart);
        Assert.Equal("ambush-delay", timer.Target);
        Assert.Equal("00:00:02", timer.Value);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.False(runtime.ApplyObjectiveSignal(new("timer", "different", Amount: 2000)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("timer", "ambush-delay", Amount: 2000)).ObjectiveCompleted);
    }

    [Theory]
    [InlineData("<start-timer value=\"00:00:02\" />")]
    [InlineData("<start-timer target=\"delay\" value=\"nope\" />")]
    [InlineData("<start-timer target=\"delay\" value=\"00:00:00\" />")]
    public void RejectsMalformedNamedTimers(string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<objectives>", $"<on-start>{action}</on-start><objectives>", StringComparison.Ordinal)));

    [Fact] public void AbandonCompletionActionStillAppliesRootCleanup()
    {
        string xml = Valid
            .Replace("<set-state target=\"choice\" value=\"sworn\" />", "<abandon-quest />")
            .Replace("<rewards experience=\"100\">", "<on-abandon><set-state target=\"cleanup\" value=\"done\" /></on-abandon><rewards experience=\"100\">");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.True(result.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.Abandoned, runtime.Status);
        runtime.ApplyAbandonCleanup();
        Assert.Equal("done", runtime.Variables["cleanup"]);
    }

    [Fact] public void UnknownBlockHasLineAwareDiagnostic()
    {
        QuestDirectorLoadException ex = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<teleport x=\"1\" />"), "bad.quest.xml"));
        Assert.Contains("bad.quest.xml(", ex.Message); Assert.True(ex.Line > 0);
    }

    [Theory]
    [InlineData("<whisper-npc npcId=\"giver\" />")]
    [InlineData("<collect-item count=\"1\" />")]
    [InlineData("<deliver-item npcId=\"giver\" />")]
    [InlineData("<enter-area />")]
    [InlineData("<timer />")]
    [InlineData("<timer duration=\"00:00:00\" />")]
    public void RejectsObjectivesMissingRequiredContractFields(string objective) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", objective)));

    [Theory]
    [InlineData("<level />")]
    [InlineData("<level value=\"51\" />")]
    [InlineData("<state-is value=\"ready\" />")]
    [InlineData("<has-item count=\"0\" />")]
    public void RejectsConditionsMissingRequiredContractFields(string condition) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<state>", $"<eligibility>{condition}</eligibility><state>")));

    [Theory]
    [InlineData("<say>Hello.</say>")]
    [InlineData("<give-item count=\"1\" />")]
    [InlineData("<set-state target=\"phase\" />")]
    [InlineData("<clear-state />")]
    [InlineData("<follow-db-path pathId=\"route\" />")]
    public void RejectsActionsMissingRequiredContractFields(string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<set-state target=\"choice\" value=\"sworn\" />", action)));

    [Theory]
    [InlineData("</story>", "<story>Duplicate.</story>")]
    [InlineData("</objectives>", "<objectives><timer duration=\"00:00:01\" /></objectives>")]
    [InlineData("</on-complete>", "<on-complete><message>Duplicate.</message></on-complete>")]
    public void RejectsDuplicateSingletonContainers(string marker, string duplicate) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace(marker, marker + duplicate, StringComparison.Ordinal)));

    [Fact] public void RejectsRawMovementCoordinates() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<quest id=", "<quest x=\"1\" id=")));

    [Fact] public void RejectsUnsupportedAmbientQuestNpcEvents() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<on-interact>", "<on-spawn>").Replace("</on-interact>", "</on-spawn>")));

    [Fact] public void ParsesGenericKillObjectiveWithoutMobId()
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill count=\"3\" />");
        QuestDirectorObjective objective = Assert.Single(QuestDirectorXmlLoader.Parse(xml).Steps[0].Objectives);
        Assert.Equal("kill", objective.Type);
        Assert.Empty(objective.Target);
        Assert.Equal(3, objective.Count);
    }

    [Fact] public void ParsesNpcDirectorReferenceWithOptionalInlineLogic()
    {
        QuestDirectorDefinition referenced = QuestDirectorXmlLoader.Parse(Valid.Replace("<npc npcId=\"giver\">", "<npc npcId=\"giver\" directorId=\"village-sage\">"));
        Assert.Equal("village-sage", Assert.Single(referenced.Steps[0].NpcBehaviors).DirectorId);

        QuestDirectorDefinition referenceOnly = QuestDirectorXmlLoader.Parse(Valid.Replace("<npc npcId=\"giver\"><on-interact><actions><say-to-player target=\"event-player\">Ask about the [Oath].</say-to-player></actions></on-interact><on-whisper phrase=\"Oath\"><actions><emote name=\"Bow\" /><say-to-player target=\"event-player\">You remembered.</say-to-player></actions></on-whisper></npc>", "<npc npcId=\"giver\" directorId=\"village-sage\" />"));
        Assert.Empty(Assert.Single(referenceOnly.Steps[0].NpcBehaviors).Events);
    }

    [Fact] public void RejectsDelayedQuestNpcActionsUntilPlayerScopedTicksExist()
    {
        QuestDirectorLoadException ex = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<say-to-player target=\"event-player\">Ask", "<start-attack target=\"event-player\" delay=\"1s\" /><say-to-player target=\"event-player\">Ask")));
        Assert.Contains("cannot use delay", ex.Message);
    }

    [Fact] public void RuntimeStepChangeControlsTheImplicitNpcBehaviorScope()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace("</steps>", "<step id=\"later\"><description>Later.</description><objectives><timer duration=\"00:00:01\" /></objectives></step></steps>"));
        QuestDirectorRuntimeState runtime = new(definition);
        Assert.Single(definition.Steps[0].NpcBehaviors); Assert.Equal("talk", runtime.CurrentStepId);
        Assert.True(runtime.TrySetCurrentStep("later")); Assert.Equal("later", runtime.CurrentStepId); Assert.Empty(definition.Steps[1].NpcBehaviors);
    }

    [Fact] public void RuntimeProgressesCountedObjectivesAndCarriesOrderedStepActions()
    {
        string xml = Valid
            .Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill mobId=\"wolf\" count=\"2\" />")
            .Replace("</steps>", "<step id=\"return\"><title>Return</title><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives><on-start><message>Return to the giver.</message></on-start></step></steps>");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult ignored = runtime.ApplyObjectiveSignal(new("kill", "boar"));
        Assert.False(ignored.Matched);
        Assert.Equal("talk", runtime.CurrentStepId);

        QuestDirectorProgressResult first = runtime.ApplyObjectiveSignal(new("kill", "wolf"));
        Assert.True(first.Matched); Assert.False(first.ObjectiveCompleted); Assert.Equal(1, first.Progress); Assert.Equal(2, first.Required);

        QuestDirectorProgressResult second = runtime.ApplyObjectiveSignal(new("kill", "wolf"));
        Assert.True(second.StepCompleted); Assert.False(second.QuestCompleted); Assert.Equal("talk", second.PreviousStepId); Assert.Equal("return", second.CurrentStepId);
        Assert.Contains(second.Actions, action => action.Type == "set-state");
        Assert.Equal("sworn", runtime.Variables["choice"]);
        Assert.Contains(second.Actions, action => action.Type == "message" && action.Text == "Return to the giver.");

        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("interact-npc", "giver"));
        Assert.True(finish.QuestCompleted); Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
        Assert.True(runtime.CompleteRewardDelivery()); Assert.Equal(QuestDirectorRuntimeStatus.Completed, runtime.Status);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "giver")).Matched);
    }

    [Fact] public void RuntimeMatchesWhispersCaseInsensitivelyAndTimersByMilliseconds()
    {
        QuestDirectorRuntimeState whisper = new(QuestDirectorXmlLoader.Parse(Valid));
        Assert.True(whisper.ApplyObjectiveSignal(new("whisper-npc", "GIVER", Phrase: "oath")).QuestCompleted);

        QuestDirectorDefinition timerDefinition = QuestDirectorXmlLoader.Parse(Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<timer duration=\"00:00:02\" />"));
        QuestDirectorRuntimeState timer = new(timerDefinition);
        Assert.False(timer.ApplyObjectiveSignal(new("timer", Amount: 750)).ObjectiveCompleted);
        QuestDirectorProgressResult completed = timer.ApplyObjectiveSignal(new("timer", Amount: 1250));
        Assert.True(completed.QuestCompleted); Assert.Equal(2000, completed.Progress);
    }

    [Fact] public void RuntimeRequiresEveryObjectiveBeforeCompletingTheStep()
    {
        string xml = Valid.Replace(
            "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
            "<kill mobId=\"wolf\" count=\"2\" /><collect-item itemId=\"token\" count=\"1\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult collected = runtime.ApplyObjectiveSignal(new("collect-item", ItemId: "token"));
        Assert.True(collected.ObjectiveCompleted);
        Assert.False(collected.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.Active, runtime.Status);
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", "wolf")).ObjectiveCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "wolf")).QuestCompleted);
    }

    [Fact] public void RuntimeBuildsAPlayerFacingStatusWithCountedProgress()
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill mobId=\"wolf-nipper\" count=\"5\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("kill", "wolf-nipper", Amount: 2));

        string status = runtime.GetPlayerStatusText();
        Assert.Contains("Quest — Swear the oath", status);
        Assert.Contains("Talk.", status);
        Assert.Contains("Defeat wolf-nipper (2/5).", status);
    }

    [Fact] public void RuntimeSkipsOptionalStepsWhoseConditionsDoNotMatch()
    {
        string xml = Valid
            .Replace("</steps>", "<step id=\"secret\" optional=\"true\"><conditions><state-is name=\"choice\" value=\"other\" /></conditions><description>Secret.</description><objectives><timer duration=\"00:00:01\" /></objectives></step><step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives></step></steps>");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.True(result.StepCompleted);
        Assert.False(result.QuestCompleted);
        Assert.Equal("return", result.CurrentStepId);
    }

    [Fact] public void RuntimeEntersOptionalStepWhenItsConditionsMatch()
    {
        string xml = Valid
            .Replace("</steps>", "<step id=\"secret\" optional=\"true\"><conditions><state-is name=\"choice\" value=\"sworn\" /></conditions><description>Secret.</description><objectives><timer duration=\"00:00:01\" /></objectives></step><step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives></step></steps>");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.Equal("secret", result.CurrentStepId);
    }

    [Fact] public void RuntimeSkipsAnIneligibleOptionalFirstStepAtCreation()
    {
        string xml = Valid
            .Replace("<step id=\"talk\">", "<step id=\"talk\" optional=\"true\"><conditions><state-is name=\"choice\" value=\"already-sworn\" /></conditions>")
            .Replace("</steps>", "<step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives><on-start><set-state target=\"entered\" value=\"return\" /></on-start></step></steps>");

        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        Assert.Equal("return", runtime.CurrentStepId);
        Assert.Equal("return", runtime.Variables["entered"]);
    }

    [Fact] public void RuntimeUsesTheWorldConditionAdapterForOptionalSteps()
    {
        string xml = Valid
            .Replace("</steps>", "<step id=\"area-route\" optional=\"true\"><conditions><in-area value=\"fort-atla\" /></conditions><description>Area route.</description><objectives><timer duration=\"00:00:01\" /></objectives></step><step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives></step></steps>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type == "in-area" && condition.Value == "fort-atla");

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.Equal("area-route", result.CurrentStepId);
    }

    [Fact] public void RuntimeChoosesTheFirstMatchingConditionalTransitionBeforeFallback()
    {
        string branches = """
            <transitions>
              <transition to="bold"><conditions><state-is name="choice" value="sworn" /></conditions></transition>
              <transition to="safe" />
            </transitions>
            """;
        string tail = """
            <step id="bold"><title>Bold route</title><description>Take the bold route.</description><objectives><timer duration="00:00:01" /></objectives><transitions><transition to="finish" /></transitions></step>
            <step id="safe"><title>Safe route</title><description>Take the safe route.</description><objectives><timer duration="00:00:01" /></objectives><transitions><transition to="finish" /></transitions></step>
            <step id="finish"><title>Return</title><description>Return.</description><objectives><interact-npc npcId="giver" /></objectives></step>
            """;
        string xml = Valid.Replace("</on-complete></step></steps>", $"</on-complete>{branches}</step>{tail}</steps>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        Assert.Equal(2, definition.Steps[0].Transitions.Count);

        QuestDirectorRuntimeState matching = new(definition);
        Assert.Equal("bold", matching.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath")).CurrentStepId);

        string fallbackXml = xml.Replace(
            "<state-is name=\"choice\" value=\"sworn\" />",
            "<state-is name=\"choice\" value=\"never\" />");
        QuestDirectorRuntimeState fallback = new(QuestDirectorXmlLoader.Parse(fallbackXml));
        Assert.Equal("safe", fallback.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath")).CurrentStepId);
    }

    [Theory]
    [InlineData("<transitions><transition to=\"missing\" /></transitions>", "missing step")]
    [InlineData("<transitions><transition to=\"talk\" /></transitions>", "cycle")]
    [InlineData("<transitions><transition to=\"bold\"><conditions><state-is name=\"choice\" value=\"sworn\" /></conditions></transition></transitions>", "fallback")]
    public void StrictTransitionContractRejectsUnsafeGraphs(string transitions, string expected)
    {
        string extra = expected == "fallback"
            ? "<step id=\"bold\"><description>Bold.</description><objectives><timer duration=\"00:00:01\" /></objectives></step>"
            : string.Empty;
        string xml = Valid.Replace("</on-complete></step></steps>", $"</on-complete>{transitions}</step>{extra}</steps>");
        QuestDirectorLoadException error = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));
        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void RuntimePersistsAValidatedOptionalRewardChoiceBeforeCompletion()
    {
        string xml = Valid.Replace(
            "<item itemId=\"reward\" count=\"1\" />",
            "<item itemId=\"sword\" count=\"1\" choice=\"true\" /><item itemId=\"staff\" count=\"1\" choice=\"true\" />");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState runtime = new(definition);

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.False(result.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.False(runtime.TryChooseReward("not-a-choice", out _));
        Assert.True(runtime.TryChooseReward("staff", out QuestDirectorRewardItem selected));
        Assert.Equal("staff", selected.ItemId);
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);

        QuestDirectorRuntimeState restored = new(definition, runtime.CreateSnapshot());
        Assert.Equal("staff", restored.SelectedRewardItemId);
        Assert.Equal("staff", restored.GetSelectedRewardChoice().ItemId);
        Assert.True(restored.CompleteRewardDelivery());
        Assert.Equal(QuestDirectorRuntimeStatus.Completed, restored.Status);
    }

    [Fact] public void RuntimeAppliesInitialStepStateActionsAtCreation()
    {
        string xml = Valid.Replace("<objectives>", "<on-start><set-state target=\"arrival\" value=\"announced\" /></on-start><objectives>", StringComparison.Ordinal);
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        Assert.Equal("announced", runtime.Variables["arrival"]);
        Assert.Contains(runtime.GetCurrentStepStartActions(), action => action.Type == "set-state");
    }

    [Fact] public void RuntimeSnapshotRestoresProgressWithoutReplayingStartActions()
    {
        string xml = Valid
            .Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill mobId=\"wolf\" count=\"2\" />")
            .Replace("<objectives>", "<on-start><set-state target=\"arrival\" value=\"first\" /></on-start><objectives>", StringComparison.Ordinal);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState original = new(definition);
        Assert.False(original.ApplyObjectiveSignal(new("kill", "wolf")).ObjectiveCompleted);
        original.Variables["arrival"] = "changed-after-start";

        QuestDirectorRuntimeSnapshot snapshot = original.CreateSnapshot();
        QuestDirectorRuntimeState restored = new(definition, snapshot);
        Assert.Equal("changed-after-start", restored.Variables["arrival"]);
        Assert.Equal(1, restored.ObjectiveProgress["talk:0"]);
        Assert.True(restored.ApplyObjectiveSignal(new("kill", "wolf")).QuestCompleted);
    }

    [Fact] public void RuntimeSnapshotPreservesAndConsumesScheduledActionsExactlyOnce()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid);
        QuestDirectorRuntimeState runtime = new(definition);
        QuestDirectorAction delayed = new("message", "", "", "The stones awaken.", 0, 2500);
        QuestDirectorScheduledAction scheduled = runtime.ScheduleAction(delayed, 123456789);

        QuestDirectorRuntimeState restored = new(definition, runtime.CreateSnapshot());
        Assert.True(restored.HasScheduledActions);
        Assert.Single(restored.ScheduledActions);
        Assert.Equal(0, restored.ScheduledActions[0].Action.DelayMs);
        Assert.True(restored.TryTakeScheduledAction(scheduled.Id, out QuestDirectorAction action));
        Assert.Equal("The stones awaken.", action.Text);
        Assert.False(restored.TryTakeScheduledAction(scheduled.Id, out _));
        Assert.False(restored.HasScheduledActions);
    }

    [Theory]
    [InlineData("set-state", " target=\"flag\" value=\"yes\"")]
    [InlineData("clear-state", " target=\"flag\"")]
    [InlineData("complete-quest", "")]
    [InlineData("fail-quest", "")]
    [InlineData("abandon-quest", "")]
    public void AtomicStateActionsRejectDelay(string action, string attributes)
    {
        string xml = Valid.Replace(
            "<set-state target=\"choice\" value=\"sworn\" />",
            $"<{action}{attributes} delay=\"00:00:01\">Reason</{action}>");
        QuestDirectorLoadException error = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));
        Assert.Contains("changes quest state atomically", error.Message);
    }

    [Fact] public void FailureReasonSurvivesSnapshotsAndAppearsInPlayerStatus()
    {
        string xml = Valid.Replace(
            "<set-state target=\"choice\" value=\"sworn\" />",
            "<fail-quest>The oath stone shattered.</fail-quest>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState runtime = new(definition);
        runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));

        Assert.Equal(QuestDirectorRuntimeStatus.Failed, runtime.Status);
        Assert.Equal("The oath stone shattered.", runtime.TerminalReason);
        Assert.Contains("The oath stone shattered.", runtime.GetPlayerStatusText());

        QuestDirectorRuntimeState restored = new(definition, runtime.CreateSnapshot());
        Assert.Equal("The oath stone shattered.", restored.TerminalReason);
        Assert.Contains("The oath stone shattered.", restored.GetPlayerStatusText());
    }

    [Fact] public void NativeJournalDescriptionTracksCurrentObjectiveProgress()
    {
        string xml = Valid.Replace(
            "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
            "<kill mobId=\"wolf-nipper\" count=\"5\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("kill", "wolf-nipper", Amount: 2));

        string description = QuestDirectorJournalService.BuildDescription(runtime);
        Assert.Contains("Talk.", description);
        Assert.Contains("Defeat wolf-nipper (2/5).", description);
        Assert.True(QuestDirectorJournalService.IsVisible(runtime.Status));
    }

    [Fact] public void NativeJournalExplainsRewardChoiceAndHidesTerminalQuests()
    {
        string xml = Valid.Replace(
            "<item itemId=\"reward\" count=\"1\" />",
            "<item itemId=\"sword\" count=\"1\" choice=\"true\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));

        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Contains("/questreward q <item id>", QuestDirectorJournalService.BuildDescription(runtime));
        Assert.True(QuestDirectorJournalService.IsVisible(runtime.Status));
        runtime.TryChooseReward("sword", out _);
        runtime.CompleteRewardDelivery();
        Assert.False(QuestDirectorJournalService.IsVisible(runtime.Status));
    }

    [Fact] public void RuntimeSnapshotRejectsADeletedActiveStep()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid);
        QuestDirectorRuntimeSnapshot snapshot = new(
            definition.Id, definition.Version, "deleted-step", QuestDirectorRuntimeStatus.Active,
            new Dictionary<string, string>(), new Dictionary<string, int>());
        Assert.Throws<InvalidOperationException>(() => new QuestDirectorRuntimeState(definition, snapshot));
    }

    [Fact] public void RuntimeRebindPreservesProgressAndRejectsMissingStep()
    {
        QuestDirectorDefinition oldDefinition = QuestDirectorXmlLoader.Parse(Valid);
        QuestDirectorRuntimeState runtime = new(oldDefinition); runtime.ObjectiveProgress["talk:whisper"] = 1;
        QuestDirectorDefinition compatible = QuestDirectorXmlLoader.Parse(Valid.Replace("version=\"2\"", "version=\"3\""));
        Assert.True(runtime.TryRebind(compatible, out _)); Assert.Equal(1, runtime.ObjectiveProgress["talk:whisper"]); Assert.Equal(3, runtime.BoundVersion);
        QuestDirectorDefinition incompatible = QuestDirectorXmlLoader.Parse(Valid.Replace("id=\"talk\"", "id=\"renamed\""));
        Assert.False(runtime.TryRebind(incompatible, out _)); Assert.Same(compatible, runtime.BoundDefinition);
    }

    [Fact] public void FailedRegistryReloadLeavesPreviousSnapshotActive()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            string file = Path.Combine(directory, "q.quest.xml"); File.WriteAllText(file, Valid);
            Assert.True(QuestDirectorRegistry.Initialize(directory)); Assert.True(QuestDirectorRegistry.TryGet("q", out QuestDirectorDefinition before));
            File.WriteAllText(file, Valid.Replace("<whisper-npc", "<unknown"));
            Assert.False(QuestDirectorRegistry.Reload(null, true, out string message)); Assert.Contains("previous definitions", message);
            Assert.True(QuestDirectorRegistry.TryGet("q", out QuestDirectorDefinition after)); Assert.Same(before, after);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact] public void ReloadAndValidateReuseTheValidatorConfiguredAtStartup()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-validator-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "q.quest.xml"), Valid);
            CountingValidator validator = new();
            Assert.True(QuestDirectorRegistry.Initialize(directory, validator));
            Assert.Equal(1, validator.Calls);
            validator.Reject = true;
            Assert.False(QuestDirectorRegistry.Validate(null, out string validationMessage));
            Assert.Contains("deliberate validator rejection", validationMessage);
            Assert.False(QuestDirectorRegistry.Reload(null, true, out string reloadMessage));
            Assert.Contains("deliberate validator rejection", reloadMessage);
            Assert.Equal(3, validator.Calls);
            Assert.True(QuestDirectorRegistry.TryGet("q", out _));
        }
        finally { QuestDirectorRegistry.Initialize(directory); Directory.Delete(directory, true); }
    }

    [Fact] public void RegistryIndexesSharedQuestGiversDeterministically()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-giver-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "z.quest.xml"), Valid.Replace("id=\"q\"", "id=\"z\"").Replace("name=\"Quest\"", "name=\"Zulu Quest\""));
            File.WriteAllText(Path.Combine(directory, "a.quest.xml"), Valid.Replace("id=\"q\"", "id=\"a\"").Replace("name=\"Quest\"", "name=\"Alpha Quest\""));
            Assert.True(QuestDirectorRegistry.Initialize(directory));

            IReadOnlyList<QuestDirectorDefinition> offers = QuestDirectorRegistry.GetByGiver("GIVER");
            Assert.Equal(new[] { "a", "z" }, new[] { offers[0].Id, offers[1].Id });
            Assert.Empty(QuestDirectorRegistry.GetByGiver("missing"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("/dig", "dig")]
    [InlineData("dig ", "dig")]
    [InlineData("dig", "dig")]
    public void ParsesUseCommandObjectiveAndNormalizesTheCommandName(string command, string expected)
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", $"<use-command command=\"{command}\" />");
        QuestDirectorObjective objective = Assert.Single(QuestDirectorXmlLoader.Parse(xml).Steps[0].Objectives);
        Assert.Equal("use-command", objective.Type);
        Assert.Equal(expected, objective.Target);
        Assert.Contains($"Use /{expected}.", new QuestDirectorRuntimeState(QuestDirectorXmlLoader.Parse(xml)).GetPlayerStatusText());
    }

    [Fact] public void ParsesUseCommandObjectiveWithEscapedCommandPrefix()
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<use-command command=\"&amp;dig\" />");
        Assert.Equal("dig", Assert.Single(QuestDirectorXmlLoader.Parse(xml).Steps[0].Objectives).Target);
    }

    [Fact] public void UseCommandObjectiveRejectsMissingCommandAndAdvancesOnMatchingSignal()
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<use-command />");
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<use-command command=\"dig\" />")));
        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new QuestDirectorObjectiveSignal("use-command", "DIG"));
        Assert.True(result.Matched);
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
        Assert.False(runtime.ApplyObjectiveSignal(new QuestDirectorObjectiveSignal("use-command", "other")).Matched);
    }
}
