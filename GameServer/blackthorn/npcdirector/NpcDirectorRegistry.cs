using System;
using System.Collections.Generic;
using System.IO;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.Movement;
using DOL.Logging;

namespace Blackthorn.GS.NpcDirector;

public static class NpcDirectorRegistry
{
    private static readonly Logger Log = LoggerManager.Create(typeof(NpcDirectorRegistry));
    private static readonly object Sync = new();
    private static IReadOnlyDictionary<string, NpcDirectorDefinition> _byId =
        new Dictionary<string, NpcDirectorDefinition>(StringComparer.OrdinalIgnoreCase);
    private static string _directory = System.IO.Path.Combine(AppContext.BaseDirectory, "npc-director");

    public static int Count => _byId.Count;
    public static string DirectoryPath => _directory;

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
            if (!string.IsNullOrWhiteSpace(_directory) && Directory.Exists(_directory))
            {
                foreach (string path in Directory.EnumerateFiles(_directory, "*.npc.xml", SearchOption.AllDirectories))
                {
                    try
                    {
                        NpcDirectorDefinition definition = NpcDirectorXmlLoader.LoadFile(path);
                        ValidateDatabaseReferences(definition, path);
                        if (!loadedById.TryAdd(definition.Id, definition))
                            throw new InvalidOperationException($"More than one NPC Director definition has id '{definition.Id}'.");
                    }
                    catch (Exception exception)
                    {
                        string error = $"Skipped '{path}': {exception.Message}";
                        errors.Add(error);
                        Log.Error(error, exception);
                    }
                }
            }

            lock (Sync)
            {
                _byId = loadedById;
            }

            message = $"Loaded {loadedById.Count} NPC Director definition(s).";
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
                    if (scriptDefinition.Spawn != null && npcs[i].LoadedFromScript)
                    {
                        if (!fixedSpawns.Add(scriptDefinition.Id))
                        {
                            npcs[i].Delete();
                            continue;
                        }
                        ApplyScriptDefinition(npcs[i], scriptDefinition, true);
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
        int spawned = SpawnMissingFixedDefinitions(fixedSpawns);
        message = $"{message} Rebound {rebound} live NPC instance(s) and spawned {spawned} script-owned NPC(s).";
        return true;
    }

    public static bool SpawnScriptOwned(out string message)
    {
        try
        {
            HashSet<string> present = new(StringComparer.OrdinalIgnoreCase);
            List<GameNPC> npcs = WorldMgr.GetAllNPCs();
            for (int i = 0; i < npcs.Count; i++)
                if (npcs[i].LoadedFromScript && npcs[i].Brain is NpcDirectorBrain brain)
                    present.Add(brain.DefinitionId);
            int spawned = SpawnMissingFixedDefinitions(present);
            message = $"Spawned {spawned} fixed NPC Director NPC(s).";
            Log.Info(message);
            return true;
        }
        catch (Exception exception)
        {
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
            LoadedFromScript = true
        };
        NpcDirectorBrain brain = new(definition)
        {
            AggroLevel = definition.Passive ? 0 : 100,
            AggroRange = 500
        };
        created.SetOwnBrain(brain);
        if (!created.AddToWorld())
        {
            error = $"Could not add NPC Director definition '{definitionId}' to the world.";
            return false;
        }

        npc = created;
        error = null;
        return true;
    }

    private static int SpawnMissingFixedDefinitions(HashSet<string> present)
    {
        int spawned = 0;
        foreach (NpcDirectorDefinition definition in _byId.Values)
        {
            if (definition.Spawn == null || present.Contains(definition.Id))
                continue;
            GameNPC npc = new();
            ApplyScriptDefinition(npc, definition, false);
            npc.SetOwnBrain(new NpcDirectorBrain(definition)
            {
                AggroLevel = definition.Passive ? 0 : 100,
                AggroRange = 500
            });
            if (!npc.AddToWorld())
                throw new InvalidOperationException($"Could not add fixed NPC Director definition '{definition.Id}' to region {definition.Spawn.RegionId}.");
            present.Add(definition.Id);
            spawned++;
        }
        return spawned;
    }

    private static void ApplyScriptDefinition(GameNPC npc, NpcDirectorDefinition definition, bool moveExisting)
    {
        NpcDirectorSpawnDefinition spawn = definition.Spawn;
        npc.Name = definition.Name;
        npc.GuildName = definition.GuildName;
        npc.Model = definition.Model;
        npc.Level = definition.Level;
        npc.Size = definition.Size;
        npc.Realm = (eRealm)definition.Realm;
        npc.MaxSpeedBase = definition.Speed;
        npc.LoadedFromScript = true;
        if (moveExisting && npc.ObjectState == GameObject.eObjectState.Active)
            npc.MoveTo(spawn.RegionId, spawn.X, spawn.Y, spawn.Z, spawn.Heading);
        else
        {
            npc.CurrentRegionID = spawn.RegionId;
            npc.X = spawn.X;
            npc.Y = spawn.Y;
            npc.Z = spawn.Z;
            npc.Heading = spawn.Heading;
        }
    }

    private static void ValidateDatabaseReferences(NpcDirectorDefinition definition, string path)
    {
        for (int i = 0; i < definition.Cues.Count; i++)
        {
            NpcDirectorCueDefinition cue = definition.Cues[i];
            ValidateConditions(cue.Conditions, path);
            ValidateActions(cue.Actions, path);
        }
        for (int i = 0; i < definition.Events.Count; i++)
        {
            ValidateConditions(definition.Events[i].Conditions, path);
            ValidateActions(definition.Events[i].Actions, path);
        }
    }

    private static void ValidateConditions(IReadOnlyList<NpcDirectorConditionDefinition> conditions, string path)
    {
        for (int i = 0; i < conditions.Count; i++)
        {
            NpcDirectorConditionDefinition condition = conditions[i];
            if (condition.Type == NpcDirectorConditionType.DbPathExists && MovementMgr.LoadPath(condition.Value) == null)
                throw new InvalidOperationException($"{path}: database path '{condition.Value}' does not exist.");
        }
    }

    private static void ValidateActions(IReadOnlyList<NpcDirectorActionDefinition> actions, string path)
    {
        for (int i = 0; i < actions.Count; i++)
        {
            NpcDirectorActionDefinition action = actions[i];
            if (action.Type == NpcDirectorActionType.FollowDbPath && MovementMgr.LoadPath(action.Value) == null)
                throw new InvalidOperationException($"{path}: database path '{action.Value}' does not exist.");
            if (action.Type == NpcDirectorActionType.Cast &&
                (!int.TryParse(action.Value, out int spellId) || SkillBase.GetSpellByID(spellId) == null))
                throw new InvalidOperationException($"{path}: spell '{action.Value}' does not exist. Spell references must be database spell IDs.");
        }
    }
}
