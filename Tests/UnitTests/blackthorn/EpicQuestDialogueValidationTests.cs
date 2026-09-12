using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Blackthorn.UnitTests;

public sealed class EpicQuestDialogueValidationTests
{
    [Fact]
    public void EveryNpcSpokenEpicLinkHasAHandlerOnTheSpeaker()
    {
        DirectoryInfo directory = FindRepositoryRoot();
        string epicDirectory = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic");
        List<string> invalidLinks = [];

        foreach (string path in Directory.GetFiles(epicDirectory, "*.quest.xml", SearchOption.AllDirectories))
        {
            XDocument document = XDocument.Load(path);
            XElement quest = document.Root!;
            string startNpcId = (string?)quest.Attribute("startNpcId") ?? string.Empty;
            Dictionary<string, HashSet<string>> handlers = BuildWhisperHandlers(quest);

            foreach (XElement dialogue in quest.Descendants().Where(IsSpokenDialogue))
            {
                MatchCollection links = Regex.Matches(dialogue.Value, @"\[([^\]]+)\]");
                if (links.Count == 0)
                    continue;

                string speaker = GetSpeaker(dialogue, startNpcId);
                foreach (Match link in links)
                {
                    string phrase = link.Groups[1].Value;
                    if (speaker.Length == 0 || !handlers.TryGetValue(phrase, out HashSet<string>? speakers) || !speakers.Contains(speaker))
                        invalidLinks.Add($"{Path.GetFileName(path)}: [{phrase}] has no whisper handler on its speaking NPC.");
                }
            }

            foreach (XElement systemText in quest.Descendants().Where(element => element.Name.LocalName is "message" or "complete-quest"))
            {
                foreach (Match link in Regex.Matches(systemText.Value, @"\[([^\]]+)\]"))
                    invalidLinks.Add($"{Path.GetFileName(path)}: system text exposes inert whisper link [{link.Groups[1].Value}].");
            }
        }

        Assert.True(invalidLinks.Count == 0, string.Join(Environment.NewLine, invalidLinks));
    }

    private static Dictionary<string, HashSet<string>> BuildWhisperHandlers(XElement quest)
    {
        Dictionary<string, HashSet<string>> handlers = new(StringComparer.OrdinalIgnoreCase);

        foreach (XElement objective in quest.Descendants("whisper-npc"))
            AddHandler(handlers, (string?)objective.Attribute("phrase"), (string?)objective.Attribute("npcId"));

        foreach (XElement whisper in quest.Descendants("on-whisper"))
            AddHandler(handlers, (string?)whisper.Attribute("phrase"), (string?)whisper.Ancestors("npc").FirstOrDefault()?.Attribute("npcId"));

        return handlers;
    }

    private static void AddHandler(Dictionary<string, HashSet<string>> handlers, string? phrase, string? npcId)
    {
        if (string.IsNullOrWhiteSpace(phrase) || string.IsNullOrWhiteSpace(npcId))
            return;
        if (!handlers.TryGetValue(phrase, out HashSet<string>? speakers))
            handlers[phrase] = speakers = new(StringComparer.OrdinalIgnoreCase);
        speakers.Add(npcId);
    }

    private static bool IsSpokenDialogue(XElement element) =>
        element.Name.LocalName is "say" or "say-to-player" or "dialogue";

    private static string GetSpeaker(XElement dialogue, string startNpcId)
    {
        if (dialogue.Name.LocalName == "say")
            return (string?)dialogue.Attribute("npcId") ?? string.Empty;
        if (dialogue.Name.LocalName == "say-to-player")
            return (string?)dialogue.Ancestors("npc").FirstOrDefault()?.Attribute("npcId") ?? string.Empty;
        if (dialogue.Ancestors("on-accept").Any())
            return startNpcId;

        XElement? step = dialogue.Ancestors("step").FirstOrDefault();
        if (step == null)
            return string.Empty;

        string[] objectiveNpcs = step
            .Elements("objectives")
            .Elements()
            .Select(objective => (string?)objective.Attribute("npcId"))
            .Where(npcId => !string.IsNullOrWhiteSpace(npcId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()!;
        return objectiveNpcs.Length == 1 ? objectiveNpcs[0] : string.Empty;
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;
        return directory ?? throw new DirectoryNotFoundException("Could not find the epic quest directory.");
    }
}
