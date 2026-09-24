using System;
using System.Collections.Generic;
using System.IO;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Movement;
using DOL.Logging;
using Blackthorn.GS;
using Blackthorn.GS.SpellDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.GS.NpcDirector;

public static class NpcDirectorRegistry
{
    public const string PlayerAttackableProperty = "NPC_DIRECTOR_PLAYER_ATTACKABLE";
    private static readonly Logger Log = LoggerManager.Create(typeof(NpcDirectorRegistry));
    private static readonly object Sync = new();
    private static IReadOnlyDictionary<string, NpcDirectorDefinition> _byId =
        new Dictionary<string, NpcDirectorDefinition>(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<DirectorLoadIssue> _loadIssues = Array.Empty<DirectorLoadIssue>();
    private static string _directory = System.IO.Path.Combine(AppContext.BaseDirectory, "npc-director");

    public static int Count => _byId.Count;
    public static string DirectoryPath => _directory;

    public static bool IsPlayerAttackable(GameNPC npc) =>
        npc?.TempProperties.GetProperty<bool>(PlayerAttackableProperty) == true;

    public static bool Initialize(string directory)
    {
        _directory = directory;
        return Reload(out _);
    }

    public static bool Reload(out string message)
    {
        try
        {
            Dictionary<string, NpcDirectorDefinition> loadedById = new(StringComparer.OrdinalIgnoreCase);
            List<string> errors = new();
            List<DirectorLoadIssue> issues = new();
            IReadOnlyDictionary<string, string> overloads = DirectorOverloadStore.Load();
            if (!string.IsNullOrWhiteSpace(_directory) && Directory.Exists(_directory))
            {
                foreach (string path in Directory.EnumerateFiles(_directory, "*.npc.xml", SearchOption.AllDirectories))
                {
                    NpcDirectorDefinition definition = null;
                    try
                    {
                        definition = LoadDefinition(path, overloads);
                        ValidateDatabaseReferences(definition, path);
                        _ = definition.EventIndex;
                        if (!loadedById.TryAdd(definition.Id, definition))
                            throw new InvalidOperationException($"More than one NPC Director definition has id '{definition.Id}'.");
                    }
                    catch (Exception exception)
                    {
                        string error = $"Skipped '{path}': {exception.Message}";
                        errors.Add(error);
                        issues.Add(new DirectorLoadIssue(
                            "NPC",
                            definition?.Id,
                            definition?.Name,
                            path,
                            "definition",
                            definition?.Id,
                            exception.Message));
                        Log.Error(error, exception);
                    }
                }
            }

            if (!SpellDirectorRegistry.Reload(CollectEmbeddedSpells(loadedById.Values, QuestDirectorRegistry.Definitions), out string spellMessage))
                throw new InvalidOperationException(spellMessage);

            lock (Sync)
            {
                _byId = loadedById;
                _loadIssues = issues.ToArray();
            }
            DirectorIssuePersistenceService.Replace("NPC", issues);

            message = $"Loaded {loadedById.Count} NPC Director definition(s). {spellMessage}";
            if (errors.Count > 0)
                message = $"{message} Skipped {errors.Count} invalid file(s). {string.Join(" | ", errors)}";
            Log.Info(message);
            return true;
        }
        catch (Exception exception)
        {
            message = $"NPC Director reload rejected; previous definitions remain active. {exception.Message}";
            Log.Error(message, exception);
            return false;
        }
    }

    private static NpcDirectorDefinition LoadDefinition(string path, IReadOnlyDictionary<string, string> overloads)
    {
        if (DirectorOverloadStore.TryGet(overloads, path, _directory, out string contents))
            return NpcDirectorXmlLoader.Parse(contents, path);

        return NpcDirectorXmlLoader.LoadFile(path);
    }

    public static bool ReloadAndRebind(out string message)
    {
        if (!Reload(out message))
            return false;

        int rebound = 0;
        HashSet<string> fixedSpawns = new(StringComparer.OrdinalIgnoreCase);
        List<GameNPC> npcs = WorldMgr.GetAllNPCs();
        for (int i = 0; i < npcs.Count; i++)
        {
            if (npcs[i].Brain is NpcDirectorBrain directorBrain)
            {
                if (TryGetById(directorBrain.DefinitionId, out NpcDirectorDefinition scriptDefinition))
                {
                    if (scriptDefinition.Spawn != null && string.Equals(npcs[i].InternalID, scriptDefinition.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!fixedSpawns.Add(scriptDefinition.Id))
                        {
                            npcs[i].Delete();
                            continue;
                        }
                        ApplyQuestNpcFlags(npcs[i], scriptDefinition);
                    }
                    directorBrain.Reload(scriptDefinition);
                    rebound++;
                }
                else if (npcs[i].LoadedFromScript)
                    npcs[i].Delete();
                else
                    npcs[i].SetOwnBrain(new StandardMobBrain());
            }
        }
        List<DirectorLoadIssue> issues = GetLoadIssuesSnapshot();
        BindPersistedNpcs(npcs, fixedSpawns);
        int spawned = SpawnMissingFixedDefinitions(fixedSpawns, issues, out int failed);
        DirectorIssuePersistenceService.Replace("NPC", issues);
        message = $"{message} Rebound {rebound} live NPC instance(s) and spawned {spawned} persistent NPC(s).";
        if (failed > 0)
            message = $"{message} Failed to spawn {failed} persistent NPC(s); see DirectorIssues.";
        return true;
    }

    public static bool SpawnScriptOwned(out string message)
    {
        List<DirectorLoadIssue> issues = GetLoadIssuesSnapshot();
        try
        {
            HashSet<string> present = new(StringComparer.OrdinalIgnoreCase);
            List<GameNPC> npcs = WorldMgr.GetAllNPCs();
            BindPersistedNpcs(npcs, present);
            int spawned = SpawnMissingFixedDefinitions(present, issues, out int failed);
            DirectorIssuePersistenceService.Replace("NPC", issues);
            message = $"Spawned {spawned} fixed NPC Director NPC(s).";
            if (failed > 0)
                message = $"{message} Failed to spawn {failed} fixed NPC Director NPC(s); see DirectorIssues.";
            Log.Info(message);
            return true;
        }
        catch (Exception exception)
        {
            issues.Add(new DirectorLoadIssue("NPC", null, null, _directory, "startup", null, exception.Message));
            DirectorIssuePersistenceService.Replace("NPC", issues);
            message = $"Could not spawn script-owned NPC Director NPCs. {exception.Message}";
            Log.Error(message, exception);
            return false;
        }
    }

    public static bool TryGetById(string id, out NpcDirectorDefinition definition)
    {
        IReadOnlyDictionary<string, NpcDirectorDefinition> snapshot = _byId;
        if (!string.IsNullOrWhiteSpace(id) && snapshot.TryGetValue(id, out definition))
            return true;
        definition = null;
        return false;
    }

    public static IEnumerable<NpcDirectorDefinition> Definitions => _byId.Values;

    internal static List<SpellDirectorDefinition> CollectEmbeddedSpells(IEnumerable<NpcDirectorDefinition> npcs, IEnumerable<QuestDirectorDefinition> quests)
    {
        List<SpellDirectorDefinition> spells = new();
        foreach (NpcDirectorDefinition npc in npcs) if (npc.Spells != null) spells.AddRange(npc.Spells);
        foreach (QuestDirectorDefinition quest in quests) if (quest.Spells != null) spells.AddRange(quest.Spells);
        return spells;
    }

    public static bool TrySpawn(string definitionId, GamePlayer anchor, out GameNPC npc, out string error)
    {
        npc = null;
        if (!TryGetById(definitionId, out NpcDirectorDefinition definition))
        {
            error = $"NPC Director definition '{definitionId}' was not found.";
            return false;
        }
        if (anchor?.CurrentRegion == null)
        {
            error = "The spawning player is not in an active region.";
            return false;
        }

        GameNPC created = new()
        {
            Name = definition.Name,
            GuildName = definition.GuildName,
            Model = definition.Model,
            Level = definition.Level,
            Size = definition.Size,
            Realm = (eRealm)definition.Realm,
            MaxSpeedBase = definition.Speed,
            X = anchor.X,
            Y = anchor.Y,
            Z = anchor.Z,
            Heading = anchor.Heading,
            CurrentRegion = anchor.CurrentRegion,
            RespawnInterval = definition.RespawnInterval,
            LoadedFromScript = true
        };
        ApplyQuestNpcFlags(created, definition);
        NpcDirectorBrain brain = new(definition)
        {
            AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
            AggroRange = definition.AggroRange
        };
        created.SetOwnBrain(brain);
        ApplyEquipment(created, definition);
        if (!created.AddToWorld())
        {
            error = $"Could not add NPC Director definition '{definitionId}' to the world.";
            return false;
        }

        npc = created;
        error = null;
        return true;
    }

    internal static bool TrySpawnAt(string definitionId, Region region, int x, int y, int z, ushort heading, out GameNPC npc)
    {
        npc = null;
        if (region == null || !TryGetById(definitionId, out NpcDirectorDefinition definition))
            return false;

        GameNPC created = new()
        {
            Name = definition.Name,
            GuildName = definition.GuildName,
            Model = definition.Model,
            Level = definition.Level,
            Size = definition.Size,
            Realm = (eRealm)definition.Realm,
            MaxSpeedBase = definition.Speed,
            X = x,
            Y = y,
            Z = z,
            Heading = heading,
            CurrentRegion = region,
            RespawnInterval = definition.RespawnInterval,
            LoadedFromScript = true
        };
        ApplyQuestNpcFlags(created, definition);
        created.SetOwnBrain(new NpcDirectorBrain(definition)
        {
            AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
            AggroRange = definition.AggroRange
        });
        ApplyEquipment(created, definition);
        if (!created.AddToWorld())
            return false;

        npc = created;
        return true;
    }

    private static int SpawnMissingFixedDefinitions(HashSet<string> present, List<DirectorLoadIssue> issues, out int failed)
    {
        int spawned = 0;
        failed = 0;
        foreach (NpcDirectorDefinition definition in _byId.Values)
        {
            if (definition.Spawn == null || present.Contains(definition.Id))
                continue;

            try
            {
                DbMob mob = GameServer.Database.FindObjectByKey<DbMob>(definition.Id);
                ushort spawnRegion = definition.Spawn.RegionId;
                if (mob != null)
                {
                    bool spawnChanged = mob.Region != spawnRegion
                        || mob.X != definition.Spawn.X
                        || mob.Y != definition.Spawn.Y
                        || mob.Z != definition.Spawn.Z
                        || mob.Heading != definition.Spawn.Heading;
                    if (spawnChanged)
                    {
                        mob.Region = spawnRegion;
                        mob.X = definition.Spawn.X;
                        mob.Y = definition.Spawn.Y;
                        mob.Z = definition.Spawn.Z;
                        mob.Heading = definition.Spawn.Heading;
                        if (!GameServer.Database.SaveObject(mob))
                            throw new InvalidOperationException($"Could not update persisted director mob '{definition.Id}' spawn.");
                    }
                }
                Region region = WorldMgr.GetRegion(spawnRegion);
                if (region == null || region.IsInstance)
                    throw new InvalidOperationException($"Persistent director region {spawnRegion} is unavailable or instanced.");
                if (mob == null)
                {
                    mob = CreateDefaultMob(definition);
                    if (!GameServer.Database.AddObject(mob))
                        throw new InvalidOperationException($"Could not insert director mob '{definition.Id}'.");
                }
                GameNPC npc = new();
                npc.LoadFromDatabase(mob);
                ApplyConfiguredRespawn(npc, definition);
                ApplyQuestNpcFlags(npc, definition);
                npc.SetOwnBrain(new NpcDirectorBrain(definition)
                {
                    AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
                    AggroRange = definition.AggroRange
                });
                ApplyEquipment(npc, definition);
                if (!npc.AddToWorld())
                    throw new InvalidOperationException($"Could not add fixed NPC Director definition '{definition.Id}' to region {definition.Spawn.RegionId}.");
                present.Add(definition.Id);
                spawned++;
            }
            catch (Exception exception)
            {
                failed++;
                string failure = $"Could not spawn fixed NPC Director definition '{definition.Id}' in region {definition.Spawn.RegionId}: {exception.Message}";
                issues.Add(new DirectorLoadIssue(
                    "NPC",
                    definition.Id,
                    definition.Name,
                    definition.SourceFile,
                    "spawn",
                    definition.Spawn.RegionId.ToString(),
                    failure));
                Log.Error(failure, exception);
            }
        }
        return spawned;
    }

    private static List<DirectorLoadIssue> GetLoadIssuesSnapshot()
    {
        lock (Sync)
            return new List<DirectorLoadIssue>(_loadIssues);
    }

    // Called only during startup/reload, after ordinary database mobs have loaded.
    internal static void BindPersistedNpcs(List<GameNPC> npcs, HashSet<string> present)
    {
        for (int i = 0; i < npcs.Count; i++)
        {
            GameNPC npc = npcs[i];
            if (!TryGetById(npc.InternalID, out NpcDirectorDefinition definition) || definition.Spawn == null)
                continue;
            if (!present.Add(definition.Id))
                continue;
            npc.LoadedFromScript = false;
            ApplyConfiguredRespawn(npc, definition);
            ApplyQuestNpcFlags(npc, definition);
            if (npc.Brain is NpcDirectorBrain brain)
                brain.Reload(definition);
            else
                npc.SetOwnBrain(new NpcDirectorBrain(definition)
                {
                    AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
                    AggroRange = definition.AggroRange
                });
            ApplyEquipment(npc, definition);
        }
    }

    internal static DbMob CreateDefaultMob(NpcDirectorDefinition definition)
    {
        NpcDirectorSpawnDefinition spawn = definition.Spawn;
        return new DbMob
        {
            ObjectId = definition.Id,
            Name = definition.Name,
            Guild = definition.GuildName,
            Model = definition.Model,
            Level = definition.Level,
            Size = definition.Size,
            Realm = definition.Realm,
            Speed = definition.Speed,
            Region = spawn.RegionId,
            X = spawn.X,
            Y = spawn.Y,
            Z = spawn.Z,
            Heading = spawn.Heading,
            RespawnInterval = ToDatabaseRespawnInterval(definition.RespawnInterval),
            Flags = definition.Flags | (definition.Passive ? (uint)GameNPC.eFlags.PEACE : 0),
            AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
            AggroRange = definition.AggroRange
        };
    }

    private static void ApplyConfiguredRespawn(GameNPC npc, NpcDirectorDefinition definition)
    {
        if (npc == null || definition == null || definition.RespawnInterval <= 0 || npc.RespawnInterval > 0)
            return;

        npc.RespawnInterval = definition.RespawnInterval;
    }

    private static int ToDatabaseRespawnInterval(int respawnIntervalMilliseconds)
    {
        if (respawnIntervalMilliseconds <= 0)
            return -1;

        return Math.Max(1, respawnIntervalMilliseconds / 1000);
    }

    private static void ApplyQuestNpcFlags(GameNPC npc, NpcDirectorDefinition definition)
    {
        npc.Flags |= (GameNPC.eFlags)definition.Flags;

        // Passive Director NPCs remain protected; active encounter NPCs must be
        // attackable, so their persisted PEACE bit must also be cleared.
        if (definition.Passive)
            npc.Flags |= GameNPC.eFlags.PEACE;
        else
            npc.Flags &= ~GameNPC.eFlags.PEACE;

        // Realm 0 definitions are encounter actors. Keep them player-attackable even
        // though PEACE normally blocks all attacks through the server rules.
        if (definition.Realm == 0)
            npc.TempProperties.SetProperty(PlayerAttackableProperty, true);
    }

    private static void ApplyEquipment(GameNPC npc, NpcDirectorDefinition definition)
    {
        if (npc == null || definition == null)
            return;

        if (!string.IsNullOrWhiteSpace(definition.EquipmentTemplateID))
            npc.LoadEquipmentTemplateFromDatabase(definition.EquipmentTemplateID);

        if (definition.Equipment == null || definition.Equipment.Count == 0)
            return;

        GameNpcInventoryTemplate template = new();
        for (int i = 0; i < definition.Equipment.Count; i++)
        {
            NpcDirectorEquipmentDefinition item = definition.Equipment[i];
            template.AddNPCEquipment(item.Slot, item.Model, item.Color, item.Effect, item.Extension);
        }
        npc.Inventory = template.CloseTemplate();
    }

    private static void ValidateDatabaseReferences(NpcDirectorDefinition definition, string path)
    {
        for (int i = 0; i < definition.Cues.Count; i++)
        {
            NpcDirectorCueDefinition cue = definition.Cues[i];
            ValidateConditions(cue.Conditions, path);
            ValidateActions(cue.Actions, definition.Spells, path);
        }
        for (int i = 0; i < definition.Events.Count; i++)
        {
            ValidateConditions(definition.Events[i].Conditions, path);
            ValidateActions(definition.Events[i].Actions, definition.Spells, path);
        }
    }

    private static void ValidateConditions(IReadOnlyList<NpcDirectorConditionDefinition> conditions, string path)
    {
        for (int i = 0; i < conditions.Count; i++)
        {
            NpcDirectorConditionDefinition condition = conditions[i];
            if (condition.Type == NpcDirectorConditionType.DbPathExists && !MovementMgr.HasUsablePath(condition.Value))
                throw new InvalidOperationException($"{path}: database path '{condition.Value}' does not exist.");
        }
    }

    private static void ValidateActions(IReadOnlyList<NpcDirectorActionDefinition> actions, IReadOnlyList<SpellDirectorDefinition> embeddedSpells, string path)
    {
        for (int i = 0; i < actions.Count; i++)
        {
            NpcDirectorActionDefinition action = actions[i];
            if (action.Type == NpcDirectorActionType.FollowDbPath && !MovementMgr.HasUsablePath(action.Value))
                throw new InvalidOperationException($"{path}: database path '{action.Value}' does not exist.");
            if (action.Type == NpcDirectorActionType.Cast)
            {
                if (int.TryParse(action.Value, out int spellId))
                {
                    if (SkillBase.GetSpellByID(spellId) == null && !ContainsSpell(embeddedSpells, spellId))
                        throw new InvalidOperationException($"{path}: spell ID '{action.Value}' does not exist in the database or this director's <spells> block.");
                }
                else if (!ContainsSpell(embeddedSpells, action.Value) && !SpellDirectorRegistry.TryGet(action.Value, out _))
                    throw new InvalidOperationException($"{path}: Spell Director key '{action.Value}' does not exist in this director's <spells> block or the standalone registry.");
            }
        }
    }

    private static bool ContainsSpell(IReadOnlyList<SpellDirectorDefinition> spells, int id)
    {
        if (spells == null) return false;
        for (int i = 0; i < spells.Count; i++) if (spells[i].Id == id && spells[i].Visibility == DirectorVisibility.Live) return true;
        return false;
    }

    private static bool ContainsSpell(IReadOnlyList<SpellDirectorDefinition> spells, string key)
    {
        if (spells == null) return false;
        for (int i = 0; i < spells.Count; i++) if (string.Equals(spells[i].Key, key, StringComparison.OrdinalIgnoreCase) && spells[i].Visibility == DirectorVisibility.Live) return true;
        return false;
    }
}
