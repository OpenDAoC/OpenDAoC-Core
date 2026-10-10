using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.Scripts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    /// <summary>
    /// How template items are stored. A database item is its id_nb. A crafted item, a builder reforge and a
    /// unique item (one the item cache doesn't hold, such as a keep-forged item) are stored as objects.
    /// </summary>
    public static class TemplateItemStorage
    {
        public const string SnapshotKey = "snapshot";
        private const string CraftedPrefix = "crafted_";
        private const int BonusSlots = 10;

        private enum FieldKind { Int, Bool, String }

        private readonly record struct CraftedField(string Name, FieldKind Kind, object Default);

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

            for (int i = 1; i <= BonusSlots; i++)
            {
                fields.Add(new($"bonus{i}", FieldKind.Int, 0));
                fields.Add(new($"bonus{i}Type", FieldKind.Int, 0));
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
        /// Converts an item sent by the template builder into its stored form. An item unchanged from
        /// <paramref name="previous"/>, what the template already stored in that slot, is kept as it was: a
        /// unique item stays in the template after it is sold or salvaged, and is read from the database only
        /// when it is first added. Returns false, with an error, for an item that can't be found or a builder
        /// reforge the keep forge rules reject.
        /// </summary>
        public static bool TryCreateStoredItem(JObject source, JToken previous, out object stored, out string error)
        {
            stored = null;
            error = null;
            string id_nb = source["id_nb"]?.ToString();
            if (string.IsNullOrEmpty(id_nb))
                return true;

            if (id_nb.StartsWith(CraftedPrefix, StringComparison.Ordinal))
            {
                Dictionary<string, object> crafted = ReadCraftedFields(source);
                crafted["isCrafted"] = true;
                crafted["id_nb"] = id_nb;
                stored = crafted;
                return true;
            }

            bool reforged = TemplateReforgedItem.IsReforged(source);
            if (IsUnchanged(source: source, id_nb: id_nb, reforged: reforged, previous: previous))
            {
                stored = previous;
                return true;
            }

            if (reforged)
            {
                bool valid = TemplateReforgedItem.TryCreateStoredData(source: source, stored: out JObject reforgedData, error: out error);
                stored = reforgedData;
                return valid;
            }

            if (!TryResolveItem(id_nb: id_nb, item: out DbItemTemplate item, keepReforged: out bool keepReforged))
            {
                error = $"{id_nb} could not be found";
                return false;
            }

            stored = item is DbItemUnique unique
                ? new JObject
                {
                    ["id_nb"] = id_nb,
                    [SnapshotKey] = CreateSnapshot(unique: unique, keepReforged: keepReforged),
                }
                : id_nb;
            return true;
        }

        /// <summary>
        /// Finds an item by id: the item cache for an ordinary item, otherwise the database for a unique item.
        /// A unique item is read through the inventory row holding it, as the keep forge's creator and
        /// breadcrumb marks live on that row rather than on the unique template.
        /// </summary>
        public static bool TryResolveItem(string id_nb, out DbItemTemplate item, out bool keepReforged)
        {
            keepReforged = false;
            item = null;
            if (string.IsNullOrEmpty(id_nb))
                return false;

            item = StartDbCache.GetItemTemplate(id_nb);
            if (item != null)
                return true;

            DbInventoryItem holder = GameServer.Database.SelectObject<DbInventoryItem>(DB.Column("UTemplate_Id").IsEqualTo(id_nb));
            if (holder?.Template is not DbItemUnique unique)
                return false;

            item = unique;
            keepReforged = KeepReforgeService.IsKeepReforged(holder);
            return true;
        }

        public static JObject CreateSnapshot(DbItemUnique unique, bool keepReforged)
        {
            return JObject.FromObject(new AppInventoryItem(unique) { reforged = keepReforged, unique = true });
        }

        public static object Load(JToken stored, int slot)
        {
            switch (stored)
            {
                case { Type: JTokenType.String }:
                {
                    DbItemTemplate template = StartDbCache.GetItemTemplate(stored.ToString());
                    return template == null ? null : new AppInventoryItem(template) { slot = slot };
                }
                case JObject data when data["isCrafted"]?.Value<bool>() == true:
                {
                    Dictionary<string, object> crafted = ReadCraftedFields(data);
                    string id_nb = data["id_nb"]?.ToString() ?? $"{CraftedPrefix}{DateTime.Now.Ticks}";
                    if (data["name"] == null)
                        crafted["name"] = "Crafted Item";
                    crafted["id_nb"] = id_nb;
                    crafted["objectId"] = id_nb;
                    crafted["slot"] = slot;
                    crafted["isCrafted"] = true;
                    return crafted;
                }
                case JObject data when TemplateReforgedItem.IsReforged(data):
                {
                    AppInventoryItem reforged = TemplateReforgedItem.Load(data);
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

        private static bool IsUnchanged(JObject source, string id_nb, bool reforged, JToken previous)
        {
            return previous switch
            {
                { Type: JTokenType.String } => !reforged && previous.ToString() == id_nb,
                JObject data when data["id_nb"]?.ToString() == id_nb && TemplateReforgedItem.IsReforged(data) == reforged =>
                    !reforged || SameBonuses(left: source, right: data),
                _ => false,
            };
        }

        private static bool SameBonuses(JObject left, JObject right)
        {
            for (int i = 1; i <= BonusSlots; i++)
            {
                if ((left[$"bonus{i}Type"]?.Value<int>() ?? 0) != (right[$"bonus{i}Type"]?.Value<int>() ?? 0)
                    || (left[$"bonus{i}"]?.Value<int>() ?? 0) != (right[$"bonus{i}"]?.Value<int>() ?? 0))
                    return false;
            }

            return true;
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
