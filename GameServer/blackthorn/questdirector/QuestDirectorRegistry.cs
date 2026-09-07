using System;
using System.Collections.Generic;
using System.IO;
using DOL.Logging;
using DOL.GS;
using DOL.GS.Scripts;
using DOL.Database;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.SpellDirector;

namespace Blackthorn.GS.QuestDirector;

public interface IQuestDirectorReferenceValidator
{
    void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions);
}

public sealed class QuestDirectorNoOpReferenceValidator : IQuestDirectorReferenceValidator
{
    public static readonly QuestDirectorNoOpReferenceValidator Instance = new();
    private QuestDirectorNoOpReferenceValidator() { }
    public void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions) { }
}

public interface IQuestDirectorItemSynchronizer
{
    void Upsert(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions);
}

public sealed class QuestDirectorNoOpItemSynchronizer : IQuestDirectorItemSynchronizer
{
    public static readonly QuestDirectorNoOpItemSynchronizer Instance = new();
    private QuestDirectorNoOpItemSynchronizer() { }
    public void Upsert(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions) { }
}

public sealed class QuestDirectorDatabaseItemSynchronizer : IQuestDirectorItemSynchronizer
{
    public void Upsert(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        Dictionary<string, QuestDirectorItemDefinition> authored = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition quest in definitions.Values)
        foreach (QuestDirectorItemDefinition item in quest.Items) authored[item.Id] = item;
        if (authored.Count == 0) return;

        Dictionary<string, DbItemTemplate> existing = new(StringComparer.OrdinalIgnoreCase);
        foreach (DbItemTemplate item in GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(authored.Keys)))
            existing[item.Id_nb] = item;

        List<DbItemTemplate> synchronized = new(authored.Count);
        foreach (QuestDirectorItemDefinition definition in authored.Values)
        {
            if (existing.TryGetValue(definition.Id, out DbItemTemplate item))
            {
                synchronized.Add(item);
                if (item.Name == definition.Name && item.Model == definition.Model) continue;
                item.AllowUpdate = true;
                try
                {
                    item.Name = definition.Name;
                    item.Model = definition.Model;
                    if (!GameServer.Database.SaveObject(item)) throw new InvalidOperationException($"Could not update quest item template '{definition.Id}'.");
                }
                finally
                {
                    item.AllowUpdate = false;
                }
                GameServer.Database.UpdateInCache<DbItemTemplate>(item.Id_nb);
            }
            else
            {
                item = new DbItemTemplate { Id_nb = definition.Id, Name = definition.Name, Model = definition.Model };
                synchronized.Add(item);
                if (!GameServer.Database.AddObject(item)) throw new InvalidOperationException($"Could not create quest item template '{definition.Id}'.");
                GameServer.Database.UpdateInCache<DbItemTemplate>(item.Id_nb);
            }
        }
        StartDbCache.AddOrUpdateItemTemplates(synchronized);
    }
}

/// <summary>Owns the immutable source snapshot. Parsing and validation finish before the one atomic swap.</summary>
public static class QuestDirectorRegistry
{
    private static readonly Logger Log = LoggerManager.Create(typeof(QuestDirectorRegistry));
    private static readonly object Sync = new();
    private static IReadOnlyDictionary<string, QuestDirectorDefinition> _byId = new Dictionary<string, QuestDirectorDefinition>(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyDictionary<string, IReadOnlyList<QuestDirectorDefinition>> _byGiver = new Dictionary<string, IReadOnlyList<QuestDirectorDefinition>>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<WeakReference<QuestDirectorRuntimeState>> Live = new();
    private static string _directory = Path.Combine(AppContext.BaseDirectory, "quest-director");
    private static IQuestDirectorReferenceValidator _referenceValidator = QuestDirectorNoOpReferenceValidator.Instance;
    private static IQuestDirectorItemSynchronizer _itemSynchronizer = QuestDirectorNoOpItemSynchronizer.Instance;

    public static int Count => _byId.Count;
    public static string DirectoryPath => _directory;
    public static DateTimeOffset? LastSuccessfulReload { get; private set; }
    public static string LastDiagnostic { get; private set; } = "Not loaded.";
    public static IEnumerable<QuestDirectorDefinition> Definitions => _byId.Values;

    public static bool Initialize(string directory, IQuestDirectorReferenceValidator validator = null, IQuestDirectorItemSynchronizer itemSynchronizer = null) { _directory = directory; _referenceValidator = validator ?? QuestDirectorNoOpReferenceValidator.Instance; _itemSynchronizer = itemSynchronizer ?? QuestDirectorNoOpItemSynchronizer.Instance; return Reload(null, true, out _); }
    public static bool Validate(IQuestDirectorReferenceValidator validator, out string message) => LoadCandidate(validator, false, out _, out message);
    public static bool Reload(IQuestDirectorReferenceValidator validator, bool rebind, out string message)
    {
        if (!LoadCandidate(validator, true, out IReadOnlyDictionary<string, QuestDirectorDefinition> candidate, out message)) return false;
        int rebound = 0, retained = 0;
        if (rebind)
        {
            List<QuestDirectorRuntimeState> runtimes = new();
            lock (Sync)
            {
                for (int i = Live.Count - 1; i >= 0; i--)
                {
                    if (!Live[i].TryGetTarget(out QuestDirectorRuntimeState runtime)) { Live.RemoveAt(i); continue; }
                    runtimes.Add(runtime);
                }
            }
            // Never wait for a player while holding the registry gate. Runtime gates
            // are the owning player's gate, so rebind cannot split a quest transition.
            foreach (QuestDirectorRuntimeState runtime in runtimes)
                if (candidate.TryGetValue(runtime.QuestId, out QuestDirectorDefinition definition) && runtime.TryRebind(definition, out _)) rebound++; else retained++;
        }
        message += rebind ? $" Rebound {rebound} live quest(s); {retained} incompatible quest(s) retained their previous definitions." : string.Empty;
        LastDiagnostic = message; return true;
    }

    private static bool LoadCandidate(IQuestDirectorReferenceValidator validator, bool swap, out IReadOnlyDictionary<string, QuestDirectorDefinition> candidate, out string message)
    {
        try
        {
            Dictionary<string, QuestDirectorDefinition> loaded = new(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(_directory)) foreach (string path in Directory.EnumerateFiles(_directory, "*.quest.xml", SearchOption.AllDirectories))
            {
                QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
                if (!loaded.TryAdd(definition.Id, definition)) throw new InvalidOperationException($"Duplicate quest id '{definition.Id}'.");
                ValidateNpcDirectorReferences(definition);
                _ = QuestDirectorCompiledDefinition.For(definition);
            }
            (validator ?? _referenceValidator).ValidateBatch(loaded);
            ValidateItemDefinitions(loaded);
            if (swap) _itemSynchronizer.Upsert(loaded);
            if (swap && !SpellDirectorRegistry.Reload(NpcDirectorRegistry.CollectEmbeddedSpells(NpcDirectorRegistry.Definitions, loaded.Values), out string spellMessage))
                throw new InvalidOperationException(spellMessage);
            if (swap) lock (Sync)
            {
                _byId = loaded;
                _byGiver = BuildGiverIndex(loaded);
            }
            candidate = loaded; message = $"{(swap ? "Loaded" : "Validated")} {loaded.Count} Quest Director definition(s) from '{_directory}'.";
            if (swap) LastSuccessfulReload = DateTimeOffset.UtcNow;
            LastDiagnostic = message; TryLogInfo(message); return true;
        }
        catch (Exception ex)
        {
            candidate = null; message = $"Quest Director {(swap ? "reload" : "validation")} rejected; previous definitions and live behavior remain active. {ex.Message}";
            LastDiagnostic = message; TryLogError(message, ex); return false;
        }
    }

    private static void ValidateItemDefinitions(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        Dictionary<string, QuestDirectorItemDefinition> items = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition quest in definitions.Values)
        foreach (QuestDirectorItemDefinition item in quest.Items)
        {
            if (items.TryGetValue(item.Id, out QuestDirectorItemDefinition existing) && existing != item)
                throw new InvalidOperationException($"Quest item '{item.Id}' has conflicting definitions across Quest Director files.");
            items[item.Id] = item;
        }
    }


    private static void ValidateNpcDirectorReferences(QuestDirectorDefinition definition)
    {
        for (int stepIndex = 0; stepIndex < definition.Steps.Count; stepIndex++)
        for (int behaviorIndex = 0; behaviorIndex < definition.Steps[stepIndex].NpcBehaviors.Count; behaviorIndex++)
        {
            QuestDirectorNpcBehavior behavior = definition.Steps[stepIndex].NpcBehaviors[behaviorIndex];
            if (!string.IsNullOrWhiteSpace(behavior.DirectorId) && !NpcDirectorRegistry.TryGetById(behavior.DirectorId, out _))
                throw new InvalidOperationException($"Quest '{definition.Id}' step '{definition.Steps[stepIndex].Id}' references missing NPC Director definition '{behavior.DirectorId}'. Load NPC Director definitions before Quest Director definitions.");
        }
    }

    private static void TryLogInfo(string message) { try { Log.Info(message); } catch { /* Logger services are absent in parser-only unit tests. */ } }
    private static void TryLogError(string message, Exception exception) { try { Log.Error(message, exception); } catch { /* Logger services are absent in parser-only unit tests. */ } }

    public static bool TryGet(string id, out QuestDirectorDefinition definition) => _byId.TryGetValue(id, out definition);
    public static IReadOnlyList<QuestDirectorDefinition> GetByGiver(string giverId) =>
        !string.IsNullOrWhiteSpace(giverId) && _byGiver.TryGetValue(giverId, out IReadOnlyList<QuestDirectorDefinition> definitions)
            ? definitions
            : Array.Empty<QuestDirectorDefinition>();

    public static bool CanStart(string id, GamePlayer player, out string error)
    {
        if (!TryGet(id, out QuestDirectorDefinition definition))
        {
            error = $"Quest Director definition '{id}' was not found.";
            return false;
        }
        if (QuestDirectorNpcBehaviorService.TryGetRuntime(player, id, out QuestDirectorRuntimeState pending) && pending.HasScheduledActions)
        {
            error = $"Quest '{definition.Name}' still has pending actions.";
            return false;
        }
        if (!QuestDirectorPersistenceService.CanStart(player, definition, out error)) return false;
        if (player.Level < definition.MinLevel || player.Level > definition.MaxLevel)
        {
            error = $"'{definition.Name}' is available from level {definition.MinLevel} through {definition.MaxLevel}.";
            return false;
        }
        if (!QuestDirectorConditionEvaluator.MatchesAll(player, definition.Eligibility, definition.InitialState))
        {
            error = $"You do not meet the eligibility requirements for '{definition.Name}'.";
            return false;
        }
        error = null;
        return true;
    }
    private static int _pruneCursor;
    private static void Track(QuestDirectorRuntimeState runtime)
    {
        lock (Sync)
        {
            // Bounded amortized cleanup, even when staff never reload definitions.
            for (int scanned = 0; scanned < 8 && Live.Count > 0; scanned++)
            {
                if (_pruneCursor >= Live.Count) _pruneCursor = 0;
                if (Live[_pruneCursor].TryGetTarget(out _)) _pruneCursor++;
                else
                {
                    Live[_pruneCursor] = Live[Live.Count - 1];
                    Live.RemoveAt(Live.Count - 1);
                }
            }
            Live.Add(new(runtime));
        }
    }

    public static QuestDirectorRuntimeState CreateRuntime(string id)
    {
        if (!TryGet(id, out QuestDirectorDefinition definition)) throw new KeyNotFoundException($"Quest Director definition '{id}' was not found.");
        QuestDirectorRuntimeState runtime = new(definition); Track(runtime); return runtime;
    }

    public static QuestDirectorRuntimeState CreateRuntime(string id, GamePlayer player)
    {
        using var ownership = DirectorExecutionGate.For(player).Enter();
        QuestDirectorNpcBehaviorService.FlushEvents(player);
        if (!CanStart(id, player, out string startError)) throw new InvalidOperationException(startError);
        QuestDirectorDefinition definition = _byId[id];
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition => QuestDirectorConditionEvaluator.Matches(player, condition), owner: player);
        Track(runtime);
        QuestDirectorNpcBehaviorService.Attach(player, runtime);
        QuestDirectorActionExecutor.Execute(player, runtime, runtime.BoundDefinition.OnAccept, false);
        IReadOnlyList<QuestDirectorAction> startActions = runtime.GetCurrentStepStartActions();
        QuestDirectorActionExecutor.Execute(player, runtime, startActions, runtime.Status == QuestDirectorRuntimeStatus.Completed);
        QuestDirectorPersistenceService.Save(player, runtime);
        QuestDirectorNpcBehaviorService.ResumeTerminalState(player, runtime);
        return runtime;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<QuestDirectorDefinition>> BuildGiverIndex(
        IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        Dictionary<string, List<QuestDirectorDefinition>> mutable = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition definition in definitions.Values)
        {
            if (!mutable.TryGetValue(definition.StartNpcId, out List<QuestDirectorDefinition> quests))
                mutable[definition.StartNpcId] = quests = new();
            quests.Add(definition);
        }
        Dictionary<string, IReadOnlyList<QuestDirectorDefinition>> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, List<QuestDirectorDefinition>> pair in mutable)
        {
            pair.Value.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
            result[pair.Key] = pair.Value;
        }
        return result;
    }

    internal static QuestDirectorRuntimeState RestoreRuntime(QuestDirectorDefinition definition, QuestDirectorRuntimeSnapshot snapshot, GamePlayer player)
    {
        QuestDirectorRuntimeState runtime = new(definition, snapshot, conditionEvaluator: condition => QuestDirectorConditionEvaluator.Matches(player, condition), owner: player);
        Track(runtime);
        QuestDirectorNpcBehaviorService.Attach(player, runtime);
        return runtime;
    }
}
