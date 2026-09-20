using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace Blackthorn.GS.QuestDirector;

public enum QuestDirectorStructureSeverity
{
    Error,
    Warning
}

public sealed record QuestDirectorStructureIssue(
    QuestDirectorStructureSeverity Severity,
    string Code,
    string Message,
    string StepId = "");

/// <summary>
/// Static, database-free checks for epic quest authoring contracts.
/// Keep these checks independent of live NPC data so they can run in CI and by an agent
/// before a production read-only anchor audit is available.
/// </summary>
public static class QuestDirectorEpicStructureValidator
{
    public static IReadOnlyList<QuestDirectorStructureIssue> Validate(XElement quest)
    {
        List<QuestDirectorStructureIssue> issues = new();
        ValidateWhisperContracts(quest, issues);
        ValidateClickableSystemText(quest, issues);
        ValidateClassOfferCoverage(quest, issues);
        ValidateQuestCombatContracts(quest, issues);
        return issues;
    }

    private static void ValidateWhisperContracts(XElement quest, List<QuestDirectorStructureIssue> issues)
    {
        foreach (XElement step in quest.Descendants("step"))
        {
            string stepId = (string?)step.Attribute("id") ?? string.Empty;
            foreach (XElement objective in step.Elements("objectives").Elements("whisper-npc"))
            {
                string npcId = ((string?)objective.Attribute("npcId") ?? string.Empty).Trim();
                string phrase = ((string?)objective.Attribute("phrase") ?? string.Empty).Trim();
                bool response = step.Elements("npc-behaviors")
                    .Elements("npc")
                    .Where(npc => string.Equals((string?)npc.Attribute("npcId"), npcId, StringComparison.OrdinalIgnoreCase))
                    .Elements("on-whisper")
                    .Where(whisper => string.Equals(((string?)whisper.Attribute("phrase") ?? string.Empty).Trim(), phrase, StringComparison.OrdinalIgnoreCase))
                    .Elements("actions")
                    .Elements()
                    .Any(action => action.Name.LocalName is "say" or "say-to-player" or "say-random-to-player" or "broadcast" && !string.IsNullOrWhiteSpace(action.Value));
                if (!response)
                    issues.Add(new(QuestDirectorStructureSeverity.Error, "whisper-response", $"Whisper objective '{phrase}' has no same-step response on NPC '{npcId}'.", stepId));
            }
        }
    }

    private static void ValidateClickableSystemText(XElement quest, List<QuestDirectorStructureIssue> issues)
    {
        foreach (XElement text in quest.Descendants().Where(element => element.Name.LocalName is "message" or "complete-quest"))
        {
            if (text.Value.Contains('[', StringComparison.Ordinal) && text.Value.Contains(']', StringComparison.Ordinal))
                issues.Add(new(QuestDirectorStructureSeverity.Error, "inert-link", $"System text '{text.Name.LocalName}' contains a clickable whisper link; links belong in NPC speech or a whisper prompt."));
        }
    }

    private static void ValidateClassOfferCoverage(XElement quest, List<QuestDirectorStructureIssue> issues)
    {
        XElement? eligibility = quest.Element("eligibility");
        XElement? offers = quest.Element("offer-npcs");
        if (eligibility == null || offers == null)
            return;

        string[] eligibleClasses = NumericValues((string?)eligibility.Element("class-any")?.Attribute("value"));
        XElement[] offerNodes = offers.Elements("npc").ToArray();
        if (eligibleClasses.Length == 0 || offerNodes.Length == 0 || offerNodes.Any(node => string.IsNullOrWhiteSpace((string?)node.Attribute("class"))))
            return;

        HashSet<string> offeredClasses = new(offerNodes.Select(node => ((string?)node.Attribute("class") ?? string.Empty).Trim()), StringComparer.OrdinalIgnoreCase);
        foreach (string classId in eligibleClasses)
        {
            if (!offeredClasses.Contains(classId))
                issues.Add(new(QuestDirectorStructureSeverity.Warning, "class-offer-coverage", $"Numeric eligible class '{classId}' has no class-specific offer NPC. Verify the source route before adding a trainer mapping."));
        }
    }

    private static void ValidateQuestCombatContracts(XElement quest, List<QuestDirectorStructureIssue> issues)
    {
        foreach (XElement step in quest.Descendants("step"))
        {
            string stepId = (string?)step.Attribute("id") ?? string.Empty;
            foreach (XElement npc in step.Elements("npc-behaviors").Elements("npc"))
            {
                bool startsAttack = npc.Descendants("start-attack").Any(action => string.Equals((string?)action.Attribute("target"), "event-player", StringComparison.OrdinalIgnoreCase));
                if (!startsAttack)
                    continue;

                string npcId = (string?)npc.Attribute("npcId") ?? string.Empty;
                bool hasInteractionObjective = step.Elements("objectives").Elements().Any(objective =>
                    objective.Name.LocalName is "interact-npc" or "deliver-item" &&
                    string.Equals((string?)objective.Attribute("npcId"), npcId, StringComparison.OrdinalIgnoreCase));
                if (!hasInteractionObjective)
                    issues.Add(new(QuestDirectorStructureSeverity.Warning, "combat-transition", $"NPC '{npcId}' starts attacking the player without a same-step interaction or delivery objective that explains the transition.", stepId));
            }
        }
    }

    private static string[] NumericValues(string? value) =>
        (value ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(token => int.TryParse(token, out _))
            .ToArray();
}
