using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.GS;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorTestingServiceTests
{
    private static QuestDirectorDefinition Quest(string id, string eligibility = "", string next = "") =>
        QuestDirectorXmlLoader.Parse($"""
            <quest id="{id}" version="1" name="{id}" startNpcId="giver" minLevel="1" maxLevel="50">
              <eligibility>{eligibility}</eligibility>
              <steps><step id="start"><objectives><collect-item itemId="test-item" /></objectives></step></steps>
            </quest>
            """, "quest-director/epic/test.quest.xml") with { NextQuestId = next };

    [Fact]
    public void PrerequisitesAreOrderedAndDeduplicated()
    {
        var first = Quest("first");
        var second = Quest("second", "<quest-completed value=\"first\" />");
        var target = Quest("target", "<quest-completed value=\"second\" /><quest-completed value=\"first\" />");
        var plan = QuestDirectorTestingService.PlanPrerequisites(target, new[] { target, second, first }, _ => true);
        Assert.Equal(new[] { first, second }, plan);
    }

    [Fact]
    public void AnyPrerequisiteSelectsOnlyCompatibleClassBranch()
    {
        var wrong = Quest("wrong");
        var right = Quest("right");
        var target = Quest("target", "<quest-completed-any value=\"wrong, right\" />");
        var plan = QuestDirectorTestingService.PlanPrerequisites(target, new[] { wrong, target, right }, q => q.Id != "wrong");
        Assert.Equal(right, Assert.Single(plan));
    }

    [Fact]
    public void NextQuestLinkSuppliesImplicitPredecessor()
    {
        var first = Quest("first", next: "target");
        var target = Quest("target");
        Assert.Equal(first, Assert.Single(QuestDirectorTestingService.PlanPrerequisites(target, new[] { first, target }, _ => true)));
    }

    [Fact]
    public void CyclicPrerequisitesAreRejected()
    {
        var first = Quest("first", "<quest-completed value=\"target\" />");
        var target = Quest("target", "<quest-completed value=\"first\" />");
        Assert.Throws<ArgumentException>(() => QuestDirectorTestingService.PlanPrerequisites(target, new[] { first, target }, _ => true));
    }

    [Fact]
    public void MissingPrerequisiteIsRejected()
    {
        var target = Quest("target", "<quest-completed value=\"missing\" />");
        Assert.Throws<ArgumentException>(() => QuestDirectorTestingService.PlanPrerequisites(target, new[] { target }, _ => true));
    }

    [Fact]
    public void TestingPersistenceResetsCompletedTargetAndDoesNotFarmCompletions()
    {
        var rows = new Dictionary<string, DbCharacterXQuestDirector>();
        var active = new QuestDirectorRuntimeState(Quest("target")).CreateSnapshot();
        var completed = active with { Status = QuestDirectorRuntimeStatus.Completed };
        QuestDirectorPersistenceService.SaveTestingSnapshot(rows, completed, "character", (_, _) => true);
        QuestDirectorPersistenceService.SaveTestingSnapshot(rows, completed, "character", (_, _) => true);
        Assert.Equal(1, rows["target"].CompletionCount);
        Assert.Throws<InvalidOperationException>(() =>
            QuestDirectorPersistenceService.SaveTestingSnapshot(rows, active, "character", (_, _) => false));
        Assert.Equal(1, rows["target"].CompletionCount);
        Assert.Equal((int)QuestDirectorRuntimeStatus.Completed, rows["target"].RuntimeStatus);
        QuestDirectorPersistenceService.SaveTestingSnapshot(rows, active, "character", (_, _) => true);
        Assert.Equal(0, rows["target"].CompletionCount);
        Assert.Equal((int)QuestDirectorRuntimeStatus.Active, rows["target"].RuntimeStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndpointsRejectUnauthenticatedRequestsBeforeAccessingWorld(bool position)
    {
        AdminRouteHandler handler = position ? new PositionEpicQuestTestingPlayer() : new GetEpicQuestTestingCatalogue();
        var context = new DefaultHttpContext();
        await handler.HandleRequest(context, new TaskCompletionSource());
        Assert.Equal(401, context.Response.StatusCode);
    }
}
