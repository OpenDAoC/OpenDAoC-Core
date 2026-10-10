using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.Scripts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    /// <summary>The bonus1..bonus10 fields a stored template item carries, read and written in one place.</summary>
    public static class TemplateBonusFields
    {
        public const int Slots = 10;

        private static readonly string[] TypeKeys = CreateKeys(format: "bonus{0}Type");
        private static readonly string[] ValueKeys = CreateKeys(format: "bonus{0}");

        private static string[] CreateKeys(string format)
        {
            string[] keys = new string[Slots];
            for (int i = 0; i < Slots; i++)
                keys[i] = string.Format(format, i + 1);
            return keys;
        }

        public static string TypeKey(int slot) => TypeKeys[slot];
        public static string ValueKey(int slot) => ValueKeys[slot];
        public static int ReadType(JObject source, int slot) => source[TypeKeys[slot]]?.Value<int>() ?? 0;
        public static int ReadValue(JObject source, int slot) => source[ValueKeys[slot]]?.Value<int>() ?? 0;

        public static void Write(JObject target, IReadOnlyList<KeepReforgeStatLine> lines)
        {
            for (int i = 0; i < Slots; i++)
            {
                bool hasLine = i < lines.Count;
                target[TypeKeys[i]] = hasLine ? lines[i].property : 0;
                target[ValueKeys[i]] = hasLine ? lines[i].value : 0;
            }
        }

        public static bool Same(JObject left, JObject right)
        {
            for (int i = 0; i < Slots; i++)
            {
                if (ReadType(source: left, slot: i) != ReadType(source: right, slot: i)
                    || ReadValue(source: left, slot: i) != ReadValue(source: right, slot: i))
                    return false;
            }

            return true;
        }
    }

    /// <summary>
    /// How template items are stored. A database item is its id_nb. A crafted item and a builder reforge are
    /// objects. A unique item, which the item cache doesn't hold, is stored whole with the stats a reforge of
    /// it is measured against, so it stays in the template after the item itself is sold or salvaged.
    /// </summary>
    public static class TemplateItemStorage
    {
        public const string SnapshotKey = "snapshot";
        public const string BaseKey = "base";
        private const string CraftedPrefix = "crafted_";

        private enum FieldKind { Int, Bool, String }

        private readonly record struct CraftedField(string Name, FieldKind Kind, object Default);

        /// <summary>A unique item as a template stores it: the item, and the stats a reforge of it is measured against.</summary>
        private sealed record UniqueRecord(JObject Snapshot, TemplateReforgeBase Base);

        private static readonly CraftedField[] CraftedFields = CreateCraftedFields();

        private static CraftedField[] CreateCraftedFields()
        {
            List<CraftedField> fields = new()
            {
                new("name", FieldKind.String, ""),
                new("model", FieldKind.Int, 0),
                new("level", FieldKind.Int, 51),
                new("quality", FieldKind.Int, 100),
                new("object_type", FieldKind.Int, 0),
                new("item_type", FieldKind.Int, 0),
                new("dps_af", FieldKind.Int, 0),
                new("spd_abs", FieldKind.Int, 0),
                new("hand", FieldKind.Int, 0),
                new("conditionPercent", FieldKind.Int, 100),
                new("isTradable", FieldKind.Bool, true),
                new("craftedBy", FieldKind.String, ""),
                new("procType", FieldKind.String, ""),
                new("procValue", FieldKind.Int, 0),
                new("chargeType", FieldKind.String, ""),
                new("chargeValue", FieldKind.Int, 0),
                new("reforged", FieldKind.Bool, false),
            };

            for (int i = 0; i < TemplateBonusFields.Slots; i++)
            {
                fields.Add(new(TemplateBonusFields.ValueKey(slot: i), FieldKind.Int, 0));
                fields.Add(new(TemplateBonusFields.TypeKey(slot: i), FieldKind.Int, 0));
            }

            return fields.ToArray();
        }

        /// <summary>A template's stored items by slot, or an empty set for no or unreadable data.</summary>
        public static Dictionary<int, JToken> ReadStoredItems(string templateData)
        {
            if (string.IsNullOrEmpty(templateData))
                return new Dictionary<int, JToken>();

            try
            {
                return JsonConvert.DeserializeObject<Dictionary<int, JToken>>(templateData) ?? new Dictionary<int, JToken>();
            }
            catch (JsonException)
            {
                return new Dictionary<int, JToken>();
            }
        }

        /// <summary>
        /// Converts an item sent by the template builder into its stored form. <paramref name="previous"/> is
        /// what the template (or the template it was copied from) already stored in that slot: an unchanged item
        /// is kept as it was, and a unique item is measured against the record stored with it rather than looked
        /// up again. Returns false, with an error, only for a builder reforge the keep forge rules reject. A null
        /// <paramref name="stored"/> with <paramref name="missing"/> set means the item no longer exists and was
        /// left out.
        /// </summary>
        public static bool TryCreateStoredItem(JObject source, JToken previous, GamePlayer player, out object stored, out bool missing, out string error)
        {
            stored = null;
            missing = false;
            error = null;
            string id_nb = source["id_nb"]?.ToString();
            if (string.IsNullOrEmpty(id_nb))
                return true;

            if (id_nb.StartsWith(CraftedPrefix, StringComparison.Ordinal))
            {
                Dictionary<string, object> crafted = ReadCraftedFields(source: source);
                crafted["isCrafted"] = true;
                crafted["id_nb"] = id_nb;
                stored = crafted;
                return true;
            }

            bool reforged = TemplateReforgedItem.IsReforged(data: source);
            if (IsUnchanged(source: source, id_nb: id_nb, reforged: reforged, previous: previous))
            {
                stored = previous;
                return true;
            }

            UniqueRecord unique = ReadUniqueRecord(stored: previous, id_nb: id_nb);
            DbItemTemplate template = unique == null ? StartDbCache.GetItemTemplate(idNb: id_nb) : null;
            if (template != null)
            {
                if (!reforged)
                {
                    stored = id_nb;
                    return true;
                }

                return TryStoreReforge(
                    source: source,
                    id_nb: template.Id_nb,
                    reforgeBase: TemplateReforgedItem.GetTemplateBase(template: template),
                    objectType: template.Object_Type,
                    level: template.Level,
                    unique: null,
                    stored: out stored,
                    error: out error);
            }

            unique ??= FindLiveUnique(id_nb: id_nb, player: player);
            if (unique == null)
            {
                missing = true;
                return true;
            }

            if (!reforged)
            {
                stored = CreateUniqueData(id_nb: id_nb, unique: unique);
                return true;
            }

            return TryStoreReforge(
                source: source,
                id_nb: id_nb,
                reforgeBase: unique.Base,
                objectType: unique.Snapshot["object_type"]?.Value<int>() ?? 0,
                level: unique.Snapshot["level"]?.Value<int>() ?? 0,
                unique: unique,
                stored: out stored,
                error: out error);
        }

        public static object Load(JToken stored, int slot)
        {
            switch (stored)
            {
                case { Type: JTokenType.String }:
                {
                    DbItemTemplate template = StartDbCache.GetItemTemplate(idNb: stored.ToString());
                    return template == null ? null : new AppInventoryItem(template: template) { slot = slot };
                }
                case JObject data when data["isCrafted"]?.Value<bool>() == true:
                {
                    Dictionary<string, object> crafted = ReadCraftedFields(source: data);
                    string id_nb = data["id_nb"]?.ToString() ?? $"{CraftedPrefix}{DateTime.Now.Ticks}";
                    if (data["name"] == null)
                        crafted["name"] = "Crafted Item";
                    crafted["id_nb"] = id_nb;
                    crafted["objectId"] = id_nb;
                    crafted["slot"] = slot;
                    crafted["isCrafted"] = true;
                    return crafted;
                }
                case JObject data when TemplateReforgedItem.IsReforged(data: data):
                {
                    AppInventoryItem reforged = TemplateReforgedItem.Load(stored: data);
                    if (reforged != null)
                        reforged.slot = slot;
                    return reforged;
                }
                case JObject data when data[SnapshotKey] is JObject snapshot:
                {
                    AppInventoryItem item = snapshot.ToObject<AppInventoryItem>();
                    item.slot = slot;
                    return item;
                }
                default:
                    return null;
            }
        }

        private static bool TryStoreReforge(JObject source, string id_nb, TemplateReforgeBase reforgeBase, int objectType, int level, UniqueRecord unique, out object stored, out string error)
        {
            stored = null;
            if (!TemplateReforgedItem.TryValidate(source: source, reforgeBase: reforgeBase, objectType: objectType, level: level, lines: out List<KeepReforgeStatLine> lines, error: out error))
                return false;

            JObject data = unique == null ? new JObject { ["id_nb"] = id_nb } : CreateUniqueData(id_nb: id_nb, unique: unique);
            data["reforged"] = true;
            TemplateBonusFields.Write(target: data, lines: lines);
            stored = data;
            return true;
        }

        private static JObject CreateUniqueData(string id_nb, UniqueRecord unique)
        {
            return new JObject
            {
                ["id_nb"] = id_nb,
                [SnapshotKey] = unique.Snapshot,
                [BaseKey] = JObject.FromObject(unique.Base),
            };
        }

        /// <summary>The unique item already stored in this slot, so it is never looked up again.</summary>
        private static UniqueRecord ReadUniqueRecord(JToken stored, string id_nb)
        {
            if (stored is not JObject data
                || data["id_nb"]?.ToString() != id_nb
                || data[SnapshotKey] is not JObject snapshot
                || data[BaseKey] is not JObject storedBase)
                return null;

            return new UniqueRecord(Snapshot: snapshot, Base: storedBase.ToObject<TemplateReforgeBase>());
        }

        /// <summary>
        /// A unique item still in the game, read from its inventory row: the snapshot, the base and the keep
        /// forge marks (which live on that row, not on the unique template) all come from the same row. The
        /// requesting player's own inventory is checked first, as an item just looted may not be saved yet.
        /// </summary>
        private static UniqueRecord FindLiveUnique(string id_nb, GamePlayer player)
        {
            DbInventoryItem holder = null;
            if (player != null)
            {
                foreach (DbInventoryItem item in player.Inventory.AllItems)
                {
                    if (string.Equals(item.UTemplate_Id, id_nb, StringComparison.OrdinalIgnoreCase))
                    {
                        holder = item;
                        break;
                    }
                }
            }

            holder ??= GameServer.Database.SelectObject<DbInventoryItem>(DB.Column("UTemplate_Id").IsEqualTo(id_nb));
            if (holder?.Template is not DbItemUnique)
                return null;

            return new UniqueRecord(
                Snapshot: JObject.FromObject(new AppInventoryItem(item: holder)),
                Base: TemplateReforgedItem.CreateBase(item: holder));
        }

        private static bool IsUnchanged(JObject source, string id_nb, bool reforged, JToken previous)
        {
            return previous switch
            {
                { Type: JTokenType.String } => !reforged && previous.ToString() == id_nb,
                JObject data when data["id_nb"]?.ToString() == id_nb && TemplateReforgedItem.IsReforged(data: data) == reforged =>
                    !reforged || TemplateBonusFields.Same(left: source, right: data),
                _ => false,
            };
        }

        private static Dictionary<string, object> ReadCraftedFields(JObject source)
        {
            Dictionary<string, object> values = new(CraftedFields.Length + 4);
            foreach (CraftedField field in CraftedFields)
            {
                JToken token = source[field.Name];
                values[field.Name] = token == null || token.Type == JTokenType.Null
                    ? field.Default
                    : field.Kind switch
                    {
                        FieldKind.Int => token.Value<int>(),
                        FieldKind.Bool => token.Value<bool>(),
                        _ => token.ToString(),
                    };
            }

            return values;
        }
    }
}
