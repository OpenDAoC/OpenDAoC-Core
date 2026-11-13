using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Linq;
using DOL.GS;
using DOL.Logging;

namespace Blackthorn.GS.NpcDirector;

/// <summary>One static world object authored in a <c>*.object.xml</c> file.</summary>
public sealed record DirectorObjectDefinition(
    string Id,
    string Name,
    ushort Model,
    ushort RegionId,
    int X,
    int Y,
    int Z,
    ushort Heading,
    byte Realm,
    int Emblem,
    string Examine,
    string SourcePath);

/// <summary>
/// Script-owned static objects (GameStaticItem) for Director content. Each object's InternalID is
/// its definition id, so Quest Director <c>&lt;interact-object target="id" /&gt;</c> can target it.
/// Files: <c>&lt;objects visibility="live"&gt;&lt;object id name model regionId x y z heading [realm] [emblem]&gt;
/// [&lt;examine&gt;text&lt;/examine&gt;]&lt;/object&gt;&lt;/objects&gt;</c>. Nothing is written to the database.
/// </summary>
public static class DirectorObjectRegistry
{
    private static readonly Logger Log = LoggerManager.Create(typeof(DirectorObjectRegistry));
    private static readonly object Sync = new();
    private static readonly Dictionary<string, DirectorStaticObject> Spawned = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyDictionary<string, DirectorObjectDefinition> _byId =
        new Dictionary<string, DirectorObjectDefinition>(StringComparer.OrdinalIgnoreCase);
    private static string _directory = Path.Combine(AppContext.BaseDirectory, "object-director");

    public static int Count => _byId.Count;
    public static IEnumerable<DirectorObjectDefinition> Definitions => _byId.Values;

    public static bool TryGetById(string id, out DirectorObjectDefinition definition) =>
        _byId.TryGetValue(id ?? string.Empty, out definition);

    /// <summary>The live world object for a definition id, if it is spawned.</summary>
    public static bool TryGetSpawned(string id, out DirectorStaticObject item)
    {
        lock (Sync)
            return Spawned.TryGetValue(id ?? string.Empty, out item);
    }

    public static bool Initialize(string directory, out string message)
    {
        _directory = directory;
        return ReloadAndRespawn(out message);
    }

    /// <summary>Loads every object file, then replaces the live objects. Bad files are skipped and reported.</summary>
    public static bool ReloadAndRespawn(out string message)
    {
        Dictionary<string, DirectorObjectDefinition> loaded = new(StringComparer.OrdinalIgnoreCase);
        List<string> errors = new();
        if (Directory.Exists(_directory))
        {
            foreach (string path in Directory.EnumerateFiles(_directory, "*.object.xml", SearchOption.AllDirectories))
            {
                try
                {
                    foreach (DirectorObjectDefinition definition in ParseFile(XDocument.Load(path), path))
                    {
                        if (!loaded.TryAdd(definition.Id, definition))
                            throw new InvalidOperationException($"More than one director object has id '{definition.Id}'.");
                    }
                }
                catch (Exception exception)
                {
                    errors.Add($"Skipped '{path}': {exception.Message}");
                }
            }
        }

        int spawned = 0, failed = 0;
        lock (Sync)
        {
            _byId = loaded;
            foreach (DirectorStaticObject old in Spawned.Values)
                old.Delete();
            Spawned.Clear();
            foreach (DirectorObjectDefinition definition in loaded.Values)
            {
                if (WorldMgr.GetRegion(definition.RegionId) == null)
                {
                    errors.Add($"Director object '{definition.Id}' is in unknown region {definition.RegionId}.");
                    failed++;
                    continue;
                }
                DirectorStaticObject item = new(definition);
                if (item.AddToWorld())
                {
                    Spawned[definition.Id] = item;
                    spawned++;
                }
                else
                {
                    errors.Add($"Director object '{definition.Id}' could not be added to the world.");
                    failed++;
                }
            }
        }

        message = $"Spawned {spawned} director object(s).";
        if (failed > 0 || errors.Count > 0)
            message = $"{message} {string.Join(" | ", errors)}";
        foreach (string error in errors)
            Log.Error(error);
        Log.Info(message);
        return errors.Count == 0;
    }

    public static IEnumerable<DirectorObjectDefinition> ParseFile(XDocument document, string path)
    {
        XElement root = document.Root ?? throw new InvalidOperationException("Empty object file.");
        if (root.Name.LocalName != "objects")
            throw new InvalidOperationException("Root element must be <objects>.");
        string visibility = ((string)root.Attribute("visibility") ?? "live").Trim().ToLowerInvariant();
        if (visibility is not ("live" or "draft" or "archived"))
            throw new InvalidOperationException("Attribute 'visibility' must be draft, archived, or live.");
        List<DirectorObjectDefinition> result = new();
        if (visibility != "live")
            return result;

        foreach (XElement element in root.Elements())
        {
            if (element.Name.LocalName != "object")
                throw new InvalidOperationException($"Unexpected element <{element.Name.LocalName}>; only <object> is allowed.");
            string id = Required(element, "id");
            string examine = element.Element("examine")?.Value.Trim();
            result.Add(new DirectorObjectDefinition(
                id,
                Required(element, "name"),
                (ushort) Int(element, "model", 1, ushort.MaxValue, null),
                (ushort) Int(element, "regionId", 0, ushort.MaxValue, null),
                Int(element, "x", int.MinValue, int.MaxValue, null),
                Int(element, "y", int.MinValue, int.MaxValue, null),
                Int(element, "z", int.MinValue, int.MaxValue, null),
                (ushort) Int(element, "heading", 0, 4095, 0),
                (byte) Int(element, "realm", 0, 3, 0),
                Int(element, "emblem", 0, int.MaxValue, 0),
                string.IsNullOrWhiteSpace(examine) ? null : examine,
                path));
        }
        return result;
    }

    private static string Required(XElement element, string name)
    {
        string value = ((string)element.Attribute(name))?.Trim();
        if (string.IsNullOrEmpty(value))
            throw new InvalidOperationException($"<object> requires attribute '{name}'.");
        return value;
    }

    private static int Int(XElement element, string name, int min, int max, int? fallback)
    {
        string raw = (string)element.Attribute(name);
        if (raw == null)
        {
            if (fallback.HasValue) return fallback.Value;
            throw new InvalidOperationException($"<object id=\"{(string)element.Attribute("id")}\"> requires attribute '{name}'.");
        }
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            throw new InvalidOperationException($"<object id=\"{(string)element.Attribute("id")}\"> attribute '{name}' must be an integer from {min} to {max}.");
        return value;
    }
}

/// <summary>A GameStaticItem owned by <see cref="DirectorObjectRegistry"/>; never saved to the database.</summary>
public sealed class DirectorStaticObject : GameStaticItem
{
    public DirectorObjectDefinition Definition { get; }

    public DirectorStaticObject(DirectorObjectDefinition definition)
    {
        Definition = definition;
        InternalID = definition.Id;
        LoadedFromScript = true;
        Name = definition.Name;
        Model = definition.Model;
        Emblem = definition.Emblem;
        Realm = (eRealm) definition.Realm;
        CurrentRegionID = definition.RegionId;
        X = definition.X;
        Y = definition.Y;
        Z = definition.Z;
        Heading = definition.Heading;
    }

    public override void SaveIntoDatabase() { }

    protected override void OnInteractNotHandledByQuest(GamePlayer player)
    {
        if (Definition.Examine != null)
            player.Out.SendMessage(Definition.Examine, DOL.GS.PacketHandler.eChatType.CT_System, DOL.GS.PacketHandler.eChatLoc.CL_SystemWindow);
    }
}
