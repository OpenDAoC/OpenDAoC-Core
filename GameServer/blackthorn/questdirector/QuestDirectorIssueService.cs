using System;
using System.Collections.Generic;
using Blackthorn.GS;

namespace Blackthorn.GS.QuestDirector;

public sealed record QuestDirectorLoadIssue(
    string QuestId,
    string QuestName,
    string SourceFile,
    string ReferenceType,
    string ReferenceValue,
    string FailureReason);

internal static class QuestDirectorIssueService
{
    public static void Replace(IReadOnlyList<QuestDirectorLoadIssue> issues)
    {
        List<DirectorLoadIssue> directorIssues = new(issues.Count);
        for (int index = 0; index < issues.Count; index++)
        {
            QuestDirectorLoadIssue issue = issues[index];
            directorIssues.Add(new DirectorLoadIssue(
                "Quest",
                issue.QuestId,
                issue.QuestName,
                issue.SourceFile,
                issue.ReferenceType,
                issue.ReferenceValue,
                issue.FailureReason));
        }

        DirectorIssuePersistenceService.Replace("Quest", directorIssues);
    }

    public static (string Type, string Value) ParseReference(string reason)
    {
        const string killMarker = "references unattackable kill target ";
        int killMarkerIndex = reason?.IndexOf(killMarker, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (killMarkerIndex >= 0)
        {
            int killQuoteStart = reason.IndexOf('\'', killMarkerIndex + killMarker.Length);
            if (killQuoteStart >= 0)
            {
                int killQuoteEnd = reason.IndexOf('\'', killQuoteStart + 1);
                string killValue = killQuoteEnd < 0 ? reason[(killQuoteStart + 1)..] : reason[(killQuoteStart + 1)..killQuoteEnd];
                return ("unattackable kill target", killValue);
            }
        }
        const string marker = "references missing ";
        int markerIndex = reason?.IndexOf(marker, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (markerIndex < 0) return (string.Empty, string.Empty);
        int typeStart = markerIndex + marker.Length;
        int quoteStart = reason.IndexOf('\'', typeStart);
        if (quoteStart < 0) return (reason[typeStart..].Trim().TrimEnd('.'), string.Empty);
        int quoteEnd = reason.IndexOf('\'', quoteStart + 1);
        string type = reason[typeStart..quoteStart].Trim();
        string value = quoteEnd < 0 ? reason[(quoteStart + 1)..] : reason[(quoteStart + 1)..quoteEnd];
        return (type, value);
    }
}
