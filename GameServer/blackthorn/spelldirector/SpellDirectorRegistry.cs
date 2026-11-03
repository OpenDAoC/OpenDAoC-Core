using System;
using System.Collections.Generic;
using System.IO;
using DOL.GS;
using DOL.Logging;

namespace Blackthorn.GS.SpellDirector;

public static class SpellDirectorRegistry
{
    private static readonly Logger Log = LoggerManager.Create(typeof(SpellDirectorRegistry));
    private static readonly object Sync = new();
    private static IReadOnlyDictionary<int, SpellDirectorDefinition> _byId = new Dictionary<int, SpellDirectorDefinition>();
    private static IReadOnlyDictionary<string, SpellDirectorDefinition> _byKey = new Dictionary<string, SpellDirectorDefinition>(StringComparer.OrdinalIgnoreCase);
    private static string _directory = Path.Combine(AppContext.BaseDirectory, "spell-director");

    public static int Count => _byId.Count;
    public static string DirectoryPath => _directory;

    public static bool Initialize(string directory) { _directory = directory; return Reload(Array.Empty<SpellDirectorDefinition>(), out _); }

    public static bool Reload(IEnumerable<SpellDirectorDefinition> embedded, out string message)
    {
        try
        {
            LoadDefinitions(embedded, out Dictionary<int, SpellDirectorDefinition> loaded, out Dictionary<string, SpellDirectorDefinition> loadedByKey);

            List<Spell> live = new();
            foreach (SpellDirectorDefinition definition in loaded.Values)
                if (definition.Visibility == DirectorVisibility.Live) live.Add(definition.Spell);
            SkillBase.ReplaceDirectorSpells(live);
            lock (Sync) { _byId = loaded; _byKey = loadedByKey; }
            message = $"Loaded {live.Count} live Spell Director spell(s) ({loaded.Count} total definition(s)) from '{_directory}'.";
            Log.Info(message);
            return true;
        }
        catch (Exception exception)
        {
            message = $"Spell Director reload rejected; previous definitions remain active. {exception.Message}";
            Log.Error(message, exception);
            return false;
        }
    }

    public static bool Validate(IEnumerable<SpellDirectorDefinition> embedded, out string message) =>
        Validate(embedded, null, out message);

    /// <summary>
    /// Reads and parses the standalone spell files. Pass the result to Validate when validating
    /// many embedded spell sets in a row, so the files are not re-read for every set.
    /// </summary>
    public static IReadOnlyList<SpellDirectorDefinition> LoadFileDefinitions()
    {
        List<SpellDirectorDefinition> definitions = new();
        if (Directory.Exists(_directory))
            foreach (string path in Directory.EnumerateFiles(_directory, "*.spell.xml", SearchOption.AllDirectories))
                definitions.AddRange(SpellDirectorXmlLoader.LoadFile(path));
        return definitions;
    }

    public static bool Validate(IEnumerable<SpellDirectorDefinition> embedded, IReadOnlyList<SpellDirectorDefinition> fileDefinitions, out string message)
    {
        try
        {
            LoadDefinitions(embedded, out Dictionary<int, SpellDirectorDefinition> loaded, out _, fileDefinitions);
            List<Spell> live = new();
            foreach (SpellDirectorDefinition definition in loaded.Values)
                if (definition.Visibility == DirectorVisibility.Live) live.Add(definition.Spell);
            SkillBase.ValidateDirectorSpells(live);
            message = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            message = exception.Message;
            return false;
        }
    }

    public static bool TryGet(int id, out SpellDirectorDefinition definition) => _byId.TryGetValue(id, out definition);
    public static bool TryGet(string key, out SpellDirectorDefinition definition)
    {
        definition = null;
        return !string.IsNullOrWhiteSpace(key) && _byKey.TryGetValue(key, out definition);
    }

    public static bool TryResolve(string keyOrId, out SpellDirectorDefinition definition)
    {
        if (int.TryParse(keyOrId, out int id)) return TryGet(id, out definition);
        return TryGet(keyOrId, out definition);
    }

    private static void LoadDefinitions(
        IEnumerable<SpellDirectorDefinition> embedded,
        out Dictionary<int, SpellDirectorDefinition> loaded,
        out Dictionary<string, SpellDirectorDefinition> loadedByKey,
        IReadOnlyList<SpellDirectorDefinition> fileDefinitions = null)
    {
        loaded = new Dictionary<int, SpellDirectorDefinition>();
        loadedByKey = new Dictionary<string, SpellDirectorDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (SpellDirectorDefinition definition in fileDefinitions ?? LoadFileDefinitions())
            Add(loaded, loadedByKey, definition);
        if (embedded != null)
            foreach (SpellDirectorDefinition definition in embedded)
                Add(loaded, loadedByKey, definition);
    }

    private static void Add(Dictionary<int, SpellDirectorDefinition> definitions, Dictionary<string, SpellDirectorDefinition> definitionsByKey, SpellDirectorDefinition definition)
    {
        if (!definitionsByKey.TryAdd(definition.Key, definition))
            throw new InvalidOperationException($"Duplicate Spell Director key '{definition.Key}' in '{definition.SourcePath}' and '{definitionsByKey[definition.Key].SourcePath}'. Use a unique key attribute when spell names repeat.");
        if (!definitions.TryAdd(definition.Id, definition))
            throw new InvalidOperationException($"Spell Director keys '{definition.Key}' and '{definitions[definition.Id].Key}' generated the same runtime ID. Give one spell an explicit id to resolve this rare hash collision.");
    }
}
