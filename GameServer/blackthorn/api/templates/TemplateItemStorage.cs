using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.Scripts;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    /// <summary>
    /// How template items are stored. A database item is its id_nb. A crafted item, a builder reforge and a
    /// unique item (one the item cache doesn't hold, such as a keep-forged item) are stored as objects.
    /// </summary>
    public static class TemplateItemStorage
    {
        private const string CraftedPrefix = "crafted_";
        public const string SnapshotKey = "snapshot";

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

            for (int i = 1; i <= 10; i++)
            {
                fields.Add(new($"bonus{i}", FieldKind.Int, 0));
                fields.Add(new($"bonus{i}Type", FieldKind.Int, 0));
            }

            return fields.ToArray();
        }

        /// <summary>
        /// Converts an item sent by the template builder into its stored form. Returns false only for a
        /// builder reforge the keep forge rules reject. A null <paramref name="stored"/> means nothing to store.
        /// </summary>
        public static bool TryCreateStoredItem(JObject source, out object stored, out string error)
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

            if (TemplateReforgedItem.IsReforged(source))
            {
                bool valid = TemplateReforgedItem.TryCreateStoredData(source: source, stored: out JObject reforged, error: out error);
                stored = reforged;
                return valid;
            }

            stored = StartDbCache.GetItemTemplate(id_nb) != null ? id_nb : CreateUniqueSnapshot(id_nb) ?? (object)id_nb;
            return true;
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
                    string id_nb = data["id_nb"]?.ToString() ?? $"crafted_{DateTime.Now.Ticks}";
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
                    TemplateReforgedItem reforged = TemplateReforgedItem.Load(data);
                    if (reforged != null)
                        reforged.slot = slot;
                    return reforged;
                }
                case JObject data when data[SnapshotKey] is JObject snapshot:
                    return LoadUniqueSnapshot(snapshot: snapshot, slot: slot);
                default:
                    return null;
            }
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

        /// <summary>
        /// Unique items aren't in the item cache, so the item is read from the database once, when the
        /// template is saved, and stored whole. The client's copy of its stats is never trusted.
        /// </summary>
        private static JObject CreateUniqueSnapshot(string id_nb)
        {
            DbItemUnique unique = GameServer.Database.FindObjectByKey<DbItemUnique>(id_nb);
            if (unique == null)
                return null;

            return new JObject
            {
                ["id_nb"] = id_nb,
                [SnapshotKey] = CreateSnapshot(unique),
            };
        }

        public static JObject CreateSnapshot(DbItemUnique unique)
        {
            return JObject.FromObject(new AppInventoryItem(unique) { reforged = KeepReforgeService.IsKeepReforged(unique) });
        }

        private static AppInventoryItem LoadUniqueSnapshot(JObject snapshot, int slot)
        {
            AppInventoryItem item = snapshot.ToObject<AppInventoryItem>();
            item.slot = slot;
            return item;
        }
    }
}
