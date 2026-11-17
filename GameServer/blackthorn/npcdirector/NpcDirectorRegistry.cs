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
    public const string ProtectFromNpcAttacksProperty = "NPC_DIRECTOR_PROTECT_FROM_NPC_ATTACKS";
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

    public static bool IsProtectedFromNpcAttacks(GameNPC npc) =>
        npc?.TempProperties.GetProperty<bool>(ProtectFromNpcAttacksProperty) == true;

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
                        ApplySpawnOverride(definition, overloads);
                        ValidateNpcClassType(definition, path);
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
                    if (!IsRuntimeDefinition(scriptDefinition))
                    {
                        RemoveInactiveNpc(npcs[i], scriptDefinition);
                        continue;
                    }

                    if (scriptDefinition.Spawn != null && string.Equals(npcs[i].InternalID, scriptDefinition.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!IsExpectedNpcType(npcs[i], scriptDefinition))
                        {
                            npcs[i].Delete();
                            continue;
                        }
                        if (!fixedSpawns.Add(scriptDefinition.Id))
                        {
                            npcs[i].Delete();
                            continue;
                        }
                        if (!TryApplyDefinitionToNpc(npcs[i], scriptDefinition, out string applyError))
                        {
                            Log.Error($"Could not apply NPC Director definition '{scriptDefinition.Id}' to the live NPC during reload: {applyError}");
                            continue;
                        }
                        SynchronizePersistedMob(scriptDefinition);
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
        BindPersistedNpcs(npcs, fixedSpawns, synchronizeDatabase: true);
        int spawned = SpawnMissingFixedDefinitions(fixedSpawns, issues, out int failed);
        DirectorIssuePersistenceService.Replace("NPC", issues);
        NpcDirectorCheck.RecordFirstSeen();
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
            BindPersistedNpcs(npcs, present, synchronizeDatabase: true);
            int spawned = SpawnMissingFixedDefinitions(present, issues, out int failed);
            DirectorIssuePersistenceService.Replace("NPC", issues);
            NpcDirectorCheck.RecordFirstSeen();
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

    private const string SpawnOverrideKeyPrefix = "spawn:";

    private static string SpawnOverrideKey(string definitionId) => SpawnOverrideKeyPrefix + definitionId;

    /// <summary>
    /// GM-placed positions (/mob movehere) live in directoroverload as "spawn:&lt;id&gt;" =
    /// "regionId,x,y,z,heading" and replace the XML &lt;spawn&gt;, so they survive deploys
    /// while the rest of the definition still comes from git.
    /// </summary>
    private static void ApplySpawnOverride(NpcDirectorDefinition definition, IReadOnlyDictionary<string, string> overloads)
    {
        if (definition?.Spawn == null || overloads == null
            || !overloads.TryGetValue(SpawnOverrideKey(definition.Id), out string contents))
            return;

        string[] parts = (contents ?? string.Empty).Split(',');
        if (parts.Length != 5
            || !ushort.TryParse(parts[0], out ushort regionId)
            || !int.TryParse(parts[1], out int x)
            || !int.TryParse(parts[2], out int y)
            || !int.TryParse(parts[3], out int z)
            || !ushort.TryParse(parts[4], out ushort heading))
        {
            Log.Warn($"Ignoring malformed spawn override for NPC Director definition '{definition.Id}': '{contents}'.");
            return;
        }

        definition.Spawn = new NpcDirectorSpawnDefinition { RegionId = regionId, X = x, Y = y, Z = z, Heading = heading };
    }

    /// <summary>Saves a GM-placed position for a fixed-spawn definition (see <see cref="ApplySpawnOverride"/>).</summary>
    public static bool TryMoveSpawn(string id, ushort regionId, int x, int y, int z, ushort heading, out string message)
    {
        if (!TryGetById(id, out NpcDirectorDefinition definition) || definition.Spawn == null)
        {
            message = $"'{id}' is not a fixed-spawn NPC Director definition.";
            return false;
        }

        try
        {
            string key = SpawnOverrideKey(definition.Id);
            string contents = string.Join(",", regionId, x, y, z, heading);
            // Primary-key lookup: it quotes the column, and KEY is a reserved word in MariaDB.
            DbDirectorOverload row = GameServer.Database.FindObjectByKey<DbDirectorOverload>(key);
            bool saved;
            if (row == null)
                saved = GameServer.Database.AddObject(new DbDirectorOverload { Key = key, Contents = contents });
            else
            {
                row.Contents = contents;
                saved = GameServer.Database.SaveObject(row);
            }
            if (!saved)
                throw new InvalidOperationException("Could not save the directoroverload row.");

            definition.Spawn = new NpcDirectorSpawnDefinition { RegionId = regionId, X = x, Y = y, Z = z, Heading = heading };
            message = $"Director spawn for '{id}' saved (directoroverload '{key}'); it now overrides the XML spawn.";
            return true;
        }
        catch (Exception exception)
        {
            message = $"Could not save the director spawn for '{id}': {exception.Message}";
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
        if (!IsRuntimeDefinition(definition))
        {
            error = $"NPC Director definition '{definitionId}' is not live.";
            return false;
        }
        if (anchor?.CurrentRegion == null)
        {
            error = "The spawning player is not in an active region.";
            return false;
        }

        if (!TryCreateNpcInstance(definition, out GameNPC created, out error))
            return false;

        created.Name = definition.Name;
        created.GuildName = definition.GuildName;
        created.Model = definition.Model;
        created.Level = definition.Level;
        created.Size = definition.Size;
        created.Realm = (eRealm)definition.Realm;
        if (definition.FactionSpecified)
            created.Faction = FactionMgr.GetFactionByID(definition.FactionId);
        if (definition.BodyTypeSpecified)
            created.BodyType = definition.BodyType;
        if (definition.MeleeDamageTypeSpecified)
            created.MeleeDamageType = definition.MeleeDamageType;
        created.MaxSpeedBase = definition.Speed;
        created.X = anchor.X;
        created.Y = anchor.Y;
        created.Z = anchor.Z;
        created.Heading = anchor.Heading;
        created.CurrentRegion = anchor.CurrentRegion;
        created.RespawnInterval = definition.RespawnInterval;
        created.LoadedFromScript = true;
        ApplyQuestNpcFlags(created, definition);
        ApplyCloakAppearance(created, definition);
        NpcDirectorBrain brain = new(definition)
        {
            AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
            AggroRange = definition.AggroRange
        };
        created.SetOwnBrain(brain);
        ApplyEquipment(created, definition);
        created.Health = created.MaxHealth;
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
        if (!IsRuntimeDefinition(definition))
            return false;

        if (!TryCreateNpcInstance(definition, out GameNPC created, out _))
            return false;

        created.Name = definition.Name;
        created.GuildName = definition.GuildName;
        created.Model = definition.Model;
        created.Level = definition.Level;
        created.Size = definition.Size;
        created.Realm = (eRealm)definition.Realm;
        if (definition.FactionSpecified)
            created.Faction = FactionMgr.GetFactionByID(definition.FactionId);
        if (definition.BodyTypeSpecified)
            created.BodyType = definition.BodyType;
        if (definition.MeleeDamageTypeSpecified)
            created.MeleeDamageType = definition.MeleeDamageType;
        created.MaxSpeedBase = definition.Speed;
        created.X = x;
        created.Y = y;
        created.Z = z;
        created.Heading = heading;
        created.CurrentRegion = region;
        created.RespawnInterval = definition.RespawnInterval;
        created.LoadedFromScript = true;
        ApplyQuestNpcFlags(created, definition);
        ApplyCloakAppearance(created, definition);
        created.SetOwnBrain(new NpcDirectorBrain(definition)
        {
            AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
            AggroRange = definition.AggroRange
        });
        ApplyEquipment(created, definition);
        created.Health = created.MaxHealth;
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
            if (!IsRuntimeDefinition(definition) || definition.Spawn == null || present.Contains(definition.Id))
                continue;

            try
            {
                EnsurePersistentSpawnIsAvailable(definition);
                DbMob mob = SynchronizePersistedMob(definition);
                if (!TryCreateNpcInstance(definition, out GameNPC npc, out string createError))
                    throw new InvalidOperationException(createError);
                npc.LoadFromDatabase(mob);
                npc.SetOwnBrain(new NpcDirectorBrain(definition)
                {
                    AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
                    AggroRange = definition.AggroRange
                });
                if (!TryApplyDefinitionToNpc(npc, definition, out string applyError))
                    throw new InvalidOperationException(applyError);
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
    internal static void BindPersistedNpcs(List<GameNPC> npcs, HashSet<string> present, bool synchronizeDatabase = false)
    {
        for (int i = 0; i < npcs.Count; i++)
        {
            GameNPC npc = npcs[i];
            if (npc.ObjectState == GameObject.eObjectState.Deleted)
                continue;
            if (!TryGetById(npc.InternalID, out NpcDirectorDefinition definition) || definition.Spawn == null)
                continue;
            if (present.Contains(definition.Id))
                continue;

            if (!IsRuntimeDefinition(definition))
            {
                RemoveInactiveNpc(npc, definition);
                continue;
            }

            if (!IsExpectedNpcType(npc, definition))
            {
                npc.Delete();
                continue;
            }

            if (!TryApplyDefinitionToNpc(npc, definition, out string applyError))
            {
                Log.Error($"Could not apply NPC Director definition '{definition.Id}' to persisted NPC: {applyError}");
                continue;
            }

            if (synchronizeDatabase)
                SynchronizePersistedMob(definition);

            present.Add(definition.Id);
            npc.LoadedFromScript = false;
            if (npc.Brain is NpcDirectorBrain brain)
                brain.Reload(definition);
            else
                npc.SetOwnBrain(new NpcDirectorBrain(definition)
                {
                    AggroLevel = definition.Passive ? 0 : definition.AggroLevel,
                    AggroRange = definition.AggroRange
                });
        }
    }

    internal static DbMob CreateDefaultMob(NpcDirectorDefinition definition)
    {
        DbMob mob = new() { ObjectId = definition.Id };
        ApplyDefinitionToPersistedMob(mob, definition);
        return mob;
    }

    internal static void ApplyDefinitionToPersistedMob(DbMob mob, NpcDirectorDefinition definition)
    {
        if (mob == null)
            throw new ArgumentNullException(nameof(mob));
        if (definition == null)
            throw new ArgumentNullException(nameof(definition));
        if (!string.Equals(mob.ObjectId, definition.Id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Cannot apply NPC Director definition '{definition.Id}' to Mob row '{mob.ObjectId}'.");

        mob.ClassType = definition.ClassType;
        mob.Name = definition.Name;
        mob.Guild = definition.GuildName;
        mob.Model = definition.Model;
        mob.Level = definition.Level;
        mob.Size = definition.Size;
        mob.Realm = definition.Realm;
        if (definition.FactionSpecified)
            mob.FactionID = definition.FactionId;
        if (definition.BodyTypeSpecified)
            mob.BodyType = definition.BodyType;
        if (definition.MeleeDamageTypeSpecified)
            mob.MeleeDamageType = (int)definition.MeleeDamageType;
        mob.Speed = definition.Speed;
        mob.RespawnInterval = ToDatabaseRespawnInterval(definition.RespawnInterval);
        mob.Flags = GetConfiguredFlags(definition);
        mob.IsCloakHoodUp = definition.CloakHoodUp;
        mob.AggroLevel = definition.Passive ? 0 : definition.AggroLevel;
        mob.AggroRange = definition.AggroRange;
        mob.Brain = string.Empty;

        if (definition.Spawn != null)
        {
            mob.Region = definition.Spawn.RegionId;
            mob.X = definition.Spawn.X;
            mob.Y = definition.Spawn.Y;
            mob.Z = definition.Spawn.Z;
            mob.Heading = definition.Spawn.Heading;
        }

        if (definition.EquipmentSpecified)
            mob.EquipmentTemplateID = definition.EquipmentTemplateID ?? string.Empty;
    }

    private static int ToDatabaseRespawnInterval(int respawnIntervalMilliseconds)
    {
        if (respawnIntervalMilliseconds <= 0)
            return -1;

        return Math.Max(1, respawnIntervalMilliseconds / 1000);
    }

    private static uint GetConfiguredFlags(NpcDirectorDefinition definition)
    {
        uint flags = definition.Flags;
        if (definition.Passive)
            flags |= (uint)GameNPC.eFlags.PEACE;
        else
            flags &= ~(uint)GameNPC.eFlags.PEACE;
        return flags;
    }

    private static bool IsRuntimeDefinition(NpcDirectorDefinition definition) =>
        definition?.Visibility == DirectorVisibility.Live;

    private static void RemoveInactiveNpc(GameNPC npc, NpcDirectorDefinition definition)
    {
        if (npc == null || npc.ObjectState == GameObject.eObjectState.Deleted)
            return;

        if (definition?.Spawn != null)
        {
            try
            {
                // Fixed-spawn director NPCs own their Mob row. Remove the row as
                // well as the world object so the ordinary database loader cannot
                // resurrect a draft/archived definition on the next restart.
                npc.DeleteFromDatabase();
            }
            catch (Exception exception)
            {
                Log.Error($"Could not remove persisted inactive NPC Director definition '{definition.Id}' from the database.", exception);
            }
        }

        npc.Delete();
    }

    private static void EnsurePersistentSpawnIsAvailable(NpcDirectorDefinition definition)
    {
        if (definition.Spawn == null)
            return;

        Region region = WorldMgr.GetRegion(definition.Spawn.RegionId);
        if (region == null || region.IsInstance)
            throw new InvalidOperationException($"Persistent director region {definition.Spawn.RegionId} is unavailable or instanced.");
        if (region.GetZone(definition.Spawn.X, definition.Spawn.Y) == null)
            throw new InvalidOperationException($"Persistent director spawn ({definition.Spawn.X}, {definition.Spawn.Y}) is outside a zone in region {definition.Spawn.RegionId}.");
    }

    private static DbMob SynchronizePersistedMob(NpcDirectorDefinition definition)
    {
        EnsurePersistentSpawnIsAvailable(definition);
        DbMob mob = GameServer.Database.FindObjectByKey<DbMob>(definition.Id);
        if (mob == null)
        {
            mob = CreateDefaultMob(definition);
            if (!GameServer.Database.AddObject(mob))
                throw new InvalidOperationException($"Could not insert director mob '{definition.Id}'.");
            return mob;
        }

        ApplyDefinitionToPersistedMob(mob, definition);
        if (!GameServer.Database.SaveObject(mob))
            throw new InvalidOperationException($"Could not update persisted director mob '{definition.Id}'.");
        return mob;
    }

    private static bool TryApplyDefinitionToNpc(GameNPC npc, NpcDirectorDefinition definition, out string error)
    {
        error = null;
        if (npc == null || definition == null)
        {
            error = "NPC or definition was null.";
            return false;
        }
        if (!string.Equals(npc.InternalID, definition.Id, StringComparison.OrdinalIgnoreCase))
        {
            error = $"NPC identity '{npc.InternalID}' does not match definition id '{definition.Id}'.";
            return false;
        }

        NpcDirectorSpawnDefinition spawn = definition.Spawn;
        bool positionChanged = spawn != null && (npc.CurrentRegionID != spawn.RegionId
            || npc.X != spawn.X
            || npc.Y != spawn.Y
            || npc.Z != spawn.Z
            || npc.Heading != spawn.Heading);

        if (positionChanged && npc.ObjectState == GameObject.eObjectState.Active)
        {
            try
            {
                EnsurePersistentSpawnIsAvailable(definition);
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }

            if (!npc.MoveTo(spawn.RegionId, spawn.X, spawn.Y, spawn.Z, spawn.Heading))
            {
                error = $"Could not move the active NPC to ({spawn.RegionId}, {spawn.X}, {spawn.Y}, {spawn.Z}, {spawn.Heading}).";
                return false;
            }
        }
        else if (positionChanged && npc.ObjectState != GameObject.eObjectState.Active)
        {
            npc.CurrentRegionID = spawn.RegionId;
            npc.X = spawn.X;
            npc.Y = spawn.Y;
            npc.Z = spawn.Z;
            npc.Heading = spawn.Heading;
        }

        npc.Name = definition.Name;
        npc.GuildName = definition.GuildName;
        npc.Model = definition.Model;
        // GameNPC.Level recalculates stats through the live server/database. The
        // guard also keeps isolated loader tests from requiring a running server.
        if (npc.Level != definition.Level && GameServer.Instance != null)
            npc.Level = definition.Level;
        npc.Size = definition.Size;
        npc.Realm = (eRealm)definition.Realm;
        if (definition.FactionSpecified)
            npc.Faction = FactionMgr.GetFactionByID(definition.FactionId);
        if (definition.BodyTypeSpecified)
            npc.BodyType = definition.BodyType;
        if (definition.MeleeDamageTypeSpecified)
            npc.MeleeDamageType = definition.MeleeDamageType;
        npc.MaxSpeedBase = definition.Speed;
        npc.RespawnInterval = definition.RespawnInterval;
        ApplyQuestNpcFlags(npc, definition);
        ApplyCloakAppearance(npc, definition);
        ApplyEquipment(npc, definition);
        return true;
    }

    private static void ApplyCloakAppearance(GameNPC npc, NpcDirectorDefinition definition)
    {
        npc.IsCloakHoodUp = definition.CloakHoodUp;
    }

    private static void ValidateNpcClassType(NpcDirectorDefinition definition, string path)
    {
        if (!TryResolveNpcType(definition.ClassType, out _, out string error))
            throw new InvalidOperationException($"{path}: {error}");
    }

    private static bool TryResolveNpcType(string classType, out Type npcType, out string error)
    {
        npcType = null;
        error = null;
        if (string.IsNullOrWhiteSpace(classType))
        {
            error = "NPC classType cannot be empty.";
            return false;
        }

        npcType = ScriptMgr.GetType(classType.Trim());
        if (npcType == null)
        {
            error = $"NPC classType '{classType}' was not found in the server or script assemblies.";
            return false;
        }
        if (!typeof(GameNPC).IsAssignableFrom(npcType) || npcType.IsAbstract)
        {
            error = $"NPC classType '{classType}' must be a non-abstract GameNPC class.";
            return false;
        }
        if (npcType.GetConstructor(Type.EmptyTypes) == null)
        {
            error = $"NPC classType '{classType}' must have a public parameterless constructor.";
            return false;
        }

        return true;
    }

    private static bool TryCreateNpcInstance(NpcDirectorDefinition definition, out GameNPC npc, out string error)
    {
        npc = null;
        if (!TryResolveNpcType(definition.ClassType, out Type npcType, out error))
            return false;

        try
        {
            npc = GetSpawnType(npcType) == typeof(DirectorSpawnNpc)
                ? new DirectorSpawnNpc { HealthMultiplier = definition.HealthMultiplier }
                : (GameNPC)Activator.CreateInstance(npcType);
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            error = $"Could not create NPC classType '{definition.ClassType}': {exception.Message}";
            return false;
        }
    }

    private static Type GetSpawnType(Type configuredType) =>
        configuredType == typeof(GameNPC) ? typeof(DirectorSpawnNpc) : configuredType;

    private static bool IsExpectedNpcType(GameNPC npc, NpcDirectorDefinition definition) =>
        npc != null &&
        TryResolveNpcType(definition.ClassType, out Type npcType, out _) &&
        (npc.GetType() == npcType || (npcType == typeof(GameNPC) && npc.GetType() == typeof(DirectorSpawnNpc)));

    private static void ApplyQuestNpcFlags(GameNPC npc, NpcDirectorDefinition definition)
    {
        npc.Flags = (GameNPC.eFlags)GetConfiguredFlags(definition);

        // Realm 0 definitions are encounter actors. Keep them player-attackable even
        // though PEACE normally blocks all attacks through the server rules.
        if (definition.Realm == 0)
            npc.TempProperties.SetProperty(PlayerAttackableProperty, true);
        else
            npc.TempProperties.RemoveProperty(PlayerAttackableProperty);

        npc.TempProperties.SetProperty(
            ProtectFromNpcAttacksProperty,
            definition.ProtectFromNpcAttacks ? true : null);
    }

    private static void ApplyEquipment(GameNPC npc, NpcDirectorDefinition definition)
    {
        if (npc == null || definition == null || !definition.EquipmentSpecified)
            return;

        if (!string.IsNullOrWhiteSpace(definition.EquipmentTemplateID))
        {
            npc.EquipmentTemplateID = string.Empty;
            npc.LoadEquipmentTemplateFromDatabase(definition.EquipmentTemplateID);
        }
        else if (definition.Equipment.Count == 0)
        {
            npc.EquipmentTemplateID = string.Empty;
            npc.Inventory = null;
        }

        if (definition.Equipment == null || definition.Equipment.Count == 0)
            return;

        GameNpcInventoryTemplate template = new();
        for (int i = 0; i < definition.Equipment.Count; i++)
        {
            NpcDirectorEquipmentDefinition item = definition.Equipment[i];
            template.AddNPCEquipment(item.Slot, item.Model, item.Color, item.Effect, item.Extension);
        }
        npc.Inventory = template.CloseTemplate();
        npc.EquipmentTemplateID = string.Empty;
        npc.InitializeActiveWeaponFromInventory();
        npc.UpdateNPCEquipmentAppearance();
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

// All director actors in a trial, including summoned adds, obey trial rewards.
internal sealed class DirectorSpawnNpc : GameNPC
{
    public int HealthMultiplier { get; init; } = 1;
    public override double MaxHealthScalingFactor => base.MaxHealthScalingFactor * HealthMultiplier;
    public override bool CanDropLoot => CurrentRegion is not TimeTrialInstance && base.CanDropLoot;
    public override RewardEligibility RewardStatus => CurrentRegion is TimeTrialInstance
        ? RewardEligibility.DeniedInvalid : base.RewardStatus;
}
