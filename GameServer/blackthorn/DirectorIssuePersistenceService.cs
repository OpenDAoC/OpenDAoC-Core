using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.Logging;

namespace Blackthorn.GS;

internal sealed record DirectorLoadIssue(
    string DirectorType,
    string DirectorId,
    string DirectorName,
    string SourceFile,
    string ReferenceType,
    string ReferenceValue,
    string FailureReason);

internal static class DirectorIssuePersistenceService
{
    private static readonly Logger Log = LoggerManager.Create(typeof(DirectorIssuePersistenceService));

    public static void Replace(string directorType, IReadOnlyList<DirectorLoadIssue> issues)
    {
        if (directorType is not ("NPC" or "Quest"))
            throw new ArgumentException($"Unsupported DirectorIssues type '{directorType}'.", nameof(directorType));

        try
        {
            GameServer.Database.ExecuteNonQuery($"DELETE FROM `DirectorIssues` WHERE `DirectorType` = '{directorType}'");
            if (issues.Count == 0) return;

            DateTime detectedAt = DateTime.UtcNow;
            List<DataObject> rows = new(issues.Count);
            for (int index = 0; index < issues.Count; index++)
            {
                DirectorLoadIssue issue = issues[index];
                rows.Add(new DbDirectorIssue
                {
                    DirectorType = issue.DirectorType,
                    DirectorId = issue.DirectorId,
                    DirectorName = issue.DirectorName,
                    SourceFile = string.IsNullOrWhiteSpace(issue.SourceFile) ? "<unknown>" : issue.SourceFile,
                    ReferenceType = issue.ReferenceType,
                    ReferenceValue = issue.ReferenceValue,
                    FailureReason = string.IsNullOrWhiteSpace(issue.FailureReason) ? "Unknown director load failure." : issue.FailureReason,
                    DetectedAt = detectedAt
                });
            }
            GameServer.Database.AddObject(rows);
        }
        catch (Exception exception)
        {
            Log.Error($"Could not replace DirectorIssues rows for {directorType} Director definitions.", exception);
        }
    }
}
