using System;
using System.Collections.Generic;
using System.IO;
using DOL.Logging;
using DOL.GS;
using DOL.GS.Scripts;
using DOL.Database;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.SpellDirector;
using System.Linq;

namespace Blackthorn.GS.QuestDirector;

public interface IQuestDirectorReferenceValidator
{
    void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions);
}

public interface IQuestDirectorIsolatingReferenceValidator : IQuestDirectorReferenceValidator
{
    void ValidateDefinition(QuestDirectorDefinition definition, IReadOnlyDictionary<string, QuestDirectorDefinition> allDefinitions);

    /// <summary>
    /// Called before a run of ValidateDefinition calls over <paramref name="definitions"/>, so a
    /// validator can fetch shared data once instead of once per quest. Dispose ends the run.
    /// </summary>
    IDisposable BeginIsolatedValidation(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions) => null;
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
        {
            if (quest.Visibility != DirectorVisibility.Live) continue;
            foreach (QuestDirectorItemDefinition item in quest.Items) authored[item.Id] = item;
        }
        if (authored.Count == 0) return;

        Dictionary<string, DbItemTemplate> existing = new(StringComparer.OrdinalIgnoreCase);
        foreach (DbItemTemplate item in GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(authored.Keys)))
            existing[item.Id_nb] = item;

        string[] templateIds = authored.Values
            .Select(definition => definition.TemplateId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Dictionary<string, DbItemTemplate> templates = new(StringComparer.OrdinalIgnoreCase);
        if (templateIds.Length > 0)
        {
            foreach (DbItemTemplate template in GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(templateIds)))
                templates[template.Id_nb] = template;
        }

        List<DbItemTemplate> synchronized = new(authored.Count);
        foreach (QuestDirectorItemDefinition definition in authored.Values)
        {
            if (existing.TryGetValue(definition.Id, out DbItemTemplate item))
            {
                synchronized.Add(item);
                DbItemTemplate template = null;
                if (!string.IsNullOrWhiteSpace(definition.TemplateId))
                {
                    if (!templates.TryGetValue(definition.TemplateId, out template))
                        throw new InvalidOperationException($"Could not find base item template '{definition.TemplateId}' for quest item '{definition.Id}'.");
                }

                bool descriptionChanged = item.Description != definition.Description;
                int model = ResolveModel(definition, template);
                bool needsBaseTemplate = template != null &&
                    (item.Object_Type == 0 || item.Item_Type == 0 || item.Model == 0 || item.Realm != ResolveRealm(definition));
                if (item.Name == definition.Name && item.Model == model && !needsBaseTemplate && !descriptionChanged && definition.Stats == null) continue;
                item.AllowUpdate = true;
                try
                {
                    if (template != null)
                    {
                        CopyTemplateProperties(item, template);
                        item.Realm = ResolveRealm(definition);
                    }
                    item.Name = definition.Name;
                    item.Model = model;
                    item.Description = definition.Description;
                    ApplyStats(item, definition.Stats);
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
                if (!string.IsNullOrWhiteSpace(definition.TemplateId))
                {
                    if (!templates.TryGetValue(definition.TemplateId, out DbItemTemplate template))
                        throw new InvalidOperationException($"Could not find base item template '{definition.TemplateId}' for quest item '{definition.Id}'.");
                    item = new DbItemTemplate(template);
                    item.Id_nb = definition.Id;
                    item.Name = definition.Name;
                    item.Model = ResolveModel(definition, template);
                    item.Description = definition.Description;
                    item.Realm = ResolveRealm(definition);
                }
                else
                {
                    item = new DbItemTemplate { Id_nb = definition.Id, Name = definition.Name, Model = definition.Model, Description = definition.Description };
                }
                ApplyStats(item, definition.Stats);
                synchronized.Add(item);
                if (!GameServer.Database.AddObject(item)) throw new InvalidOperationException($"Could not create quest item template '{definition.Id}'.");
                GameServer.Database.UpdateInCache<DbItemTemplate>(item.Id_nb);
            }
        }
        StartDbCache.AddOrUpdateItemTemplates(synchronized);
    }

    internal static void ApplyStats(DbItemTemplate item, QuestDirectorItemStats stats)
    {
        if (stats == null) return;
        if (stats.Level.HasValue) item.Level = stats.Level.Value;
        if (stats.Quality.HasValue) item.Quality = stats.Quality.Value;
        if (stats.DpsAf.HasValue) item.DPS_AF = stats.DpsAf.Value;
        if (stats.SpeedAbs.HasValue) item.SPD_ABS = stats.SpeedAbs.Value;
        if (stats.Hand.HasValue) item.Hand = stats.Hand.Value;
        if (stats.DamageType.HasValue) item.Type_Damage = stats.DamageType.Value;
        if (stats.ObjectType.HasValue) item.Object_Type = stats.ObjectType.Value;
        if (stats.ItemType.HasValue) item.Item_Type = stats.ItemType.Value;
        if (stats.Weight.HasValue) item.Weight = stats.Weight.Value;
        if (stats.Bonus.HasValue) item.Bonus = stats.Bonus.Value;
        if (stats.Bonus1.HasValue) item.Bonus1 = stats.Bonus1.Value;
        if (stats.Bonus1Type.HasValue) item.Bonus1Type = stats.Bonus1Type.Value;
        if (stats.Bonus2.HasValue) item.Bonus2 = stats.Bonus2.Value;
        if (stats.Bonus2Type.HasValue) item.Bonus2Type = stats.Bonus2Type.Value;
        if (stats.Bonus3.HasValue) item.Bonus3 = stats.Bonus3.Value;
        if (stats.Bonus3Type.HasValue) item.Bonus3Type = stats.Bonus3Type.Value;
        if (stats.Bonus4.HasValue) item.Bonus4 = stats.Bonus4.Value;
        if (stats.Bonus4Type.HasValue) item.Bonus4Type = stats.Bonus4Type.Value;
        if (stats.Bonus5.HasValue) item.Bonus5 = stats.Bonus5.Value;
        if (stats.Bonus5Type.HasValue) item.Bonus5Type = stats.Bonus5Type.Value;
        if (stats.Bonus6.HasValue) item.Bonus6 = stats.Bonus6.Value;
        if (stats.Bonus6Type.HasValue) item.Bonus6Type = stats.Bonus6Type.Value;
        if (stats.SpellId.HasValue) item.SpellID = stats.SpellId.Value;
        if (stats.Charges.HasValue) item.Charges = stats.Charges.Value;
        if (stats.MaxCharges.HasValue) item.MaxCharges = stats.MaxCharges.Value;
        if (stats.CanUseEvery.HasValue) item.CanUseEvery = stats.CanUseEvery.Value;
        if (stats.ProcSpellId.HasValue) item.ProcSpellID = stats.ProcSpellId.Value;
        if (stats.BonusLevel.HasValue) item.BonusLevel = stats.BonusLevel.Value;
        if (stats.LevelRequirement.HasValue) item.LevelRequirement = stats.LevelRequirement.Value;
        if (stats.Realm.HasValue) item.Realm = stats.Realm.Value;
        if (stats.Utility.HasValue) item.Utility = stats.Utility.Value;
        if (!string.IsNullOrWhiteSpace(stats.AllowedClasses)) item.AllowedClasses = stats.AllowedClasses;
    }

    /// <summary>
    /// A template-backed quest item may omit model when the classic base template already
    /// carries the correct appearance. Never replace that verified appearance with zero.
    /// </summary>
    internal static int ResolveModel(QuestDirectorItemDefinition definition, DbItemTemplate template) =>
        definition.Model > 0 ? definition.Model : template?.Model ?? 0;

    // A base template only lends a quest item its look and stats. Its realm belongs to the
    // base item (an Albion cloak, say), so the quest item is usable by any realm unless the
    // quest sets <stats realm="..."/> itself.
    internal static int ResolveRealm(QuestDirectorItemDefinition definition) =>
        definition.Stats?.Realm ?? 0;

    private static void CopyTemplateProperties(DbItemTemplate target, DbItemTemplate source)
    {
        target.TranslationId = source.TranslationId;
        target.ExamineArticle = source.ExamineArticle;
        target.MessageArticle = source.MessageArticle;
        target.Level = source.Level;
        target.Quality = source.Quality;
        target.DPS_AF = source.DPS_AF;
        target.SPD_ABS = source.SPD_ABS;
        target.Hand = source.Hand;
        target.Type_Damage = source.Type_Damage;
        target.Object_Type = source.Object_Type;
        target.Item_Type = source.Item_Type;
        target.Color = source.Color;
        target.Emblem = source.Emblem;
        target.Effect = source.Effect;
        target.Weight = source.Weight;
        target.Extension = source.Extension;
        target.SalvageExtension = source.SalvageExtension;
        target.Bonus = source.Bonus;
        target.Bonus1 = source.Bonus1;
        target.Bonus2 = source.Bonus2;
        target.Bonus3 = source.Bonus3;
        target.Bonus4 = source.Bonus4;
        target.Bonus5 = source.Bonus5;
        target.Bonus6 = source.Bonus6;
        target.Bonus7 = source.Bonus7;
        target.Bonus8 = source.Bonus8;
        target.Bonus9 = source.Bonus9;
        target.Bonus10 = source.Bonus10;
        target.ExtraBonus = source.ExtraBonus;
        target.Bonus1Type = source.Bonus1Type;
        target.Bonus2Type = source.Bonus2Type;
        target.Bonus3Type = source.Bonus3Type;
        target.Bonus4Type = source.Bonus4Type;
        target.Bonus5Type = source.Bonus5Type;
        target.Bonus6Type = source.Bonus6Type;
        target.Bonus7Type = source.Bonus7Type;
        target.Bonus8Type = source.Bonus8Type;
        target.Bonus9Type = source.Bonus9Type;
        target.Bonus10Type = source.Bonus10Type;
        target.ExtraBonusType = source.ExtraBonusType;
        target.CanUseEvery = source.CanUseEvery;
        target.SpellID = source.SpellID;
        target.Charges = source.Charges;
        target.MaxCharges = source.MaxCharges;
        target.SpellID1 = source.SpellID1;
        target.Charges1 = source.Charges1;
        target.MaxCharges1 = source.MaxCharges1;
        target.ProcChance = source.ProcChance;
        target.ProcSpellID = source.ProcSpellID;
        target.ProcSpellID1 = source.ProcSpellID1;
        target.PoisonSpellID = source.PoisonSpellID;
        target.PoisonCharges = source.PoisonCharges;
        target.PoisonMaxCharges = source.PoisonMaxCharges;
        target.IsPickable = source.IsPickable;
        target.IsDropable = source.IsDropable;
        target.CanDropAsLoot = source.CanDropAsLoot;
        target.IsTradable = source.IsTradable;
        target.Price = source.Price;
        target.MaxCount = source.MaxCount;
        target.PackSize = source.PackSize;
        target.IsIndestructible = source.IsIndestructible;
        target.IsNotLosingDur = source.IsNotLosingDur;
        target.Realm = source.Realm;
        target.AllowedClasses = source.AllowedClasses;
        target.Flags = source.Flags;
        target.BonusLevel = source.BonusLevel;
        target.LevelRequirement = source.LevelRequirement;
        target.PackageID = source.PackageID;
        target.Description = source.Description;
        target.ClassType = source.ClassType;
        target.SalvageYieldID = source.SalvageYieldID;
        target.DropsInGame = source.DropsInGame;
        target.Utility = source.Utility;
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
    private static IReadOnlyDictionary<string, byte> _questItemIds = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyDictionary<string, byte> _rewardItemIds = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyDictionary<string, byte> _ordinaryItemIds = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

    public static int Count => _byId.Count;
    public static string DirectoryPath => _directory;
    public static DateTimeOffset? LastSuccessfulReload { get; private set; }
    public static string LastDiagnostic { get; private set; } = "Not loaded.";
    public static IEnumerable<QuestDirectorDefinition> Definitions => _byId.Values;
    public static IReadOnlyList<QuestDirectorLoadIssue> Issues { get; private set; } = Array.Empty<QuestDirectorLoadIssue>();

    public static bool IsQuestItemId(string itemId)
    {
        return !string.IsNullOrWhiteSpace(itemId) && _questItemIds.ContainsKey(itemId);
    }

    public static bool IsRewardItemId(string itemId)
    {
        return !string.IsNullOrWhiteSpace(itemId) && _rewardItemIds.ContainsKey(itemId);
    }

    /// <summary>
    /// True for an item id live quests treat as ordinary: an objective item that players provide,
    /// or a formal completion reward. Rows marked by older rules can be unlocked.
    /// </summary>
    public static bool IsOrdinaryItemId(string itemId)
    {
        return !string.IsNullOrWhiteSpace(itemId) &&
            (_rewardItemIds.ContainsKey(itemId) ||
             (_ordinaryItemIds.ContainsKey(itemId) && !_questItemIds.ContainsKey(itemId)));
    }

    public static bool Initialize(string directory, IQuestDirectorReferenceValidator validator = null, IQuestDirectorItemSynchronizer itemSynchronizer = null)
    {
        _directory = directory;
        _referenceValidator = validator ?? QuestDirectorNoOpReferenceValidator.Instance;
        _itemSynchronizer = itemSynchronizer ?? QuestDirectorNoOpItemSynchronizer.Instance;
        QuestDirectorIssueService.Replace(Array.Empty<QuestDirectorLoadIssue>());
        return Reload(null, true, out _);
    }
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
            Dictionary<string, string> sourcePaths = new(StringComparer.OrdinalIgnoreCase);
            List<string> errors = new();
            List<QuestDirectorLoadIssue> issues = new();
            IReadOnlyDictionary<string, string> overloads = DirectorOverloadStore.Load();
            if (Directory.Exists(_directory)) foreach (string path in Directory.EnumerateFiles(_directory, "*.quest.xml", SearchOption.AllDirectories))
            {
                QuestDirectorDefinition definition = null;
                try
                {
                    definition = LoadDefinition(path, overloads);
                    if (!loaded.TryAdd(definition.Id, definition)) throw new InvalidOperationException($"Duplicate quest id '{definition.Id}'.");
                    sourcePaths.Add(definition.Id, path);
                    ValidateNpcDirectorReferences(definition);
                    _ = QuestDirectorCompiledDefinition.For(definition);
                }
                catch (Exception exception)
                {
                    AddSkippedError(errors, issues, path, definition, exception);
                }
            }
            IQuestDirectorReferenceValidator activeValidator = validator ?? _referenceValidator;
            if (activeValidator is IQuestDirectorIsolatingReferenceValidator isolatingValidator)
                RemoveInvalidDefinitions(loaded, sourcePaths, errors, issues, isolatingValidator);
            else
                activeValidator.ValidateBatch(loaded);
            RemoveDefinitionsWithConflictingItems(loaded, sourcePaths, errors, issues);
            RemoveDefinitionsWithInvalidSpells(loaded, sourcePaths, errors, issues);
            RemoveDefinitionsWithInvalidNextQuests(loaded, sourcePaths, errors, issues);
            if (activeValidator is IQuestDirectorIsolatingReferenceValidator finalValidator)
                RemoveInvalidDefinitions(loaded, sourcePaths, errors, issues, finalValidator);
            ApplyAutoRewards(loaded);
            Dictionary<string, byte> rewardItemIds = CollectRewardItemIds(loaded);
            Dictionary<string, byte> explicitOrdinaryItemIds = CollectExplicitOrdinaryItemIds(loaded);
            Dictionary<string, byte> questItemIds = CollectQuestItemIds(loaded, rewardItemIds, explicitOrdinaryItemIds);
            Dictionary<string, byte> ordinaryItemIds = CollectOrdinaryItemIds(loaded, questItemIds, rewardItemIds, explicitOrdinaryItemIds);
            if (swap) _itemSynchronizer.Upsert(loaded);
            if (swap && !SpellDirectorRegistry.Reload(NpcDirectorRegistry.CollectEmbeddedSpells(NpcDirectorRegistry.Definitions, loaded.Values), out string spellMessage))
                throw new InvalidOperationException(spellMessage);
            if (swap) lock (Sync)
            {
                _byId = loaded;
                _byGiver = BuildGiverIndex(loaded);
                _questItemIds = questItemIds;
                _rewardItemIds = rewardItemIds;
                _ordinaryItemIds = ordinaryItemIds;
                Issues = issues.ToArray();
                QuestDirectorMapAnchorCache.Replace(loaded);
            }
            if (swap) QuestDirectorIssueService.Replace(issues);
            if (swap) GetQuests.InvalidateAvailableQuestCatalog();
            if (swap) ItemDatabaseSearch.RefreshQuestRewards(loaded.Values);
            candidate = loaded; message = $"{(swap ? "Loaded" : "Validated")} {loaded.Count} Quest Director definition(s) from '{_directory}'.";
            if (errors.Count > 0) message += $" Skipped {errors.Count} invalid quest file(s). {string.Join(" | ", errors)}";
            if (swap) LastSuccessfulReload = DateTimeOffset.UtcNow;
            LastDiagnostic = message; TryLogInfo(message); return true;
        }
        catch (Exception ex)
        {
            candidate = null; message = $"Quest Director {(swap ? "reload" : "validation")} rejected; previous definitions and live behavior remain active. {ex.Message}";
            LastDiagnostic = message; TryLogError(message, ex); return false;
        }
    }

    private static QuestDirectorDefinition LoadDefinition(string path, IReadOnlyDictionary<string, string> overloads)
    {
        if (DirectorOverloadStore.TryGet(overloads, path, _directory, out string contents))
            return QuestDirectorXmlLoader.Parse(contents, path);

        return QuestDirectorXmlLoader.LoadFile(path);
    }

    /// <summary>
    /// Formal completion rewards are always ordinary items, even when their templates are authored
    /// under &lt;items&gt;. The reward set is collected first so reward IDs never become global
    /// quest-item IDs merely because a quest defines a custom reward template.
    /// </summary>
    private static Dictionary<string, byte> CollectRewardItemIds(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        Dictionary<string, byte> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition definition in definitions.Values)
        {
            if (definition.Visibility != DirectorVisibility.Live)
                continue;

            for (int rewardIndex = 0; rewardIndex < definition.Rewards.Items.Count; rewardIndex++)
                AddItemId(result, definition.Rewards.Items[rewardIndex].ItemId);
        }
        return result;
    }

    /// <summary>
    /// A give-item action can explicitly opt out of protection. That choice wins over a custom
    /// template declaration because the action is the authoritative delivery semantics.
    /// </summary>
    private static Dictionary<string, byte> CollectExplicitOrdinaryItemIds(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        Dictionary<string, byte> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition definition in definitions.Values)
        {
            if (definition.Visibility != DirectorVisibility.Live)
                continue;

            ForEachAction(definition, action =>
            {
                if (action.Type is "give-item" && !action.QuestItem)
                    AddItemId(result, action.Value);
            });
        }
        return result;
    }

    /// <summary>
    /// Protected quest items are authored progression items: custom items not used as formal rewards,
    /// what a quest hands out with protected give-item, and legacy repair items. Items a quest only
    /// asks for (objectives, remove-item, has-item) can be bought, crafted or looted, so their copies
    /// are never locked.
    /// </summary>
    private static Dictionary<string, byte> CollectQuestItemIds(
        IReadOnlyDictionary<string, QuestDirectorDefinition> definitions,
        IReadOnlyDictionary<string, byte> rewardItemIds,
        IReadOnlyDictionary<string, byte> explicitOrdinaryItemIds)
    {
        Dictionary<string, byte> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition definition in definitions.Values)
        {
            if (definition.Visibility != DirectorVisibility.Live)
                continue;

            for (int itemIndex = 0; itemIndex < definition.Items.Count; itemIndex++)
            {
                string itemId = definition.Items[itemIndex].Id;
                if (!rewardItemIds.ContainsKey(itemId) && !explicitOrdinaryItemIds.ContainsKey(itemId))
                    AddItemId(result, itemId);
            }
            for (int repairIndex = 0; repairIndex < definition.LegacyRepairItems.Count; repairIndex++)
            {
                string itemId = definition.LegacyRepairItems[repairIndex].ItemId;
                if (!rewardItemIds.ContainsKey(itemId) && !explicitOrdinaryItemIds.ContainsKey(itemId))
                    AddItemId(result, itemId);
            }
            ForEachAction(definition, action =>
            {
                // give-item questItem="false" hands out an ordinary item (e.g. the Thidranki intro orb).
                // Formal rewards win the ID-level classification; explicit protected grants still
                // mark their individual inventory copy before delivery.
                if (action.Type is "give-item" && action.QuestItem &&
                    !rewardItemIds.ContainsKey(action.Value) && !explicitOrdinaryItemIds.ContainsKey(action.Value))
                    AddItemId(result, action.Value);
            });
        }
        return result;
    }

    /// <summary>Every other item id live quests name. Rows of these marked by older rules get unlocked.</summary>
    private static Dictionary<string, byte> CollectOrdinaryItemIds(
        IReadOnlyDictionary<string, QuestDirectorDefinition> definitions,
        IReadOnlyDictionary<string, byte> questItemIds,
        IReadOnlyDictionary<string, byte> rewardItemIds,
        IReadOnlyDictionary<string, byte> explicitOrdinaryItemIds)
    {
        Dictionary<string, byte> result = new(StringComparer.OrdinalIgnoreCase);
        void AddOrdinary(string itemId)
        {
            if (!string.IsNullOrWhiteSpace(itemId))
                result[itemId] = 0;
        }
        void AddIfNotProtected(string itemId)
        {
            if (!string.IsNullOrWhiteSpace(itemId) && !questItemIds.ContainsKey(itemId))
                result[itemId] = 0;
        }

        foreach (QuestDirectorDefinition definition in definitions.Values)
        {
            if (definition.Visibility != DirectorVisibility.Live)
                continue;

            for (int itemIndex = 0; itemIndex < definition.Items.Count; itemIndex++)
            {
                string itemId = definition.Items[itemIndex].Id;
                if (rewardItemIds.ContainsKey(itemId) || explicitOrdinaryItemIds.ContainsKey(itemId))
                    AddOrdinary(itemId);
                else
                    AddIfNotProtected(itemId);
            }
            for (int rewardIndex = 0; rewardIndex < definition.Rewards.Items.Count; rewardIndex++)
                AddOrdinary(definition.Rewards.Items[rewardIndex].ItemId);

            ForEachAction(definition, action =>
            {
                if (action.Type is "give-item" && !action.QuestItem)
                    AddOrdinary(action.Value);
                else if (action.Type is "give-item" or "remove-item")
                    AddIfNotProtected(action.Value);
            });
            for (int stepIndex = 0; stepIndex < definition.Steps.Count; stepIndex++)
            {
                IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps[stepIndex].Objectives;
                for (int objectiveIndex = 0; objectiveIndex < objectives.Count; objectiveIndex++)
                    if (objectives[objectiveIndex].Type is "collect-item" or "use-item" or "equip-item" or "deliver-item")
                        AddIfNotProtected(objectives[objectiveIndex].ItemId);
            }
            for (int conditionIndex = 0; conditionIndex < definition.Eligibility.Count; conditionIndex++)
                if (definition.Eligibility[conditionIndex].Type.Equals("has-item", StringComparison.OrdinalIgnoreCase))
                    AddIfNotProtected(definition.Eligibility[conditionIndex].Value);
        }
        return result;
    }

    private static void ForEachAction(QuestDirectorDefinition definition, Action<QuestDirectorAction> visit)
    {
        void Visit(IReadOnlyList<QuestDirectorAction> actions)
        {
            for (int i = 0; i < actions.Count; i++)
                visit(actions[i]);
        }

        Visit(definition.OnAccept);
        Visit(definition.OnDecline);
        Visit(definition.OnAbandon);
        for (int stepIndex = 0; stepIndex < definition.Steps.Count; stepIndex++)
        {
            QuestDirectorStep step = definition.Steps[stepIndex];
            Visit(step.OnStart);
            Visit(step.OnProgress);
            Visit(step.OnComplete);
        }
    }

    private static void AddItemId(Dictionary<string, byte> result, string itemId)
    {
        if (!string.IsNullOrWhiteSpace(itemId))
            result[itemId] = 0;
    }

    private static void RemoveInvalidDefinitions(
        Dictionary<string, QuestDirectorDefinition> definitions,
        IReadOnlyDictionary<string, string> sourcePaths,
        List<string> errors,
        List<QuestDirectorLoadIssue> issues,
        IQuestDirectorIsolatingReferenceValidator validator)
    {
        using IDisposable validationRun = validator.BeginIsolatedValidation(definitions);
        bool removed;
        do
        {
            removed = false;
            foreach (string id in definitions.Keys.OrderBy(key => sourcePaths[key], StringComparer.OrdinalIgnoreCase).ToArray())
            {
                try
                {
                    validator.ValidateDefinition(definitions[id], definitions);
                }
                catch (Exception exception)
                {
                    QuestDirectorDefinition definition = definitions[id];
                    definitions.Remove(id);
                    AddSkippedError(errors, issues, sourcePaths[id], definition, exception);
                    removed = true;
                }
            }
        } while (removed);
    }

    private static void RemoveDefinitionsWithConflictingItems(
        Dictionary<string, QuestDirectorDefinition> definitions,
        IReadOnlyDictionary<string, string> sourcePaths,
        List<string> errors,
        List<QuestDirectorLoadIssue> issues)
    {
        Dictionary<string, QuestDirectorItemDefinition> items = new(StringComparer.OrdinalIgnoreCase);
        foreach (string id in definitions.Keys.OrderBy(key => sourcePaths[key], StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                foreach (QuestDirectorItemDefinition item in definitions[id].Items)
                {
                    if (items.TryGetValue(item.Id, out QuestDirectorItemDefinition existing) && existing != item)
                        throw new InvalidOperationException($"Quest item '{item.Id}' has conflicting definitions across Quest Director files.");
                }
                foreach (QuestDirectorItemDefinition item in definitions[id].Items) items[item.Id] = item;
            }
            catch (Exception exception)
            {
                QuestDirectorDefinition definition = definitions[id];
                definitions.Remove(id);
                AddSkippedError(errors, issues, sourcePaths[id], definition, exception);
            }
        }
    }

    private static void RemoveDefinitionsWithInvalidSpells(
        Dictionary<string, QuestDirectorDefinition> definitions,
        IReadOnlyDictionary<string, string> sourcePaths,
        List<string> errors,
        List<QuestDirectorLoadIssue> issues)
    {
        List<SpellDirectorDefinition> accepted = NpcDirectorRegistry.CollectEmbeddedSpells(NpcDirectorRegistry.Definitions, Array.Empty<QuestDirectorDefinition>());
        // Parse the standalone spell files once for the whole pass, not once per quest.
        IReadOnlyList<SpellDirectorDefinition> spellFiles = SpellDirectorRegistry.LoadFileDefinitions();
        if (!SpellDirectorRegistry.Validate(accepted, spellFiles, out string baseError))
            throw new InvalidOperationException(baseError);
        foreach (string id in definitions.Keys.OrderBy(key => sourcePaths[key], StringComparer.OrdinalIgnoreCase).ToArray())
        {
            if (definitions[id].Spells == null || definitions[id].Spells.Count == 0)
                continue;
            List<SpellDirectorDefinition> candidate = new(accepted);
            candidate.AddRange(definitions[id].Spells);
            if (SpellDirectorRegistry.Validate(candidate, spellFiles, out string spellError))
            {
                accepted = candidate;
                continue;
            }
            QuestDirectorDefinition definition = definitions[id];
            definitions.Remove(id);
            AddSkippedError(errors, issues, sourcePaths[id], definition, new InvalidOperationException(spellError));
        }
    }

    private static void RemoveDefinitionsWithInvalidNextQuests(
        Dictionary<string, QuestDirectorDefinition> definitions,
        IReadOnlyDictionary<string, string> sourcePaths,
        List<string> errors,
        List<QuestDirectorLoadIssue> issues)
    {
        bool removed;
        do
        {
            removed = false;
            foreach (string id in definitions.Keys.OrderBy(key => sourcePaths[key], StringComparer.OrdinalIgnoreCase).ToArray())
            {
                QuestDirectorDefinition definition = definitions[id];
                if (string.IsNullOrWhiteSpace(definition.NextQuestId)) continue;
                if (!definitions.TryGetValue(definition.NextQuestId, out QuestDirectorDefinition next))
                {
                    definitions.Remove(id);
                    AddSkippedError(errors, issues, sourcePaths[id], definition, new InvalidOperationException($"Quest '{id}' references missing next quest '{definition.NextQuestId}'."));
                    removed = true;
                    continue;
                }
                if (next.MinLevel < definition.MinLevel)
                {
                    definitions.Remove(id);
                    AddSkippedError(errors, issues, sourcePaths[id], definition, new InvalidOperationException($"Quest '{id}' points backward from level {definition.MinLevel} to level {next.MinLevel}."));
                    removed = true;
                }
            }
        } while (removed);
    }

    private static void AddSkippedError(List<string> errors, List<QuestDirectorLoadIssue> issues, string path, QuestDirectorDefinition definition, Exception exception)
    {
        for (int index = 0; index < issues.Count; index++)
            if (string.Equals(issues[index].SourceFile, path, StringComparison.OrdinalIgnoreCase)) return;
        string error = $"Skipped '{path}': {exception.Message}";
        errors.Add(error);
        (string referenceType, string referenceValue) = QuestDirectorIssueService.ParseReference(exception.Message);
        issues.Add(new QuestDirectorLoadIssue(definition?.Id, definition?.Name, path, referenceType, referenceValue, exception.Message));
        TryLogError(error, exception);
    }

    private static void ValidateNpcDirectorReferences(QuestDirectorDefinition definition)
    {
        for (int stepIndex = 0; stepIndex < definition.Steps.Count; stepIndex++)
        for (int behaviorIndex = 0; behaviorIndex < definition.Steps[stepIndex].NpcBehaviors.Count; behaviorIndex++)
        {
            QuestDirectorNpcBehavior behavior = definition.Steps[stepIndex].NpcBehaviors[behaviorIndex];
            string directorId = QuestDirectorCompiledDefinition.ResolveDirectorId(behavior);
            if (!string.IsNullOrWhiteSpace(directorId) && !NpcDirectorRegistry.TryGetById(directorId, out _))
                throw new InvalidOperationException($"Quest '{definition.Id}' step '{definition.Steps[stepIndex].Id}' references missing NPC Director definition '{directorId}'. Load NPC Director definitions before Quest Director definitions.");
        }
    }

    /// <summary>
    /// Fills in experience="auto" / money="auto" rewards once the batch is validated, so every
    /// NPC and mob the calculator looks up is known to exist.
    /// </summary>
    private static void ApplyAutoRewards(Dictionary<string, QuestDirectorDefinition> loaded)
    {
        foreach (QuestDirectorDefinition definition in loaded.Values.Where(d => d.Rewards.AutoExperience || d.Rewards.AutoMoney).ToList())
        {
            try
            {
                QuestDirectorRewardCalculator.Result result = QuestDirectorRewardCalculator.Calculate(definition);
                loaded[definition.Id] = definition with { Rewards = QuestDirectorRewardCalculator.Apply(definition, result) };
                TryLogInfo($"Quest Director '{definition.Id}' auto rewards: {result.Lines.LastOrDefault(line => line.StartsWith("total")) ?? result.Lines[^1]}");
                if (definition.Rewards.AutoExperience)
                {
                    int level = Math.Clamp(definition.MinLevel, 1, 50);
                    double units = result.Units;
                    if (units < QuestDirectorRewardCalculator.MinUnitsPerLevel * level || units > QuestDirectorRewardCalculator.MaxUnitsPerLevel * level)
                        TryLogWarn($"Quest Director '{definition.Id}' has {units:0.#} units; a level {level} quest should have " +
                            $"{QuestDirectorRewardCalculator.MinUnitsPerLevel * level:0.#}-{QuestDirectorRewardCalculator.MaxUnitsPerLevel * level:0.#}.");
                }
            }
            catch (Exception exception)
            {
                TryLogError($"Quest Director '{definition.Id}' auto rewards could not be calculated; it pays nothing until fixed.", exception);
            }
        }
    }

    private static void TryLogInfo(string message) { try { Log.Info(message); } catch { /* Logger services are absent in parser-only unit tests. */ } }
    private static void TryLogWarn(string message) { try { Log.Warn(message); } catch { /* Logger services are absent in parser-only unit tests. */ } }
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
        return CanStart(player, definition, out error);
    }

    /// <summary>
    /// The same answer without the reason. Catalog builds ask this for every definition of every
    /// player and bot poll, and formatting a sentence per refused quest was a steady stream of garbage.
    /// </summary>
    public static bool CanStart(string id, GamePlayer player) =>
        TryGet(id, out QuestDirectorDefinition definition) && CanStart(player, definition, describe: false, out _);

    public static bool CanStart(GamePlayer player, QuestDirectorDefinition definition) =>
        CanStart(player, definition, describe: false, out _);

    /// <summary>
    /// Eligibility check against a supplied definition rather than the registry key. Shared by the
    /// catalog and by navigation so "can this player start it" is answered in exactly one place.
    /// </summary>
    public static bool CanStart(GamePlayer player, QuestDirectorDefinition definition, out string error) =>
        CanStart(player, definition, describe: true, out error);

    private static bool CanStart(GamePlayer player, QuestDirectorDefinition definition, bool describe, out string error)
    {
        if (definition == null)
        {
            error = "Quest Director definition was not found.";
            return false;
        }
        if (definition.Visibility != DirectorVisibility.Live)
        {
            error = describe ? $"'{definition.Name}' is not live." : null;
            return false;
        }
        if (QuestDirectorNpcBehaviorService.TryGetRuntime(player, definition.Id, out QuestDirectorRuntimeState pending) && pending.HasScheduledActions)
        {
            error = describe ? $"Quest '{definition.Name}' still has pending actions." : null;
            return false;
        }
        if (!QuestDirectorPersistenceService.CanStart(player, definition, describe, out error)) return false;
        if (player.Level < definition.MinLevel || player.Level > definition.MaxLevel)
        {
            error = describe ? $"'{definition.Name}' is available from level {definition.MinLevel} through {definition.MaxLevel}." : null;
            return false;
        }
        if (!QuestDirectorConditionEvaluator.MatchesAll(player, definition.Eligibility, definition.InitialState))
        {
            error = describe ? $"You do not meet the eligibility requirements for '{definition.Name}'." : null;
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
        QuestDirectorNpcBehaviorService.Attach(player, runtime, announceAssignment: true);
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
            if (definition.Visibility != DirectorVisibility.Live) continue;
            if (!mutable.TryGetValue(definition.StartNpcId, out List<QuestDirectorDefinition> quests))
                mutable[definition.StartNpcId] = quests = new();
            quests.Add(definition);
            foreach (QuestDirectorOfferNpc offerNpc in definition.OfferNpcs)
            {
                if (!mutable.TryGetValue(offerNpc.NpcId, out quests)) mutable[offerNpc.NpcId] = quests = new();
                if (!quests.Contains(definition)) quests.Add(definition);
            }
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
