using System;
using System.Collections.Generic;
using System.IO;
using DOL.Database;
using DOL.Logging;

namespace Blackthorn.GS;

/// <summary>
/// Loads database-backed Director XML replacements once per Director reload.
/// </summary>
internal static class DirectorOverloadStore
{
    private static readonly Logger Log = LoggerManager.Create(typeof(DirectorOverloadStore));

    public static IReadOnlyDictionary<string, string> Load()
    {
        Dictionary<string, string> overrides = new(StringComparer.OrdinalIgnoreCase);
        IObjectDatabase database = DOL.GS.GameServer.Instance?.IDatabase;
        if (database == null)
            return overrides;

        try
        {
            List<DbDirectorOverload> rows = database.SelectAllObjects<DbDirectorOverload>();
            for (int i = 0; i < rows.Count; i++)
            {
                DbDirectorOverload row = rows[i];
                if (row == null || string.IsNullOrWhiteSpace(row.Key))
                    continue;

                overrides[Normalize(row.Key)] = row.Contents ?? string.Empty;
            }
        }
        catch (Exception exception)
        {
            // A database problem must not make the file-based Director deployment
            // unusable. The next reload will try the database again.
            Log.Warn("Could not load directoroverload rows; using Director files.", exception);
        }

        return overrides;
    }

    public static bool TryGet(
        IReadOnlyDictionary<string, string> overrides,
        string path,
        string directorDirectory,
        out string contents)
    {
        contents = null;
        if (overrides == null || overrides.Count == 0 || string.IsNullOrWhiteSpace(path))
            return false;

        if (TryGet(overrides, path, out contents))
            return true;

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception)
        {
            return false;
        }

        if (TryGet(overrides, fullPath, out contents))
            return true;

        if (!string.IsNullOrWhiteSpace(directorDirectory))
        {
            try
            {
                if (TryGet(overrides, Path.GetRelativePath(directorDirectory, fullPath), out contents))
                    return true;
            }
            catch (Exception)
            {
                // The absolute path and the raw path remain valid lookup forms.
            }
        }

        if (TryGet(overrides, Path.GetFileName(fullPath), out contents))
            return true;

        try
        {
            if (TryGet(overrides, Path.GetRelativePath(AppContext.BaseDirectory, fullPath), out contents))
                return true;
        }
        catch (Exception)
        {
            // The absolute path and the raw path remain valid lookup forms.
        }

        return false;
    }

    private static bool TryGet(IReadOnlyDictionary<string, string> overrides, string key, out string contents)
    {
        return overrides.TryGetValue(Normalize(key), out contents);
    }

    private static string Normalize(string value)
    {
        string normalized = value.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized[2..];
        return normalized;
    }
}
