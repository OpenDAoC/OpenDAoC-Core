using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GS.SpellDirector;

public sealed class SpellDirectorLoadException : Exception
{
    public SpellDirectorLoadException(string path, XObject node, string message) : base(Format(path, node, message)) { }

    private static string Format(string path, XObject node, string message) =>
        node is IXmlLineInfo info && info.HasLineInfo()
            ? $"{path}({info.LineNumber},{info.LinePosition}): {message}"
            : $"{path}: {message}";
}

public static class SpellDirectorXmlLoader
{
    private static readonly HashSet<string> ChildElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "description", "message1", "message2", "message3", "message4", "params"
    };

    public static IReadOnlyList<SpellDirectorDefinition> LoadFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        XDocument document = XDocument.Load(stream, LoadOptions.SetLineInfo);
        XElement root = document.Root ?? throw new SpellDirectorLoadException(path, document, "Missing <spell> root element.");
        if (root.Name.LocalName == "spell") return new[] { ParseSpell(root, path) };
        if (root.Name.LocalName == "spells") return ParseContainer(root, path);
        throw Error(path, root, "Root element must be <spell> or <spells>.");
    }

    public static SpellDirectorDefinition Parse(string xml, string path = "<memory>")
    {
        XDocument document = XDocument.Parse(xml, LoadOptions.SetLineInfo);
        XElement root = document.Root ?? throw new SpellDirectorLoadException(path, document, "Missing <spell> root element.");
        if (root.Name.LocalName != "spell") throw Error(path, root, "Root element must be <spell>.");
        return ParseSpell(root, path);
    }

    public static IReadOnlyList<SpellDirectorDefinition> ParseContainer(XElement container, string path)
    {
        List<SpellDirectorDefinition> result = new();
        HashSet<int> ids = new();
        foreach (XElement element in container.Elements())
        {
            if (element.Name.LocalName != "spell") throw Error(path, element, "Only <spell> is valid inside <spells>.");
            SpellDirectorDefinition definition = ParseSpell(element, path);
            if (!ids.Add(definition.Id)) throw Error(path, element, $"Duplicate spell id '{definition.Id}'.");
            result.Add(definition);
        }
        return result;
    }

    private static SpellDirectorDefinition ParseSpell(XElement element, string path)
    {
        foreach (XElement child in element.Elements())
            if (!ChildElements.Contains(child.Name.LocalName))
                throw Error(path, child, $"Unknown Spell Director element <{child.Name.LocalName}>.");

        string name = Required(element, "name", path);
        string key = Optional(element, "key", name).Trim();
        if (string.IsNullOrWhiteSpace(key)) throw Error(path, element, "Spell key cannot be empty.");
        int id = element.Attribute("id") == null ? CreateStableId(key) : RequiredInt(element, "id", path, 1, int.MaxValue);
        int requiredLevel = Int(element, "level", 1, path, 1, byte.MaxValue);
        DbSpell db = new()
        {
            SpellID = id,
            Name = name,
            Type = Required(element, "type", path),
            Target = Required(element, "target", path),
            Icon = Int(element, "icon", 0, path, 0, ushort.MaxValue),
            TooltipId = (ushort)Int(element, "tooltipId", 0, path, 0, ushort.MaxValue),
            ClientEffect = Int(element, "clientEffect", 0, path, 0, ushort.MaxValue),
            Description = TextOrAttribute(element, "description"),
            Range = Int(element, "range", 0, path, 0, int.MaxValue),
            Radius = Int(element, "radius", 0, path, 0, int.MaxValue),
            Value = Double(element, "value", 0, path),
            Damage = Double(element, "damage", 0, path),
            DamageType = Int(element, "damageType", 0, path, 0, int.MaxValue),
            Concentration = Int(element, "concentration", 0, path, 0, byte.MaxValue),
            Duration = Int(element, "duration", 0, path, 0, int.MaxValue),
            Frequency = Int(element, "frequency", 0, path, 0, int.MaxValue),
            Pulse = Int(element, "pulse", 0, path, 0, int.MaxValue),
            PulsePower = Int(element, "pulsePower", 0, path, int.MinValue, int.MaxValue),
            Power = Int(element, "power", 0, path, int.MinValue, int.MaxValue),
            CastTime = Double(element, "castTime", 0, path),
            RecastDelay = Int(element, "recastDelay", 0, path, 0, int.MaxValue),
            ResurrectHealth = Int(element, "resurrectHealth", 1, path, 0, int.MaxValue),
            ResurrectMana = Int(element, "resurrectMana", 0, path, 0, int.MaxValue),
            LifeDrainReturn = Int(element, "lifeDrainReturn", 0, path, int.MinValue, int.MaxValue),
            AmnesiaChance = Int(element, "amnesiaChance", 0, path, 0, 100),
            Message1 = TextOrAttribute(element, "message1"),
            Message2 = TextOrAttribute(element, "message2"),
            Message3 = TextOrAttribute(element, "message3"),
            Message4 = TextOrAttribute(element, "message4"),
            InstrumentRequirement = Int(element, "instrumentRequirement", 0, path, 0, int.MaxValue),
            SpellGroup = Int(element, "group", 0, path, 0, int.MaxValue),
            EffectGroup = Int(element, "effectGroup", 0, path, 0, int.MaxValue),
            SubSpellID = Int(element, "subSpellId", 0, path, 0, int.MaxValue),
            MoveCast = Bool(element, "moveCast", false, path),
            Uninterruptible = Bool(element, "uninterruptible", false, path),
            IsFocus = Bool(element, "isFocus", false, path),
            SharedTimerGroup = Int(element, "sharedTimerGroup", 0, path, 0, int.MaxValue),
            IsPrimary = Bool(element, "isPrimary", false, path),
            IsSecondary = Bool(element, "isSecondary", false, path),
            AllowBolt = Bool(element, "allowBolt", false, path),
            PackageID = Optional(element, "packageId", string.Empty)
        };

        List<DbSpellXCustomValues> parameters = new();
        XElement paramsElement = element.Element("params");
        if (paramsElement != null)
        {
            foreach (XElement parameter in paramsElement.Elements())
            {
                if (parameter.Name.LocalName != "param") throw Error(path, parameter, "Only <param> is valid inside <params>.");
                parameters.Add(new DbSpellXCustomValues(id, Required(parameter, "name", path), Required(parameter, "value", path)));
            }
        }
        db.CustomValues = parameters.ToArray();

        Spell spell;
        try { spell = new Spell(db, requiredLevel); }
        catch (Exception exception) { throw Error(path, element, $"Spell could not be constructed: {exception.Message}"); }
        spell.InChamber = Bool(element, "inChamber", false, path);
        spell.CostPower = Bool(element, "costPower", true, path);
        spell.OverrideRange = Int(element, "overrideRange", 0, path, 0, int.MaxValue);
        spell.IsShearable = Bool(element, "isShearable", false, path);
        spell.IsDynamic = Bool(element, "isDynamic", true, path);

        DirectorVisibility visibility = Optional(element, "visibility", "live").Trim().ToLowerInvariant() switch
        {
            "draft" => DirectorVisibility.Draft,
            "archived" => DirectorVisibility.Archived,
            "live" => DirectorVisibility.Live,
            _ => throw Error(path, element, "Attribute 'visibility' must be draft, archived, or live.")
        };
        return new SpellDirectorDefinition(visibility, Int(element, "version", 1, path, 1, int.MaxValue), requiredLevel, key, spell, path);
    }

    // FNV-1a gives authored keys stable runtime IDs across machines and reloads. The high range
    // keeps generated IDs away from normal database spells; the registry still rejects collisions.
    private static int CreateStableId(string key)
    {
        uint hash = 2166136261;
        string normalized = key.Trim().ToUpperInvariant();
        for (int i = 0; i < normalized.Length; i++) { hash ^= normalized[i]; hash *= 16777619; }
        return 1_500_000_000 + (int)(hash % 500_000_000);
    }

    private static string TextOrAttribute(XElement element, string name) => element.Element(name)?.Value ?? Optional(element, name, string.Empty);
    private static string Required(XElement element, string name, string path) => !string.IsNullOrWhiteSpace((string)element.Attribute(name)) ? ((string)element.Attribute(name)).Trim() : throw Error(path, element, $"Missing required attribute '{name}'.");
    private static string Optional(XElement element, string name, string fallback) => (string)element.Attribute(name) ?? fallback;
    private static int RequiredInt(XElement element, string name, string path, int min, int max) => Int(element, name, null, path, min, max);
    private static int Int(XElement element, string name, int? fallback, string path, int min, int max)
    {
        string value = (string)element.Attribute(name);
        if (value == null && fallback.HasValue) return fallback.Value;
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) || result < min || result > max)
            throw Error(path, element, $"Attribute '{name}' must be a whole number from {min} through {max}.");
        return result;
    }
    private static double Double(XElement element, string name, double fallback, string path)
    {
        string value = (string)element.Attribute(name);
        if (value == null) return fallback;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) || double.IsNaN(result) || double.IsInfinity(result))
            throw Error(path, element, $"Attribute '{name}' must be a finite number.");
        return result;
    }
    private static bool Bool(XElement element, string name, bool fallback, string path)
    {
        string value = (string)element.Attribute(name);
        if (value == null) return fallback;
        if (!bool.TryParse(value, out bool result)) throw Error(path, element, $"Attribute '{name}' must be true or false.");
        return result;
    }
    private static SpellDirectorLoadException Error(string path, XObject node, string message) => new(path, node, message);
}
