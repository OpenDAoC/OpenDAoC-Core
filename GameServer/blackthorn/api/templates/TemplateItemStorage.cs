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
    /// An item sent by the template builder, part way to being stored. See <see cref="TemplateItemStorage.Prepare"/>.
    /// <see cref="Ready"/> is set when nothing more needs working out; otherwise the item is an ordinary
    /// <see cref="Template"/>, a <see cref="Unique"/> item already stored, or a unique item still to be found.
    /// </summary>
    internal sealed record PendingItem(
        JObject Source,
        string Id,
        bool Reforged,
        object Ready,
        TemplateItemStorage.UniqueRecord Unique,
        DbItemTemplate Template,
        JObject PreviousReforge)
    {
        /// <summary>The id of a unique item this item still has to be found by, or null.</summary>
        public string LookupId => !string.IsNullOrEmpty(Id) && Ready == null && Unique == null && Template == null ? Id : null;
    }

    /// <summary>
    /// How one item of a save was stored. <see cref="Data"/> is null when there was nothing to store or the item
    /// is <see cref="Missing"/>. <see cref="ReforgeRejection"/> says why a reforge was refused, in which case
    /// the item keeps its last stored reforge (<see cref="KeptPreviousReforge"/>) or is stored unreforged.
    /// </summary>
    public readonly record struct StoredItem(object Data, bool Missing, string ReforgeRejection, bool KeptPreviousReforge)
    {
        /// <summary>Whether what was stored differs from what the builder sent, so the builder must be told.</summary>
        public bool Corrected => Missing || ReforgeRejection != null;
    }

    /// <summary>
    /// Finds the unique items a save mentions for the first time. The player's inventory is read once, as an
    /// item just looted may not be saved yet, and every id it doesn't hold is looked up in one database query.
    /// </summary>
    internal sealed class UniqueItemLookup
    {
        private readonly Dictionary<string, TemplateItemStorage.UniqueRecord> _records = new(StringComparer.OrdinalIgnoreCase);

        /// <param name="ids">
        /// The unique item ids to find, built for this lookup alone: found ids are removed as they are matched.
        /// Ids match case-insensitively, as in the database, whatever comparer the set was built with.
        /// </param>
        public UniqueItemLookup(GamePlayer player, HashSet<string> ids)
        {
            if (ids.Count == 0)
                return;

            if (!ReferenceEquals(objA: ids.Comparer, objB: StringComparer.OrdinalIgnoreCase))
                ids = new HashSet<string>(collection: ids, comparer: StringComparer.OrdinalIgnoreCase);

            if (player != null)
            {
                foreach (DbInventoryItem item in player.Inventory.AllItems)
                {
                    if (!string.IsNullOrEmpty(item.UTemplate_Id) && ids.Remove(item: item.UTemplate_Id))
                        Add(holder: item);
                }
            }

            if (ids.Count == 0)
                return;

            foreach (DbInventoryItem holder in GameServer.Database.SelectObjects<DbInventoryItem>(DB.Column("UTemplate_Id").IsIn(values: ids)))
            {
                if (!_records.ContainsKey(key: holder.UTemplate_Id))
                    Add(holder: holder);
            }
        }

        internal TemplateItemStorage.UniqueRecord Find(string id_nb)
        {
            return _records.TryGetValue(key: id_nb, value: out TemplateItemStorage.UniqueRecord record) ? record : null;
        }

        private void Add(DbInventoryItem holder)
        {
            if (holder.Template is DbItemUnique)
                _records[holder.UTemplate_Id] = TemplateItemStorage.CreateUniqueRecord(holder: holder);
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
        internal sealed record UniqueRecord(JObject Snapshot, TemplateReforgeBase Base);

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
        /// The items a template (or the template it was copied from) already stored, grouped by id_nb, so an item
        /// moved to another slot still finds what was stored for it.
        /// </summary>
        public static Dictionary<string, List<JToken>> GroupStoredItemsById(IReadOnlyDictionary<int, JToken> storedItems)
        {
            Dictionary<string, List<JToken>> byId = new(StringComparer.OrdinalIgnoreCase);
            foreach (JToken stored in storedItems.Values)
            {
                string id_nb = stored switch
                {
                    { Type: JTokenType.String } => stored.ToString(),
                    JObject data => data["id_nb"]?.ToString(),
                    _ => null,
                };

                if (string.IsNullOrEmpty(id_nb))
                    continue;

                if (!byId.TryGetValue(key: id_nb, value: out List<JToken> entries))
                {
                    entries = new List<JToken>(capacity: 1);
                    byId[id_nb] = entries;
                }

                entries.Add(stored);
            }

            return byId;
        }

        /// <summary>
        /// The first step of storing an item sent by the template builder, needing no lookups.
        /// <paramref name="previous"/> holds what was already stored for the same id_nb, in any slot: an
        /// unchanged item is kept as it was, and a unique item is measured against the record stored with it
        /// rather than looked up again. A unique item seen for the first time is left for
        /// <see cref="UniqueItemLookup"/>, which finds every such item of a save at once.
        /// </summary>
        internal static PendingItem Prepare(JObject source, IEnumerable<JToken> previous, JToken previousInSlot)
        {
            string id_nb = source["id_nb"]?.ToString();
            if (string.IsNullOrEmpty(id_nb))
                return new PendingItem(Source: source, Id: id_nb, Reforged: false, Ready: null, Unique: null, Template: null, PreviousReforge: null);

            if (id_nb.StartsWith(CraftedPrefix, StringComparison.Ordinal))
            {
                Dictionary<string, object> crafted = ReadCraftedFields(source: source);
                crafted["isCrafted"] = true;
                crafted["id_nb"] = id_nb;
                return new PendingItem(Source: source, Id: id_nb, Reforged: false, Ready: crafted, Unique: null, Template: null, PreviousReforge: null);
            }

            bool reforged = TemplateReforgedItem.IsReforged(data: source);
            previous ??= Array.Empty<JToken>();
            JToken unchanged = FindUnchanged(source: source, id_nb: id_nb, reforged: reforged, previous: previous);
            if (unchanged != null)
                return new PendingItem(Source: source, Id: id_nb, Reforged: reforged, Ready: unchanged, Unique: null, Template: null, PreviousReforge: null);

            UniqueRecord unique = ReadUniqueRecord(previous: previous, id_nb: id_nb);
            return new PendingItem(
                Source: source,
                Id: id_nb,
                Reforged: reforged,
                Ready: null,
                Unique: unique,
                Template: unique == null ? StartDbCache.GetItemTemplate(idNb: id_nb) : null,
                PreviousReforge: reforged ? FindPreviousReforge(previous: previous, previousInSlot: previousInSlot, id_nb: id_nb) : null);
        }

        /// <summary>
        /// Finishes storing an item. A unique item that can no longer be found is left out and reported missing.
        /// A builder reforge the keep forge rules reject keeps the reforge last stored for it, or failing that is
        /// stored as the item it was made from, with the reason either way.
        /// </summary>
        internal static StoredItem Complete(PendingItem pending, UniqueItemLookup lookup)
        {
            if (string.IsNullOrEmpty(pending.Id))
                return default;

            if (pending.Ready != null)
                return new StoredItem(Data: pending.Ready, Missing: false, ReforgeRejection: null, KeptPreviousReforge: false);

            if (pending.Template != null)
            {
                return pending.Reforged
                    ? StoreReforge(pending: pending, id_nb: pending.Template.Id_nb, reforgeBase: TemplateReforgedItem.GetTemplateBase(template: pending.Template), unique: null)
                    : new StoredItem(Data: pending.Id, Missing: false, ReforgeRejection: null, KeptPreviousReforge: false);
            }

            UniqueRecord unique = pending.Unique ?? lookup?.Find(id_nb: pending.Id);
            if (unique == null)
                return new StoredItem(Data: null, Missing: true, ReforgeRejection: null, KeptPreviousReforge: false);

            return pending.Reforged
                ? StoreReforge(pending: pending, id_nb: pending.Id, reforgeBase: unique.Base, unique: unique)
                : new StoredItem(Data: CreateUniqueData(id_nb: pending.Id, unique: unique), Missing: false, ReforgeRejection: null, KeptPreviousReforge: false);
        }

        /// <summary>
        /// The item the builder should show for what was stored, or null when nothing can be shown for it, in which
        /// case the builder keeps what it has rather than emptying a slot the server saved.
        /// </summary>
        internal static object LoadStoredItem(object stored, int slot)
        {
            JToken token = stored switch
            {
                JToken data => data,
                string id_nb => new JValue(value: id_nb),
                _ => null,
            };
            return token == null ? null : Load(stored: token, slot: slot);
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

        private static StoredItem StoreReforge(PendingItem pending, string id_nb, TemplateReforgeBase reforgeBase, UniqueRecord unique)
        {
            if (!TemplateReforgedItem.TryValidate(source: pending.Source, reforgeBase: reforgeBase, lines: out List<KeepReforgeStatLine> lines, error: out string error))
            {
                if (pending.PreviousReforge != null)
                    return new StoredItem(Data: pending.PreviousReforge, Missing: false, ReforgeRejection: error, KeptPreviousReforge: true);

                object unreforged = unique == null ? id_nb : CreateUniqueData(id_nb: id_nb, unique: unique);
                return new StoredItem(Data: unreforged, Missing: false, ReforgeRejection: error, KeptPreviousReforge: false);
            }

            JObject data = unique == null ? new JObject { ["id_nb"] = id_nb } : CreateUniqueData(id_nb: id_nb, unique: unique);
            data["reforged"] = true;
            TemplateBonusFields.Write(target: data, lines: lines);
            return new StoredItem(Data: data, Missing: false, ReforgeRejection: null, KeptPreviousReforge: false);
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

        /// <summary>The unique item already stored for this id_nb, so it is never looked up again.</summary>
        private static UniqueRecord ReadUniqueRecord(IEnumerable<JToken> previous, string id_nb)
        {
            foreach (JToken stored in previous)
            {
                if (stored is JObject data
                    && string.Equals(a: data["id_nb"]?.ToString(), b: id_nb, comparisonType: StringComparison.OrdinalIgnoreCase)
                    && data[SnapshotKey] is JObject snapshot
                    && data[BaseKey] is JObject storedBase)
                    return new UniqueRecord(Snapshot: snapshot, Base: storedBase.ToObject<TemplateReforgeBase>());
            }

            return null;
        }

        /// <summary>
        /// A unique item still in the game, read from its inventory row: the snapshot, the base and the keep
        /// forge marks (which live on that row, not on the unique template) all come from the same row.
        /// </summary>
        internal static UniqueRecord CreateUniqueRecord(DbInventoryItem holder)
        {
            return new UniqueRecord(
                Snapshot: JObject.FromObject(new AppInventoryItem(item: holder)),
                Base: TemplateReforgedItem.CreateBase(item: holder));
        }

        /// <summary>
        /// The reforge last stored for this item, kept when a new reforge of it is refused. The reforge stored in
        /// the same slot comes first. One from another slot (the item was moved) is used only when it is the
        /// only reforge of the item, as two copies of an item can carry different reforges.
        /// </summary>
        private static JObject FindPreviousReforge(IEnumerable<JToken> previous, JToken previousInSlot, string id_nb)
        {
            if (IsReforgeOf(stored: previousInSlot, id_nb: id_nb))
                return (JObject)previousInSlot;

            JObject only = null;
            foreach (JToken stored in previous)
            {
                if (!IsReforgeOf(stored: stored, id_nb: id_nb))
                    continue;

                if (only != null)
                    return null;
                only = (JObject)stored;
            }

            return only;
        }

        private static bool IsReforgeOf(JToken stored, string id_nb)
        {
            return stored is JObject data
                && TemplateReforgedItem.IsReforged(data: data)
                && string.Equals(a: data["id_nb"]?.ToString(), b: id_nb, comparisonType: StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>What was already stored for exactly this item, or null when it is new or changed.</summary>
        private static JToken FindUnchanged(JObject source, string id_nb, bool reforged, IEnumerable<JToken> previous)
        {
            foreach (JToken stored in previous)
            {
                bool unchanged = stored switch
                {
                    { Type: JTokenType.String } => !reforged && string.Equals(a: stored.ToString(), b: id_nb, comparisonType: StringComparison.OrdinalIgnoreCase),
                    JObject data when string.Equals(a: data["id_nb"]?.ToString(), b: id_nb, comparisonType: StringComparison.OrdinalIgnoreCase)
                        && TemplateReforgedItem.IsReforged(data: data) == reforged =>
                        !reforged || TemplateBonusFields.Same(left: source, right: data),
                    _ => false,
                };

                if (unchanged)
                    return stored;
            }

            return null;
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
